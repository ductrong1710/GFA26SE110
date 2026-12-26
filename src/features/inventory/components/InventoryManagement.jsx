import { useState } from 'react'
import { Switch } from 'antd'
import { useInventoryCategories } from '../useInventoryCategories'
import DevicePublicationDialog from '../../settings/components/DevicePublicationDialog'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime } from '../../../shared/utils/display'
import { DataTable, FilterBar, TablePagination } from '../../../shared/ui'
import Icon from '../../../shared/components/Icon'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { measurementLabels } from '../../installations/api/installationHardware'
import CatalogProductImage from './CatalogProductImage'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { root, statusLabels, statusLabel, pageSize, measurementsList, measurementsText, stockCurrency } from '../utils/inventoryCatalog.js'
import { InventorySpecifications } from './InventorySpecifications.jsx'
import { AddDeviceDialog } from './AddDeviceDialog.jsx'
import { ImportDialog } from './InventoryImportDialog.jsx'
import { EditInventoryType } from './EditInventoryType.jsx'
import InventoryActionDialog from './InventoryActionDialog.jsx'

const money = (value, exact) => exact != null ? stockCurrency.format(BigInt(exact)) : value == null ? '—' : stockCurrency.format(value)
const balances = [['onShelf', 'Trong kho'], ['heldQuantity', 'Đang giữ'], ['issued', 'Đã xuất'], ['damaged', 'Hỏng'], ['waitingRepair', 'Chờ sửa'], ['retired', 'Ngừng sử dụng']]

export default function InventoryManagement({ stock, historyOnly = false, typeId }) {
  const categories = useInventoryCategories()
  const selected = typeId ? Number(typeId) : null
  const [params, setParams] = useSearchParams()
  const listing = !typeId && !historyOnly
  const [localPage, setLocalPage] = useState(1)
  const [localSearch, setLocalSearch] = useState('')
  const page = listing ? Math.max(1, Number(params.get('page')) || 1) : localPage
  const search = listing ? params.get('q') ?? '' : localSearch
  const updateParams = (name, value) => setParams(previous => {
    const next = new URLSearchParams(previous)
    if (value) next.set(name, value)
    else next.delete(name)
    if (name === 'q') next.delete('page')
    return next
  }, { replace: true })
  const setPage = value => listing ? updateParams('page', value === 1 ? '' : String(value)) : setLocalPage(value)
  const setSearch = value => listing ? updateParams('q', value) : setLocalSearch(value)
  const back = '/app/inventory' + (params.size ? '?' + params.toString() : '')
  const [status, setStatus] = useState('')
  const [batch, setBatch] = useState('')
  const [date, setDate] = useState('')
  const [advancedOpen, setAdvancedOpen] = useState(false)
  const advancedCount = Number(Boolean(batch)) + Number(Boolean(date))
  const [importing, setImporting] = useState(false)
  const [importProduct, setImportProduct] = useState(null)
  const [editing, setEditing] = useState(null)
  const [publication, setPublication] = useState(null)
  const [editingType, setEditingType] = useState(null)
  const [action, setAction] = useState(null)
  function openAction(item, kind, device) {
    if (item.published) setAction({ item, kind: 'published' })
    else if (kind === 'edit') setEditingType(item)
    else if (kind === 'price') setPublication({ product: item, mode: 'edit' })
    else setAction({ item, kind, device })
  }
  const [receiptId, setReceiptId] = useState(historyOnly ? Number(params.get('receipt')) || null : null)
  const [historySerial, setHistorySerial] = useState(null)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const query = { page, pageSize, search, status, batch, date }
  const list = useApiQuery(JSON.stringify(['inventory', selected, historyOnly, query]), signal =>
    api.request(root + (historyOnly ? '/imports' : '/products/' + selected + '/devices'), { query, signal }),
  historyOnly || Boolean(selected))
  const receipt = useApiQuery('stock-receipt:' + receiptId, signal =>
    api.request(root + '/imports/' + receiptId, { signal }), Boolean(receiptId))
  const deviceHistory = useApiQuery('stock-movements:' + historySerial, signal =>
    api.request(root + '/history', { query: { search: historySerial, pageSize: 20 }, signal }), Boolean(historySerial))
  const products = stock.data ?? []
  const product = products.find(entry => entry.id === selected)
  const totals = products.reduce((sum, entry) => ({
    total: sum.total + entry.total, available: sum.available + entry.availableQuantity,
    damaged: sum.damaged + entry.damaged, retired: sum.retired + entry.retired,
  }), { total: 0, available: 0, damaged: 0, retired: 0 })
  const details = Object.fromEntries(balances.map(([key]) => [key, products.reduce((n, x) =>
    n + (x[key] ?? 0) - (key === 'damaged' ? x.waitingRepair ?? 0 : 0), 0)]))
  const visible = products.filter(entry => [entry.title, entry.sku, measurementsText(entry.measurementsJson)].some(value => value?.toLowerCase().includes(search.toLowerCase())))
    .filter(entry => !status || selected || historyOnly || (status === 'in-stock' ? entry.availableQuantity > 0 : entry.availableQuantity === 0))
  const reload = () => { stock.reload(); list.reload(); categories.reload() }
  async function changeStatus(event) {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    setSaving(true); setError('')
    try {
      await api.put(root + '/devices/' + editing.id + '/status', {
        expectedStatus: typeof editing.status === 'number' ? editing.status : Object.keys(statusLabels).indexOf(editing.status),
        status: Number(values.get('status')), reason: values.get('reason'),
        inspectionPassed: values.get('inspectionPassed') === 'on',
      })
      setEditing(null); reload()
    } catch (cause) { setError(cause.message) }
    finally { setSaving(false) }
  }
  const deviceActions = row => <div className="app-ui-actions">
    {product && <button type="button" className="app-ui-button" title="Chỉnh sửa chi tiết"
      aria-label={'Chỉnh sửa thiết bị ' + row.deviceCode} onClick={() => openAction(product, 'device', row)}>
      <Icon name="pencil" size={16} />Chỉnh sửa</button>}
    {![statusLabels.Retired, statusLabels.Issued].includes(statusLabel(row.status)) &&
      <button className="app-ui-button" onClick={() => setEditing(row)}>{[statusLabels.Damaged, statusLabels.WaitingRepair].includes(statusLabel(row.status)) ? 'Xử lý thiết bị lỗi' : 'Đổi trạng thái'}</button>}
    <button className="app-ui-button" onClick={() => setHistorySerial(row.deviceCode)}>Lịch sử</button>
  </div>
  const columns = historyOnly ? [
    { key: 'id', header: 'Phiếu nhập', render: (id, row) => row.code || '#' + id },
    { key: 'createdAt', header: 'Thời gian', render: value => displayVietnameseTime(value) },
    { key: 'actorId', header: 'Người thực hiện' },
    { key: 'sourceFile', header: 'Hình thức', render: value => value ? 'Excel' : 'Thủ công' },
    { key: 'quantity', header: 'Số lượng' },
    { key: 'purchaseTotal', header: 'Giá trị nhập', render: (value, row) => money(value, row.purchaseTotalVnd) },
    { key: 'actions', header: 'Thao tác', render: (_, row) =>
      <button type="button" className="app-ui-button" onClick={() => setReceiptId(row.id)}>Xem chi tiết</button> },
  ] : selected ? [
    { key: 'order', header: 'STT', render: (_, row) => (page - 1) * pageSize + (list.data?.items ?? []).indexOf(row) + 1 },
    { key: 'deviceCode', header: 'Mã số sê-ri' }, { key: 'purchasePrice', header: 'Giá nhập', render: (value, row) => money(value, row.purchasePriceVnd) },
    { key: 'batchCode', header: 'Mã lô' }, { key: 'supplier', header: 'Nhà cung cấp' }, { key: 'importDate', header: 'Ngày nhập' },
    { key: 'status', header: 'Trạng thái', render: statusLabel }, { key: 'note', header: 'Ghi chú' },
    { key: 'actions', header: 'Thao tác', render: (_, row) => deviceActions(row) },
  ] : [
    { key: 'order', header: 'STT', align: 'center', render: (_, row) => visible.indexOf(row) + 1 },
    { key: 'title', header: 'Thiết bị', render: (title, row) => <div className="inventory-stock-device">
      <span className="inventory-stock-image"><Icon name="sensor" size={20} /><CatalogProductImage inventory product={row} /></span>
      <div className="inventory-stock-identity"><strong>{title}</strong><small title={row.sku}>{row.sku || '—'}</small></div>
    </div> },
    { key: 'measurementsJson', header: 'Chức năng đo', render: measurementsText },
    { key: 'total', header: 'Tổng số lượng', align: 'center' },
    { key: 'heldQuantity', header: 'Đang giữ', align: 'center', render: value => value ?? 0 },
    { key: 'availableQuantity', header: 'Khả dụng', align: 'center' },
    { key: 'purchaseTotal', header: 'Giá trị nhập', align: 'end', render: (value, row) => money(value, row.purchaseTotalVnd) },
    { key: 'estimatedMonthlyRentVnd', header: 'Giá thuê/tháng', align: 'end', render: (value, row) =>
      <button className="inventory-rent-edit" type="button" title="Chỉnh sửa giá thuê và mô tả"
        aria-label={'Sửa giá thuê và mô tả ' + row.sku} onClick={() => openAction(row, 'price')}>
        {money(value)}
      </button> },
    { key: 'published', header: 'Công khai', align: 'center', render: (value, row) =>
      <Switch checked={Boolean(value)} aria-label={'Công khai ' + row.sku}
        onChange={checked => setPublication({ product: row, mode: checked ? 'publish' : 'hide' })} /> },
    { key: 'actions', header: 'Thao tác', align: 'center', render: (_, row) => <div className="inventory-stock-actions">
      <Link className="app-ui-button" aria-label="Xem chi tiết" title="Xem chi tiết"
        to={'/app/inventory/' + row.id + (params.size ? '?' + params.toString() : '')}><Icon name="eye" size={16} /></Link>
      <button type="button" className="app-ui-button" aria-label="Chỉnh sửa" title="Chỉnh sửa"
        onClick={() => openAction(row, 'edit')}><Icon name="pencil" size={16} /></button>
      <button type="button" className="app-ui-button app-ui-button--danger" aria-label={'Xóa ' + row.sku} title="Xóa khỏi kho"
        onClick={() => openAction(row, 'delete')}><Icon name="trash" size={16} /></button>
    </div> },
  ]
  return <section className={typeId ? 'content-list-panel inventory-detail' : listing ? 'content-list-panel inventory-stock' : 'content-list-panel'}>
    {typeId && <Breadcrumb parents={[{ to: back, label: 'Quản lý kho' }]} current={product?.title ?? 'Chi tiết loại thiết bị'} />}
    {typeId && stock.loading && <p role="status">Đang tải thông tin tồn kho…</p>}
    {typeId && !product && !stock.loading && <p role="status">{stock.error?.message ?? 'Không tìm thấy loại thiết bị.'}</p>}
    {(!typeId || product) && <>
    {product ? <>
      <header className="inventory-detail-heading">
        <div className="inventory-detail-identity">
          {product.hasImage && <div className="inventory-detail-image"><CatalogProductImage inventory product={product} /></div>}
          <div><h1 className="app-ui-sr-only">{product.title}</h1><p><strong>SKU</strong> {product.sku || '—'}</p>
            <p><strong>Danh mục</strong> {product.categoryId == null ? 'Chưa phân loại' : categories.data?.find(row => row.id === product.categoryId)?.name ?? '—'}</p>
            {['SENSOR', 'OTHER'].includes(product.deploymentRole) && <ul className="inventory-detail-measurements" aria-label="Chức năng đo">
              {measurementsList(product.measurementsJson).map((measurement, index) => <li key={index}>{measurementLabels[measurement] ?? measurement}</li>)}
            </ul>}</div>
        </div>
        <div className="content-table-actions">
          <button className="app-ui-button" onClick={() => openAction(product, 'edit')}>Chỉnh sửa</button>
          <button className="app-ui-button app-ui-button--primary" disabled={!product.sku} onClick={() => {
            setImportProduct(selected); setImporting(true)
          }}>Nhập thêm thiết bị</button>
        </div>
      </header>
      <Link to={'/app/inventory?tab=batches&sku=' + product.id}>Xem lô hàng của SKU</Link>
      <p>Vai trò triển khai: {product.deploymentRole ?? 'Chưa gán'}{product.deploymentRole === 'SENSOR' && ' · Loại cảm biến: ' + (product.driverCode ?? 'Chưa gán')}</p>
      <InventorySpecifications key={product.id} text={product.technicalSpecifications} />
      <dl className="inventory-detail-stats">
        <div><dt>Tổng thiết bị</dt><dd>{product.total}</dd></div>
        <div><dt>Đang giữ</dt><dd>{product.heldQuantity ?? 0}</dd></div>
        <div><dt>Khả dụng</dt><dd>{product.availableQuantity}</dd></div>
        <div><dt>Không khả dụng</dt><dd>{product.total - product.availableQuantity}</dd></div>
        <div><dt>Giá trị nhập</dt><dd>{money(product.purchaseTotal, product.purchaseTotalVnd)}</dd></div>
      </dl>
    </> : listing && <>
      <dl className="inventory-detail-stats inventory-stock-stats">
        <div><dt>Loại thiết bị</dt><dd>{stock.data ? products.length : '—'}</dd></div>
        <div><dt>Tổng thiết bị</dt><dd>{stock.data ? totals.total : '—'}</dd></div>
        <div><dt>Khả dụng</dt><dd>{stock.data ? totals.available : '—'}</dd></div>
        {balances.map(([key, label]) => <div key={key}><dt>{label}</dt><dd>{stock.data ? details[key] : '—'}</dd></div>)}
        <div><dt>Không khả dụng</dt><dd>{stock.data ? totals.total - totals.available : '—'}</dd></div>
      </dl>
      <header className="inventory-stock-heading">
        <h2>Danh sách thiết bị</h2>
        <button className="app-ui-button app-ui-button--primary" onClick={() => {
          setImportProduct(null); setImporting(true)
        }}>Nhập kho</button>
      </header>
      <FilterBar label="Lọc tồn kho thiết bị" className="inventory-stock-filters">
        <label className="inventory-stock-search">
          <Icon name="search" size={17} />
          <input type="search" aria-label="Tìm theo SKU, tên hoặc chức năng đo"
            placeholder="Tìm tên thiết bị, SKU, chức năng đo..." value={search}
            onChange={event => setSearch(event.target.value)} />
        </label>
        <label className="inventory-stock-select">
          <select aria-label="Tình trạng kho" value={status} onChange={event => { setStatus(event.target.value); setPage(1) }}>
            <option value="">Tất cả tình trạng kho</option>
            <option value="in-stock">Có thiết bị khả dụng</option>
            <option value="out-of-stock">Hết thiết bị khả dụng</option>
          </select>
        </label>
        {(search || status) && <button type="button" className="app-ui-button" onClick={() => {
          setSearch(''); setStatus('')
        }}>Xóa bộ lọc</button>}
      </FilterBar>
    </>}
    {historyOnly && <h2>Phiếu nhập</h2>}
    {historyOnly && <label className="content-catalog-search">Tìm theo mã số sê-ri
      <input value={search} onChange={event => { setSearch(event.target.value); setPage(1) }} /></label>}
    {product && <>
      <h2 className="inventory-detail-list-title">Danh sách thiết bị vật lý</h2>
      <div className="management-form inventory-detail-filters">
        <label>Tìm theo mã số sê-ri<input type="search" placeholder="Nhập mã số sê-ri" value={search}
          onChange={event => { setSearch(event.target.value); setPage(1) }} /></label>
        <label>Trạng thái<select aria-label="Trạng thái" value={status} onChange={event => { setStatus(event.target.value); setPage(1) }}>
          <option value="">Tất cả trạng thái</option>{Object.entries(statusLabels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
        </select></label>
        <button type="button" className="app-ui-button" aria-expanded={advancedOpen} aria-controls="inventory-advanced-filters"
          onClick={() => setAdvancedOpen(open => !open)}>Bộ lọc{advancedCount > 0 && ` (${advancedCount})`}</button>
        {(search || status || advancedCount > 0) && <button type="button" className="app-ui-button" onClick={() => {
          setSearch(''); setStatus(''); setBatch(''); setDate(''); setPage(1)
        }}>Xóa bộ lọc</button>}
      </div>
      <div id="inventory-advanced-filters" hidden={!advancedOpen} className="management-form inventory-detail-filters inventory-detail-advanced">
        <label>Mã lô<input value={batch} onChange={event => { setBatch(event.target.value); setPage(1) }} /></label>
        <label>Ngày nhập<input type="date" value={date} onChange={event => { setDate(event.target.value); setPage(1) }} /></label>
      </div>
    </>}
    <div className={selected ? 'inventory-physical-table' : undefined}><DataTable vietnamese className={listing ? 'inventory-stock-table' : undefined}
      caption={historyOnly ? 'Lịch sử kho' : selected ? 'Thiết bị vật lý' : 'Tồn kho thiết bị'} columns={columns}
      rows={historyOnly || selected ? list.data?.items ?? [] : visible.slice((page - 1) * pageSize, page * pageSize)}
      loading={(historyOnly || selected ? list : stock).loading} error={(historyOnly || selected ? list : stock).error?.message}
      errorAction={<button className="app-ui-button" onClick={reload}>Thử lại</button>} /></div>
    {selected && <div className="inventory-physical-cards">
      {list.loading ? <p role="status">Đang tải thiết bị…</p> : list.error ? <div role="alert">
        <p>{list.error.message}</p><button className="app-ui-button" onClick={reload}>Thử lại</button>
      </div> : !list.data?.items.length ? <p>Không tìm thấy thiết bị.</p> : list.data.items.map(row =>
        <article key={row.id} aria-label={row.deviceCode}>
          <strong>{product?.title}</strong>
          <DeviceIdentifier label="Số sê-ri" value={row.deviceCode} />
          {row.supplier && <p>Nhà cung cấp · {row.supplier}</p>}
          {row.note && <p>Ghi chú · {row.note}</p>}
          <p><span>{statusLabel(row.status)}</span> · Ngày nhập {row.importDate || '—'}</p>
          {deviceActions(row)}
        </article>)}
    </div>}
    <TablePagination page={page} totalItems={historyOnly || selected ? list.data?.pagination.totalItems ?? 0 : visible.length}
      totalPages={historyOnly || selected ? list.data?.pagination.totalPages ?? 1 : Math.ceil(visible.length / pageSize)}
      pageSize={pageSize} onPageChange={setPage} itemLabel={listing ? 'loại thiết bị' : undefined} />
    {importing && product && <AddDeviceDialog product={product} onClose={() => setImporting(false)}
      onSaved={() => { setImporting(false); reload() }} />}
    {importing && !product && <ImportDialog products={products} productId={importProduct} onClose={() => setImporting(false)}
      onSaved={() => { setImporting(false); reload() }} />}
    {publication && <DevicePublicationDialog {...publication} onClose={() => setPublication(null)}
      onSaved={saved => {
        stock.replaceData(rows => rows.map(row => row.id !== publication.product.id ? row : {
          ...row, publicContentId: saved.id, revision: saved.revision, published: saved.published,
          publicDescription: saved.body, estimatedMonthlyRentVnd: saved.estimatedMonthlyRentVnd, hasImage: saved.hasImage,
        }))
        setPublication(null)
      }} />}
    {action && <InventoryActionDialog {...action} onClose={() => setAction(null)} onSaved={() => {
      if (action.kind === 'delete' && page > 1 && visible.length === (page - 1) * pageSize + 1) setPage(page - 1)
      setAction(null)
      reload()
    }} />}
    {editingType && <EditInventoryType product={editingType} onClose={() => setEditingType(null)}
      onSaved={() => { setEditingType(null); reload() }} />}
    {receiptId && <ManagementDialog title={'Phiếu nhập #' + receiptId} onClose={() => setReceiptId(null)}>
      {receipt.data && <p>{receipt.data.sourceFile ? 'Excel · ' + receipt.data.sourceFile : 'Nhập thủ công'} ·
        {' '}{receipt.data.quantity} thiết bị · {displayVietnameseTime(receipt.data.createdAt)} · Người nhập #{receipt.data.actorId}
        {receipt.data.purchaseTotal != null && ' · ' + money(receipt.data.purchaseTotal, receipt.data.purchaseTotalVnd)}</p>}
      <DataTable vietnamese caption="Thiết bị trong phiếu nhập" loading={receipt.loading} error={receipt.error?.message}
        rows={receipt.data?.devices ?? []} clientPageSize={10}
        columns={[{ key: 'deviceCode', header: 'Mã thiết bị' }, { key: 'batchCode', header: 'Mã lô' },
          { key: 'purchasePrice', header: 'Giá nhập', render: (value, row) => money(value, row.purchasePriceVnd) }]} />
    </ManagementDialog>}
    {historySerial && <ManagementDialog title="Lịch sử thiết bị" onClose={() => setHistorySerial(null)}>
      <DeviceIdentifier label="Số sê-ri" value={historySerial} />
      <DataTable vietnamese rows={(deviceHistory.data?.items ?? []).filter(row => row.deviceCode === historySerial)}
        loading={deviceHistory.loading} error={deviceHistory.error?.message} columns={[
          { key: 'createdAt', header: 'Thời điểm', render: value => displayVietnameseTime(value) },
          { key: 'status', header: 'Trạng thái', render: statusLabel },
          { key: 'reason', header: 'Nội dung' },
          { key: 'source', header: 'Nơi sử dụng và nguyên nhân', render: (_, row) =>
            <>{[row.farmName, row.zoneName].filter(Boolean).join(' · ')}{row.faultReason && <p>{row.faultReason}</p>}</> },
          { key: 'installationJobId', header: 'Nhiệm vụ', render: value => value == null ? '—' :
            <Link to={'/app/installation-jobs/' + value}>Nhiệm vụ #{value}</Link> },
        ]} />
    </ManagementDialog>}
    {editing && <ManagementDialog title="Xử lý trạng thái thiết bị" onClose={() => { if (!saving) { setEditing(null); setError('') } }}>
      <DeviceIdentifier label="Số sê-ri" value={editing.deviceCode} />
      <form className="management-form" onSubmit={changeStatus}>
        <fieldset className="management-form" disabled={saving}><legend>Trạng thái mới</legend>
          <label>Trạng thái<select name="status" required defaultValue="">
            <option value="">Chọn trạng thái</option>{Object.values(statusLabels).map((label, index) =>
              label !== statusLabel(editing.status) && label !== statusLabels.Issued &&
              (label !== statusLabels.WaitingRepair || statusLabel(editing.status) === statusLabels.Damaged) &&
              <option key={label} value={index}>{index === 0 ? 'Xác nhận kiểm tra đạt' : index === 4 ? 'Chuyển sửa chữa' : label}</option>)}
          </select></label>
          <label>Kết quả kiểm tra hoặc nội dung xử lý<textarea name="reason" required maxLength={970} /></label>
          {[statusLabels.Damaged, statusLabels.WaitingRepair].includes(statusLabel(editing.status)) &&
            <label style={{ display: 'flex', alignItems: 'baseline', gap: 8 }}><input type="checkbox" name="inspectionPassed" /> Đã kiểm tra thiết bị và xác nhận hoạt động tốt</label>}
          {error && <p role="alert">{error}</p>}
          <button className="app-ui-button app-ui-button--primary">Lưu trạng thái</button>
        </fieldset>
      </form>
    </ManagementDialog>}
    </>}
  </section>
}
