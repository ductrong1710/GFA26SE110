import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime } from '../../../shared/utils/display'
import { useInventoryCategories } from '../useInventoryCategories'
import { root, pageSize, statusLabel } from '../utils/inventoryCatalog'

const receipt = id => <Link to={'/app/inventory?tab=history&receipt=' + id}>Phiếu #{id}</Link>
const columns = [
  { key: 'deviceCode', header: 'Mã thiết bị' },
  { key: 'status', header: 'Trạng thái', render: statusLabel },
  { key: 'stockImportId', header: 'Nguồn nhập', render: receipt },
]
function movement(previous, status) {
  if (previous == null && status === 'Available') return 'Nhập kho'
  if (status === 'Issued') return 'Xuất kho'
  if (status === 'Retired') return 'Ngừng sử dụng'
  if (status === 'WaitingRepair') return 'Chờ sửa chữa'
  if (status === 'Damaged') return 'Ghi nhận hỏng'
  if (previous === 'Issued' && status === 'Available') return 'Trả kho'
  if (['Damaged', 'WaitingRepair'].includes(previous) && status === 'Available') return 'Khôi phục sau kiểm tra'
  return 'Cập nhật trạng thái'
}

const events = [
  { key: 'id', header: 'Biến động', render: (_, row) => movement(row.previousStatus, row.status) },
  { key: 'createdAt', header: 'Thời điểm', render: displayVietnameseTime },
  { key: 'previousStatus', header: 'Từ', render: statusLabel },
  ...columns,
  { key: 'reason', header: 'Lý do' }, { key: 'installationJobId', header: 'Công việc', render: id => id ? <Link to={'/app/installation-jobs/' + id}>#{id}</Link> : '—' },
  { key: 'farmName', header: 'Nông trại' }, { key: 'zoneName', header: 'Khu vực' },
]
const catalog = names => [
  { key: 'sku', header: 'SKU' },
  { key: 'title', header: 'Tên', render: (name, row) => <Link to={'/app/inventory/' + row.id + '?tab=sku'}>{name}</Link> },
  { key: 'categoryId', header: 'Danh mục', render: id => id == null ? 'Chưa phân loại' : names.get(id) ?? '—' },
  { key: 'driverCode', header: 'Driver cảm biến' }, { key: 'sensorBoardCode', header: 'Board' },
  { key: 'firmwareDriver', header: 'Phần mềm nhúng', render: driver => driver?.displayName ?? 'Chưa gán' },
  { key: 'availableQuantity', header: 'Khả dụng' },
]

export default function InventoryLedger({ tab, stock }) {
  const categories = useInventoryCategories(tab === 'sku')
  const [params] = useSearchParams()
  const [productId, setProductId] = useState(params.get('sku') || '')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const batches = tab === 'batches'
  const path = selected ? '/products/' + selected.productId + '/devices' : batches ? '/batches' : '/history'
  const query = { page, pageSize, ...(selected ? { batchKey: selected.batchKey, unbatched: selected.batchKey == null }
    : { search, productId: batches ? productId : null }) }
  const list = useApiQuery(JSON.stringify([path, query]), signal => api.request(root + path, { query, signal }), tab !== 'sku')
  if (tab === 'sku') return <DataTable vietnamese caption="Danh mục SKU" columns={catalog(new Map(categories.data?.map(row => [row.id, row.name])))} clientPageSize={10}
    loading={stock.loading} error={stock.error?.message} rows={stock.data ?? []} />
  const groups = [
    { key: 'sku', header: 'SKU' },
    { key: 'batchKey', header: 'Lô hàng', render: (value, row) => <button className="app-ui-button" onClick={() => {
      setSelected(row); setPage(1)
    }}>{value ?? 'Chưa có mã lô'}</button> },
    { key: 'receipts', header: 'Số phiếu' }, { key: 'quantity', header: 'Tổng' },
    { key: 'onShelf', header: 'Trong kho' }, { key: 'issued', header: 'Đã xuất' },
    { key: 'damaged', header: 'Hỏng' }, { key: 'waitingRepair', header: 'Chờ sửa' }, { key: 'retired', header: 'Ngừng dùng' },
    { key: 'firstDate', header: 'Ngày nhập đầu' }, { key: 'lastDate', header: 'Ngày nhập cuối' },
  ]
  const rows = list.data?.items ?? []
  return <>
    {selected ? <><button className="app-ui-button" onClick={() => { setSelected(null); setPage(1) }}>Quay lại danh sách lô</button>
      <h2>{selected.sku} · {selected.batchKey ?? 'Chưa có mã lô'}</h2></> :
      <div className="management-form inventory-import-grid">
        {batches && <label>SKU<select value={productId} onChange={e => { setProductId(e.target.value); setPage(1) }}>
          <option value="">Tất cả SKU</option>{stock.data?.map(x => <option key={x.id} value={x.id}>{x.sku} · {x.title}</option>)}</select></label>}
        <label>{batches ? 'Tìm mã lô' : 'Tìm mã thiết bị'}<input type="search" value={search} maxLength={120}
          onChange={e => { setSearch(e.target.value); setPage(1) }} /></label>
      </div>}
    {!batches && <p>Lịch sử theo mã phản ánh bản ghi kho. Với thiết bị không có tem, mã này không xác định chính xác từng thiết bị vật lý.</p>}
    {batches && <p>Số lượng trong kho bao gồm cả thiết bị đang giữ chỗ. Xem số lượng khả dụng theo SKU ở Tồn kho thiết bị.</p>}
    <DataTable vietnamese caption={selected ? 'Thiết bị trong lô' : batches ? 'Lô hàng' : 'Biến động'}
      loading={list.loading} error={list.error?.message} rows={batches && !selected ? rows.map(x => ({ ...x, id: JSON.stringify([x.productId, x.batchKey]) })) : rows}
      columns={selected ? [...columns, { key: 'supplier', header: 'Nhà cung cấp' }, { key: 'importDate', header: 'Ngày nhập' }] : batches ? groups : events} />
    <TablePagination page={page} pageSize={pageSize} totalItems={list.data?.pagination.totalItems ?? 0}
      totalPages={list.data?.pagination.totalPages ?? 1} onPageChange={setPage} />
  </>
}
