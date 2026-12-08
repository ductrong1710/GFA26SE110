import { useEffect, useState } from 'react'
import { Alert, Button, Checkbox, Collapse, Empty, Input, Modal, Progress, Select, Table, Tabs, Tag } from 'antd'
import { Link } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime as time } from '../../utils/display'
import ApiState from './ApiState'
import CatalogProductImage from './CatalogProductImage'
import ManagementDialog from './ManagementDialog'
import { DataTable, SectionCard, StatusBadge } from './ui'
import '../../styles/installation-quantity-request.css'
import '../../styles/installation-stock-pickup.css'

export const stockReportLabels = { Draft: 'Bản nháp', Pending: 'Chờ duyệt xuất kho', Returned: 'Cần chỉnh sửa', Approved: 'Đã xuất kho',
  QuantityPending: 'Chờ duyệt số lượng', QuantityApproved: 'Đã duyệt số lượng', QuantityReturned: 'Cần sửa số lượng' }
const status = value => stockReportLabels[value] ?? 'Chưa gửi'
const fieldKey = (entry, index) => (entry.proposalLineId ?? 'spare-' + entry.typeId) + ':' + index

export function StockReportHistory({ history, admin = false }) {
  if (!history?.length) return null
  return <DataTable vietnamese caption="Lịch sử báo cáo xuất kho" rows={history} columns={[
    { key: 'version', header: 'Phiên bản', render: (version, row) => admin
      ? <Link to={'/app/inventory/stock-requests/' + row.id}>Phiên bản {version}</Link> : version },
    { key: 'status', header: 'Trạng thái', render: status },
    { key: 'submittedAt', header: 'Thời điểm gửi', render: time },
    { key: 'reviewedBy', header: 'Người duyệt' },
    { key: 'reviewedAt', header: 'Thời điểm xử lý', render: value => value ? time(value) : '—' },
    { key: 'reviewReason', header: 'Lý do chỉnh sửa' },
  ]} />
}

export function StockReportDetails({ view, admin = false }) {
  const row = view.report
  if (!row) return null
  const types = new Map(view.types.map(type => [type.id, type]))
  if (row.status.startsWith('Quantity')) return <>
    <ul>{view.requirements.map(line => <li key={line.lineId}>{line.zoneName} · {line.name} × {line.quantity}</li>)}</ul>
    {row.spareQuantities?.length ? <ul aria-label="Thiết bị dự phòng">
      {row.spareQuantities.map(spare => <li key={spare.typeId}>{types.get(spare.typeId)?.name} × {spare.quantity}
        {row.status === 'QuantityPending' && ` · Khả dụng ${types.get(spare.typeId)?.available ?? 0}`}</li>)}
    </ul> : <p>Không đề nghị thiết bị dự phòng.</p>}
    {row.reviewReason && <p role="status">{row.reviewReason}</p>}
    <StockReportHistory history={view.history} admin={admin} />
  </>
  const requirements = new Map(view.requirements.map(item => [item.lineId, item]))
  const entries = row.entries.flatMap(entry => {
    const line = requirements.get(entry.proposalLineId)
    const type = types.get(entry.typeId)
    return entry.serials.filter(Boolean).map((serial, index) => ({
      id: fieldKey(entry, index), serial, name: line?.name ?? type?.name, sku: line?.sku ?? type?.sku,
      group: line ? line.zoneName : 'Dự phòng', reason: line ? null : entry.reason, spare: !line,
    }))
  })
  const columns = [
    { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
    { key: 'status', header: 'Trạng thái', render: () => row.status === 'Pending' ? 'Đang khóa'
      : row.status === 'Approved' ? 'Đã xuất kho' : row.status === 'Returned' ? 'Đã giải phóng khóa' : 'Chưa khóa' },
  ]
  const main = entries.filter(x => !x.spare)
  const spare = entries.filter(x => x.spare)
  const sharedJob = view.requirements.some(line => line.equipmentScope === 'FARM')
  const serialList = items => <ul>{items.map(item => <li key={item.id}>
    <strong>{item.serial}</strong> · {item.name} · SKU {item.sku ?? '—'}{item.reason && ` · ${item.reason}`}
  </li>)}</ul>
  return <>
    <p>Thiết bị chính {main.length} · Dự phòng {spare.length} · Tổng {entries.length}</p>
    {[...new Set(main.map(x => x.group))].map(zone => <SectionCard key={zone} title={zone}>
      {sharedJob ? serialList(main.filter(x => x.group === zone)) :
        <DataTable vietnamese caption={'Thiết bị chính – ' + zone} columns={columns} rows={main.filter(x => x.group === zone)} />}
    </SectionCard>)}
    <SectionCard title="Thiết bị dự phòng">
      {spare.length ? (sharedJob ? serialList(spare) : <DataTable vietnamese caption="Thiết bị dự phòng" rows={spare}
        columns={[...columns, { key: 'reason', header: 'Lý do đề xuất' }]} />) : <p>Không có thiết bị dự phòng.</p>}
    </SectionCard>
    {row.note && <p>Ghi chú KTV: {row.note}</p>}
    {row.reviewReason && <p role="status">Lý do cần chỉnh sửa: {row.reviewReason}</p>}
    <StockReportHistory history={view.history} admin={admin} />
  </>
}

export default function StockPreparation({ job, onChanged, onStage, step, currentStep }) {
  const path = '/api/installation-jobs/' + job.id + '/stock-preparation'
  const query = useApiQuery(path, signal => api.request(path, { signal }), true, 8000)
  const view = query.data
  const requiresQuantities = view?.requiresQuantityApproval ??
    (view?.requirements.some(line => line.equipmentScope === 'FARM') && !view.supplement)
  const reportStatus = view?.report?.status
  const stockStatus = view?.jobStatus
  const receiving = Boolean(view && (!requiresQuantities ||
    (reportStatus && !['QuantityPending', 'QuantityReturned'].includes(reportStatus))))
  useEffect(() => {
    if (stockStatus) onStage?.({ status: stockStatus, receiving })
  }, [onStage, receiving, stockStatus])
  function saved(fresh) { query.replaceData(fresh); onChanged(fresh) }
  const reviewingRequest = step === 1 && currentStep > 1
  const canRequestQuantities = view?.canRequestQuantities === true && !query.error
  if (step === 1) return <SectionCard title="Yêu cầu cấp phát thiết bị">
    <ApiState vietnamese {...query} />
    {!view && query.error && <p>Chưa xác định tồn kho.</p>}
    {view && <QuantityRequest key={view.jobId + ':' + (view.report?.id ?? 'new')} view={view} path={path}
      editable={canRequestQuantities && !reviewingRequest} onSaved={saved} onRefresh={query.replaceData}
      stockVerified={!query.error} />}
  </SectionCard>
  return <SectionCard title={step === 2 ? 'Nhận thiết bị' : 'Chuẩn bị thiết bị'} actions={view?.report &&
    <StatusBadge status={view.report.status} label={status(view.report.status)} />}>
    <ApiState vietnamese {...query} />
    {view && (view.jobStatus === 'ACCEPTED' && view.report?.status !== 'QuantityPending'
      ? requiresQuantities && (!view.report || view.report.status === 'QuantityReturned')
        ? <QuantityRequest view={view} path={path} editable={canRequestQuantities} onSaved={saved} onRefresh={query.replaceData}
            stockVerified={!query.error} />
        : <StockPreparationForm key={view.jobId} view={view} path={path} onSaved={saved} fixedSpares={requiresQuantities} />
      : <StockReportDetails view={view} />)}
  </SectionCard>
}

function quantityRows(view, stockVerified) {
  const types = new Map(view.types.map(type => [type.id, type]))
  const requirements = Map.groupBy(view.requirements, line => line.typeId)
  return Array.from(requirements, ([id, lines]) => {
    const type = types.get(id)
    const available = stockVerified && Number.isSafeInteger(type?.available) && type.available >= 0 ? type.available : null
    return {
      id, lines, name: type?.name || lines[0].name, sku: type?.sku || lines[0].sku,
      main: lines.reduce((sum, line) => sum + line.quantity, 0),
      available, maximum: available == null ? null : Math.min(1000, available),
    }
  })
}

function quantityError(row, entry) {
  const quantity = entry?.quantity ?? 0
  if (row.maximum == null) return 'Chưa xác định tồn kho'
  if (!Number.isSafeInteger(quantity) || quantity < 0 || quantity > row.maximum)
    return 'Điều chỉnh số lượng dự phòng về từ 0 đến ' + row.maximum + '.'
  return ''
}

const stockScope = line => line.equipmentScope === 'FARM' ? 'Dùng chung toàn Farm' : line.zoneName || 'Zone chưa có tên'

function MainEquipmentList({ lines }) {
  return <ul className="quantity-request-list">{lines.map(line => <li key={line.lineId}>
    <div><strong>{line.name}</strong><small>{line.sku || 'Chưa có SKU'}</small></div>
    <span>× {line.quantity}</span>
  </li>)}</ul>
}

function QuantityRequest({ view, path, editable, onSaved, onRefresh, stockVerified }) {
  const [tab, setTab] = useState('main')
  const [entries, setEntries] = useState(() => Object.fromEntries((view.report?.spareQuantities ?? [])
    .map(item => [item.typeId, item])))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const rows = quantityRows(view, stockVerified)
  const validMain = view.requirements.length > 0 && view.requirements.every(line =>
    Number.isSafeInteger(line.typeId) && line.typeId > 0 && Number.isSafeInteger(line.quantity) && line.quantity > 0)
  const spares = rows.filter(row => entries[row.id]?.quantity > 0)
    .map(({ id }) => ({ typeId: id, quantity: entries[id].quantity }))
  const removedSelections = Object.keys(entries).some(id => entries[id].quantity > 0 && !rows.some(row => row.id === Number(id)))
  const invalidRows = rows.filter(row => quantityError(row, entries[row.id]))
  const canSubmit = editable && validMain && spares.length <= 100 && !removedSelections && !invalidRows.length
  const mainTotal = rows.reduce((sum, row) => sum + row.main, 0)
  const spareTotal = spares.reduce((sum, item) => sum + item.quantity, 0)
  const groups = [...Map.groupBy(view.requirements, line => line.equipmentScope === 'FARM'
    ? 'farm' : 'zone-' + (line.zoneId ?? line.zoneName))]
  const farmLines = groups.find(([key]) => key === 'farm')?.[1]
  const zoneGroups = groups.filter(([key]) => key !== 'farm')
  const quantityStatus = view.report?.status.startsWith('Quantity') ? view.report.status
    : view.history?.find(item => item.status.startsWith('Quantity'))?.status
  const approvalLabel = {
    QuantityPending: 'Chờ Admin phê duyệt',
    QuantityReturned: 'Admin đã trả lại yêu cầu',
    QuantityApproved: 'Đã phê duyệt yêu cầu cấp phát',
  }[quantityStatus]
  const showSubmit = editable || (view.requiresQuantityApproval && (!quantityStatus || quantityStatus === 'QuantityReturned'))

  function updateEntry(id, fields) {
    setEntries(previous => ({ ...previous, [id]: { ...previous[id], ...fields } }))
  }

  async function submit(event) {
    event.preventDefault()
    if (tab !== 'summary' || busy || !canSubmit) return
    setBusy(true)
    setError('')
    try {
      const latest = await api.request(path)
      const latestRows = quantityRows(latest, true)
      if (!latest.canRequestQuantities || latest.jobStatus !== view.jobStatus || latest.jobRevision !== view.jobRevision ||
          spares.some(spare => !latestRows.some(row => row.id === spare.typeId)) ||
          latestRows.some(row => quantityError(row, entries[row.id]))) {
        onRefresh(latest)
        setError(latest.quantityRequestBlockedReason || 'Nhiệm vụ hoặc tồn kho đã thay đổi. Kiểm tra lại yêu cầu trước khi gửi.')
        return
      }
      onSaved(await api.request(path + '/quantities', {
        method: 'POST', retry: false, body: { expectedRevision: view.jobRevision, spares },
      }))
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }

  const mainTab = <>
    <div className="quantity-request-heading">
      <div><h3>Thiết bị cần lắp đặt</h3><p>Theo phương án khảo sát và đề xuất đã được phê duyệt.</p></div>
      {validMain && <Tag>{mainTotal} thiết bị</Tag>}
    </div>
    {farmLines && <section className="quantity-request-group">
      <h4>Dùng chung toàn Farm</h4>
      <MainEquipmentList lines={farmLines} />
    </section>}
    {zoneGroups.length === 1 && <section className="quantity-request-group">
      <h4>{stockScope(zoneGroups[0][1][0])}</h4>
      <MainEquipmentList lines={zoneGroups[0][1]} />
    </section>}
    {zoneGroups.length > 1 && <Collapse size="small" defaultActiveKey={[zoneGroups[0][0]]}
      items={zoneGroups.map(([key, lines]) => ({
        key, label: stockScope(lines[0]), children: <MainEquipmentList lines={lines} />,
      }))} />}
    {validMain && <p className="quantity-request-muted">Số lượng lắp chính được lấy từ phương án đã duyệt.</p>}
  </>

  const sparesTab = <>
    <div className="quantity-request-heading">
      <div><h3>Đề xuất thiết bị dự phòng</h3><p>Chọn số lượng dự phòng dựa trên tồn kho khả dụng.</p></div>
    </div>
    <div className="quantity-request-spares">
      <div className="quantity-request-spare-grid quantity-request-spare-header">
        <span>Thiết bị</span><span>Lắp chính</span><span>Kho khả dụng</span>
        <span>Dự phòng tối đa</span><span>Số lượng đề nghị</span>
      </div>
      <ul className="quantity-request-list quantity-request-spare-list">
      {rows.map(row => {
        const entry = entries[row.id]
        const quantity = entry?.quantity ?? 0
        const overLimit = row.maximum != null && quantity > row.maximum
        return <li key={row.id}>
          <div className="quantity-request-spare-grid">
            <div><strong>{row.name}</strong><small>{[...new Set(row.lines.map(stockScope))].join(' · ')} · {row.sku || 'Chưa có SKU'}</small></div>
            <div><small>Lắp chính</small>{row.main}</div>
            <div><small>Kho khả dụng</small>{row.available == null ? <span>Chưa xác định</span>
              : row.available > 0 ? <Tag color="green">Còn {row.available}</Tag> : <span>Không còn dự phòng</span>}</div>
            <div><small>Dự phòng tối đa</small>{row.maximum == null ? '—' : <Tag color={row.maximum > 0 ? 'green' : undefined}>Tối đa {row.maximum}</Tag>}</div>
            <div>
              <small>Số lượng đề nghị</small>
              {editable ? <div className="quantity-request-stepper" role="group" aria-label={'Số lượng đề nghị cho ' + row.name}>
                <Button htmlType="button" shape="round" aria-label={'Giảm số lượng ' + row.name}
                  disabled={busy || quantity === 0}
                  onClick={() => updateEntry(row.id, { quantity: quantity - 1 })}>−</Button>
                <output aria-live="polite">{quantity}</output>
                <Button htmlType="button" shape="round" aria-label={'Tăng số lượng ' + row.name}
                  disabled={busy || row.maximum == null || quantity >= row.maximum}
                  onClick={() => updateEntry(row.id, { quantity: quantity + 1 })}>+</Button>
              </div> : quantity}
            </div>
          </div>
          {editable && overLimit && <Alert type="warning" showIcon message={quantityError(row, entry)}
            action={row.maximum === 0 && <Button htmlType="button" size="small" disabled={busy}
              onClick={() => updateEntry(row.id, { quantity: 0 })}>Đặt về 0</Button>} />}
        </li>
      })}
      </ul>
    </div>
    {editable && removedSelections && <Alert type="warning" showIcon message="Một SKU đã rời khỏi yêu cầu."
      action={<Button htmlType="button" disabled={busy} onClick={() => setEntries(previous =>
        Object.fromEntries(rows.filter(row => previous[row.id]).map(row => [row.id, previous[row.id]])))}>
        Bỏ lựa chọn của SKU đó
      </Button>} />}
  </>

  const summaryTab = <>
    <div className="quantity-request-heading">
      <h3>Tổng hợp yêu cầu cấp phát</h3><Tag>{mainTotal + spareTotal} thiết bị</Tag>
    </div>
    <Table className="quantity-request-summary-table" size="small" rowKey="id" dataSource={rows} pagination={false} tableLayout="fixed"
      locale={{ emptyText: 'Chưa có thiết bị trong yêu cầu.' }} columns={[
        { title: 'Thiết bị', key: 'name', render: (_, row) => <div>
          <strong>{row.name}</strong><small>{row.sku || 'Chưa có SKU'}</small>
        </div> },
        { title: 'Lắp chính', dataIndex: 'main', align: 'right', width: '18%' },
        { title: 'Dự phòng', key: 'spare', align: 'right', width: '18%', render: (_, row) => entries[row.id]?.quantity ?? 0 },
        { title: 'Tổng', key: 'total', align: 'right', width: '14%', render: (_, row) => row.main + (entries[row.id]?.quantity ?? 0) },
      ]} />
    <dl className="quantity-request-totals">
      <div><dt>Thiết bị lắp chính</dt><dd>{mainTotal}</dd></div>
      <div><dt>Thiết bị dự phòng</dt><dd>{spareTotal}</dd></div>
      <div><dt>Tổng yêu cầu cấp phát</dt><dd>{mainTotal + spareTotal}</dd></div>
    </dl>
    {editable && invalidRows.length > 0 && <Alert type="warning" showIcon
      message={invalidRows[0].name + ' · ' + quantityError(invalidRows[0], entries[invalidRows[0].id])}
      action={<Button size="small" htmlType="button" onClick={() => setTab('spares')}>Xem dự phòng</Button>} />}
    {editable && removedSelections && <Alert type="warning" message="Kiểm tra SKU đã rời khỏi yêu cầu ở tab Thiết bị dự phòng." />}
    {editable && spares.length > 100 && <Alert type="warning" message="Mỗi yêu cầu được đề nghị tối đa 100 SKU dự phòng." />}
    {showSubmit && !editable && <Alert type="warning" showIcon message={!stockVerified ? 'Chưa xác định tồn kho.'
      : view.quantityRequestBlockedReason || 'Backend chưa xác nhận nhiệm vụ có thể gửi yêu cầu số lượng.'} />}
    {showSubmit && <div className="quantity-request-actions">
      <Button type="primary" htmlType="submit" loading={busy} disabled={!canSubmit}>Gửi yêu cầu Admin duyệt</Button>
    </div>}
  </>

  return <form onSubmit={submit} className="quantity-request">
    <header><span>Công việc #{view.jobId} · {view.farmName}</span>{approvalLabel &&
      <Tag color={quantityStatus === 'QuantityApproved' ? 'green' : undefined}>{approvalLabel}</Tag>}</header>
    {quantityStatus === 'QuantityReturned' && view.report?.reviewReason &&
      <Alert type="warning" showIcon message={view.report.reviewReason} />}
    {view.report?.status === 'QuantityApproved' &&
      <Alert type="success" message="Mở bước Nhận thiết bị để xem điều kiện nhận hàng và chọn serial." />}
    {!validMain && <Alert type="warning" showIcon message="Thiếu dữ liệu thiết bị lắp chính hợp lệ." />}
    {error && <Alert type="error" showIcon message={error} />}
    <Tabs activeKey={tab} onChange={setTab} destroyOnHidden items={[
      { key: 'main', label: 'Thiết bị lắp chính', children: mainTab },
      { key: 'spares', label: 'Thiết bị dự phòng', children: sparesTab },
      { key: 'summary', label: 'Tổng hợp yêu cầu', children: summaryTab },
    ]} />
  </form>
}

function StockSerialSelect({ path, typeId, proposalLineId, value, seen, disabled, label, invalid, onChange }) {
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const query = useApiQuery(JSON.stringify([path, typeId, proposalLineId, search]), signal =>
    api.request(path + '/serials', { signal, toast: false, query: { typeId, proposalLineId: proposalLineId ?? undefined, search } }),
  open && !disabled)
  const options = (query.data ?? []).map(serial => ({
    value: serial, label: serial, disabled: serial !== value && seen.has(serial),
  }))
  if (value && !options.some(option => option.value === value)) options.unshift({ value, label: value })
  return <Select aria-label={label} status={invalid ? 'error' : undefined} value={value || undefined}
    style={{ width: '100%' }} disabled={disabled} allowClear showSearch={{ filterOption: false, onSearch: setSearch }} loading={query.loading}
    placeholder="Chọn thiết bị trong kho" options={options}
    notFoundContent={query.error?.message || (query.loading ? 'Đang tải serial…' : 'Không có serial khả dụng.')}
    onOpenChange={next => { setOpen(next); if (!next) setSearch('') }}
    onChange={onChange} />
}

function StockPickupModal({ group, path, usedElsewhere, disabled, onApply, onClose }) {
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState(() => [...new Set(group.entries.flatMap(entry => entry.serials).filter(Boolean))])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const first = group.entries[0]
  const query = useApiQuery(JSON.stringify([path, group.id, search]), signal =>
    api.request(path + '/serials', { signal, toast: false,
      query: { typeId: group.id, proposalLineId: first.proposalLineId ?? undefined, search } }), !disabled)
  const capacity = group.entries.reduce((sum, entry) => sum + entry.serials.length, 0)
  const options = [...new Set([...selected, ...(query.data ?? [])])].filter(serial =>
    selected.includes(serial) || !usedElsewhere.has(serial))

  async function apply() {
    if (disabled || busy || selected.length > capacity) return
    const retained = new Set()
    const next = group.entries.map(entry => ({ ...entry, serials: entry.serials.map(serial => {
      if (!serial || !selected.includes(serial) || retained.has(serial)) return ''
      retained.add(serial)
      return serial
    }) }))
    const added = selected.filter(serial => !retained.has(serial))
    for (const entry of next) entry.serials = entry.serials.map(serial => serial || added.shift() || '')
    setBusy(true)
    setError('')
    try {
      const verified = {}
      for (const entry of next) {
        for (const [index, serial] of entry.serials.entries()) {
          if (!serial) continue
          const result = await api.request(path + '/check-serial', { method: 'POST', retry: false, toast: false,
            body: { typeId: entry.typeId, proposalLineId: entry.proposalLineId, serial } })
          if (!result.valid) throw new Error(serial + ' · ' + result.message)
          verified[fieldKey(entry, index)] = { ...result, serial }
        }
      }
      onApply(next, verified)
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  return <Modal title="Chọn thiết bị từ kho" open width={880} onCancel={onClose}
    closable={!busy} keyboard={!busy} maskClosable={false}
    footer={<><Button disabled={busy} onClick={onClose}>Hủy</Button>
      <Button type="primary" className="stock-pickup-confirm" loading={busy}
        disabled={disabled || selected.length > capacity} onClick={apply}>Xác nhận lựa chọn</Button></>}>
    <div className="stock-pickup-modal">
      <div className="stock-pickup-heading"><strong>{group.name} · {group.sku || 'Chưa có SKU'}</strong>
        <Tag>Đã chọn {selected.length}/{capacity}</Tag></div>
      <Input.Search placeholder="Tìm theo mã serial" aria-label="Tìm theo mã serial" maxLength={120}
        allowClear loading={query.loading} disabled={busy || disabled}
        onSearch={setSearch} onChange={event => { if (!event.target.value) setSearch('') }} />
      {error && <Alert type="error" showIcon message={error} />}
      {query.error && <Alert type="warning" showIcon message={query.error.message}
        action={<Button size="small" onClick={query.reload}>Thử lại</Button>} />}
      <div className="stock-pickup-options" aria-busy={query.loading}>
        {options.map(serial => {
          const checked = selected.includes(serial)
          return <div key={serial} className="stock-pickup-option">
            <Checkbox checked={checked} disabled={busy || disabled || (!checked && selected.length >= capacity)}
              onChange={event => setSelected(previous => event.target.checked ? [...previous, serial] : previous.filter(code => code !== serial))}>
              {serial}
            </Checkbox>
            <Tag color={checked ? 'blue' : 'green'}>{checked ? 'Đã chọn' : 'Khả dụng'}</Tag>
          </div>
        })}
        {!options.length && !query.error && <Empty image={Empty.PRESENTED_IMAGE_SIMPLE}
          description={query.loading ? 'Đang tải serial…' : 'Không còn thiết bị phù hợp để nhận tại kho.'} />}
      </div>
    </div>
  </Modal>
}

function StockPreparationForm({ view, path, onSaved, fixedSpares = false }) {
  const report = view.supplement && view.report?.status === 'Approved' ? null : view.report
  const [main, setMain] = useState(() => view.requirements.map(line => ({
    proposalLineId: line.lineId, typeId: line.typeId, serials: Array.from({ length: line.quantity }, (_, i) =>
      report?.entries.find(x => x.proposalLineId === line.lineId)?.serials[i] ?? ''),
  })))
  const [spares, setSpares] = useState(() => fixedSpares
    ? (view.report?.spareQuantities ?? []).map(item => ({ ...item, proposalLineId: null,
      serials: Array.from({ length: item.quantity }, (_, index) =>
        view.report?.entries.find(entry => entry.proposalLineId == null && entry.typeId === item.typeId)?.serials[index] ?? '') }))
    : view.supplement ? [] : view.report?.entries.filter(x => x.proposalLineId == null) ?? [])
  const [note, setNote] = useState(report?.note ?? '')
  const [checks, setChecks] = useState({})
  const [pending, setPending] = useState(false)
  const [checking, setChecking] = useState({})
  const [error, setError] = useState('')
  const [confirm, setConfirm] = useState(false)
  const [draftNotice, setDraftNotice] = useState('')
  const [addSpare, setAddSpare] = useState(false)
  const [spareType, setSpareType] = useState('')
  const [picker, setPicker] = useState(null)
  const entries = [...main, ...spares]
  const seen = new Map()
  for (const entry of entries) for (const serial of entry.serials) {
    const code = serial.trim()
    if (code) seen.set(code, (seen.get(code) ?? 0) + 1)
  }
  const codeCount = groups => groups.reduce((sum, entry) => sum + entry.serials.filter(value => value.trim()).length, 0)
  const totalMain = view.requirements.reduce((sum, line) => sum + line.quantity, 0)
  const filledMain = codeCount(main)
  const spareCount = spares.reduce((sum, entry) => sum + entry.serials.length, 0)
  const allowedSpare = entry => fixedSpares ? entry.quantity : view.types.find(type => type.id === entry.typeId)?.available ?? 0
  const serialChecked = (entry, index) => {
    const code = entry.serials[index].trim()
    const result = checks[fieldKey(entry, index)]
    return code && seen.get(code) === 1 && result?.serial === code && result.valid
  }
  const ready = totalMain + spareCount <= 1000 && filledMain === totalMain && spares.every(x => (fixedSpares || x.reason?.trim()) && x.serials.length > 0 && x.serials.length <= allowedSpare(x)) &&
    entries.every(entry => entry.serials.every((_, index) => serialChecked(entry, index)))

  async function check(entry, index, serial = entry.serials[index].trim()) {
    const key = fieldKey(entry, index)
    if (!serial || seen.get(serial) > 1 || checking[key] || pending) return
    setChecking(state => ({ ...state, [key]: true }))
    try {
      const response = await api.request(path + '/check-serial', { method: 'POST', retry: false,
        body: { typeId: entry.typeId, proposalLineId: entry.proposalLineId, serial } })
      setChecks(state => ({ ...state, [key]: { ...response, serial } }))
    } catch (err) { setChecks(state => ({ ...state, [key]: { serial, valid: false, message: err.message } })) }
    finally { setChecking(state => ({ ...state, [key]: false })) }
  }

  async function save(submit) {
    if (pending || (submit && !ready)) return
    setPending(true); setError(''); setDraftNotice('')
    try {
      const result = await api.request(path + (submit ? '/submit' : ''), { method: submit ? 'POST' : 'PUT', retry: false,
        toastMessage: submit ? 'Đã gửi báo cáo đề nghị xuất kho.' : 'Đã lưu nháp.',
        body: { expectedRevision: view.jobRevision, entries, note } })
      setConfirm(false)
      if (!submit) setDraftNotice('Đã lưu nháp.')
      onSaved(result)
    } catch (err) {
      setConfirm(false); setError(err.message)
      if (submit) setChecks({})
    }
    finally { setPending(false) }
  }

  function updateEntry(entry, patch) {
    const change = items => items.map(item => item === entry ? { ...item, ...patch } : item)
    if (entry.proposalLineId == null) setSpares(change)
    else setMain(change)
  }

  function serialFields(entry) {
    return entry.serials.map((value, index) => {
      const key = fieldKey(entry, index)
      const serial = value.trim()
      const duplicate = serial && seen.get(serial) > 1
      const result = checks[key]?.serial === serial ? checks[key] : null
      return <div key={key} className="app-ui-grid stock-serial-fields">
        <div><span>Số sê-ri {index + 1}</span>
          <StockSerialSelect path={path} typeId={entry.typeId} proposalLineId={entry.proposalLineId}
            value={value} seen={seen} label={'Số sê-ri ' + (index + 1) + ' · ' + (view.types.find(type => type.id === entry.typeId)?.name ?? '')}
            disabled={Boolean(pickupLocked || checking[key])} invalid={Boolean(duplicate || result?.valid === false)}
          onChange={selected => {
            if (selected && selected !== value && seen.has(selected)) return
            updateEntry(entry, { serials: entry.serials.map((x, i) => i === index ? selected ?? '' : x) })
            setChecks(state => ({ ...state, [key]: null }))
            if (selected) void check(entry, index, selected)
          }}
          /></div>
        <div><button type="button" className="app-ui-button" disabled={!serial || duplicate || checking[key]}
          onClick={() => check(entry, index)}>{checking[key] ? 'Đang kiểm tra…' : 'Kiểm tra'}</button>
          {duplicate ? <p role="alert">Số sê-ri bị trùng trong báo cáo.</p>
            : result ? <p role={result.valid ? 'status' : 'alert'}>{result.message}</p> : serial && <p>Chưa kiểm tra</p>}</div>
      </div>
    })
  }

  const summary = <p>Thiết bị chính đã chọn {filledMain}/{totalMain} · Dự phòng {spareCount} · Tổng đề nghị xuất {totalMain + spareCount}</p>
  const waitingForPickup = view.canReceiveEquipment == null && view.serialEntryOpensAt && view.serverTime &&
    Date.parse(view.serverTime) < Date.parse(view.serialEntryOpensAt)
  const groups = fixedSpares ? Array.from(Map.groupBy(entries, entry => entry.typeId), ([id, group]) => {
    const product = view.types.find(type => type.id === id)
    const lines = view.requirements.filter(line => line.typeId === id)
    return { id, entries: group, name: product?.name ?? lines[0]?.name ?? 'Thiết bị',
      sku: product?.sku ?? lines[0]?.sku, scopes: [...new Set(lines.map(stockScope))],
      main: group.reduce((sum, entry) => sum + (entry.proposalLineId == null ? 0 : entry.serials.length), 0),
      spare: group.find(entry => entry.proposalLineId == null)?.serials.length ?? 0 }
  }) : []
  const picking = groups.find(group => group.id === picker)
  const scopeGroups = Map.groupBy(groups, group => group.scopes.includes('Dùng chung toàn Farm')
    ? 'Dùng chung toàn Farm' : 'Thiết bị theo Zone')
  const selectedCount = codeCount(entries)
  const total = totalMain + spareCount
  const pickupBlocked = view.canReceiveEquipment === false
  const pickupLocked = pending || pickupBlocked || Boolean(waitingForPickup)
  return <>
    {view.report?.reviewReason && <p role="alert">Lý do cần chỉnh sửa: {view.report.reviewReason}</p>}
    {fixedSpares ? <div className="stock-pickup">
      <div className="stock-pickup-heading">
        <div><strong>Công việc #{view.jobId} · {view.farmName}</strong>
          {view.serialEntryOpensAt && <p>Được nhận thiết bị từ {time(view.serialEntryOpensAt)}</p>}</div>
        <strong>Đã chọn {selectedCount}/{total} thiết bị</strong>
      </div>
      <Progress percent={total ? Math.round(selectedCount * 100 / total) : 0} showInfo={false} strokeColor="#176346" />
      {view.canReceiveEquipment === true && <Alert type="success" showIcon message="Đã duyệt số lượng. Có thể nhận thiết bị tại kho." />}
      {pickupBlocked && <Alert type="info" showIcon message={view.equipmentPickupBlockedReason || 'Chưa đủ điều kiện nhận thiết bị.'} />}
      {waitingForPickup && <Alert type="info" showIcon message="Chưa đến giờ nhận thiết bị tại kho HQ." />}
      <section className="stock-pickup-list">
        <h3>Thiết bị cần nhận</h3>
        <div className="stock-pickup-row stock-pickup-labels"><span>Thiết bị</span><span>Chính</span>
          <span>Dự phòng</span><span>Đã chọn</span><span>Thao tác</span></div>
        {[...scopeGroups].map(([scope, devices]) => <div key={scope}>
          <h4>{scope}</h4>
          {devices.map(group => <div key={group.id} className="stock-pickup-row">
          <div><strong>{group.name}</strong><small>{[...group.scopes, group.sku].filter(Boolean).join(' · ')}</small></div>
          <div><small>Chính</small>{group.main}</div>
          <div><small>Dự phòng</small>{group.spare}</div>
          <div><small>Đã chọn</small>{codeCount(group.entries)}/{group.main + group.spare}</div>
          <Button disabled={pickupLocked} onClick={() => setPicker(group.id)}>Chọn thiết bị</Button>
          </div>)}
        </div>)}
      </section>
      <section className="stock-pickup-list">
        <h3>Serial đã chọn</h3>
        {selectedCount === 0 ? <p>Chưa chọn thiết bị.</p> : groups.filter(group => codeCount(group.entries)).map(group =>
          <div key={group.id} className="stock-pickup-selected"><strong>{group.name}</strong>
            <ul>{group.entries.flatMap(entry => entry.serials.map((serial, index) => serial && <li key={fieldKey(entry, index)}>
              <span>{serial} · {entry.proposalLineId == null ? 'Dự phòng' : 'Lắp chính'}</span>
              <Button size="small" type="link" disabled={pickupLocked} aria-label={'Bỏ chọn ' + serial}
                onClick={() => updateEntry(entry, { serials: entry.serials.map((code, slot) => slot === index ? '' : code) })}>Bỏ chọn</Button>
            </li>))}</ul>
          </div>)}
        {selectedCount < total && <p>Còn thiếu {total - selectedCount} thiết bị.</p>}
        {selectedCount === total && total > 0 && !ready &&
          <p>Mở «Chọn thiết bị» để xác nhận lại các serial đã chọn trước khi gửi báo cáo.</p>}
      </section>
    </div> : <>
      {view.serialEntryOpensAt && <p>Giờ bắt đầu nhận thiết bị theo lịch {time(view.serialEntryOpensAt)}</p>}
      <p>{waitingForPickup ? 'Chưa đến giờ nhận thiết bị tại kho HQ.' :
        'Chọn mã serial khớp với từng thiết bị thực tế nhận tại kho trước khi gửi đề nghị xuất kho.'}</p>
    </>}
    <fieldset disabled={pickupLocked} className={fixedSpares ? 'management-form stock-pickup-note' : 'management-form'}>
      {!fixedSpares && [...new Map(view.requirements.map(line => [line.zoneId, line.zoneName]))].map(([id, name]) =>
        <details key={id} open><summary>{name}</summary>
          {view.requirements.filter(line => line.zoneId === id).map(line => {
            const entry = main.find(x => x.proposalLineId === line.lineId)
            const product = view.types.find(x => x.id === line.typeId)
            return <SectionCard key={line.lineId} title={line.name}>
              {product && <CatalogProductImage product={product} imagePath={path + '/types/' + product.id + '/image'} />}
              <p>SKU {line.sku ?? '—'} · Đã chọn {codeCount([entry])}/{line.quantity}</p>
              {serialFields(entry)}
            </SectionCard>
          })}
        </details>)}
      {!view.supplement && !fixedSpares && <SectionCard title="Thiết bị dự phòng">
        {!fixedSpares && <div className="app-ui-actions">
          <button className="app-ui-button" type="button" aria-pressed={!addSpare && !spares.length} onClick={() => {
            setAddSpare(false); setSpares([])
          }}>Không cần thiết bị dự phòng</button>
          <button className="app-ui-button" type="button" onClick={() => setAddSpare(true)}>Thêm thiết bị dự phòng</button>
        </div>}
        {addSpare && <div className="app-ui-actions"><label>Loại thiết bị<select value={spareType} onChange={e => setSpareType(e.target.value)}>
          <option value="">Chọn loại thiết bị</option>
          {view.types.filter(type => type.available > 0 && !spares.some(x => x.typeId === type.id)).map(type =>
            <option key={type.id} value={type.id}>{type.name} · {type.sku} · Khả dụng {type.available}</option>)}
        </select></label>
          <button type="button" className="app-ui-button" disabled={!spareType} onClick={() => {
            const typeId = Number(spareType)
            if (spares.some(x => x.typeId === typeId)) return
            setSpares(items => [...items, { proposalLineId: null, typeId, serials: [''], reason: '' }]); setSpareType('')
          }}>Thêm loại</button>
        </div>}
        {spares.map(entry => {
          const product = view.types.find(x => x.id === entry.typeId)
          return <SectionCard title={product?.name ?? 'Thiết bị dự phòng'} key={entry.typeId}
            actions={!fixedSpares && <button type="button" className="app-ui-button" onClick={() => setSpares(items => items.filter(x => x !== entry))}>Bỏ loại này</button>}>
            <p>SKU {product?.sku ?? '—'} · {fixedSpares ? 'Đã duyệt' : 'Khả dụng'} {allowedSpare(entry)}</p>
            {!fixedSpares && <label>Số lượng dự phòng<input type="number" min="0" max={Math.min(1000, allowedSpare(entry))}
              value={entry.serials.length} onChange={e => {
                const value = Math.min(Math.max(entry.serials.length, allowedSpare(entry)), 1000, Number(e.target.value))
                if (Number.isInteger(value) && value >= 0)
                  updateEntry(entry, { serials: Array.from({ length: value }, (_, i) => entry.serials[i] ?? '') })
              }} /></label>}
            {serialFields(entry)}
            {!fixedSpares && <label>Lý do đề xuất<textarea maxLength={1000} value={entry.reason ?? ''}
              onChange={e => updateEntry(entry, { reason: e.target.value })} /></label>}
          </SectionCard>
        })}
      </SectionCard>}
      <label>Ghi chú của kỹ thuật viên<textarea maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      {!fixedSpares && summary}
      {error && <p role="alert">{error}</p>}{draftNotice && <p role="status">{draftNotice}</p>}
      <div className="app-ui-actions">
        <button type="button" className="app-ui-button" onClick={() => save(false)}>Lưu nháp</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={!ready} onClick={() => setConfirm(true)}>
          {fixedSpares ? 'Gửi báo cáo nhận thiết bị cho Admin' : 'Gửi đề nghị xuất kho'}
        </button>
      </div>
    </fieldset>
    {picking && <StockPickupModal key={picking.id} group={picking} path={path} disabled={pickupLocked}
      usedElsewhere={new Set(entries.filter(entry => entry.typeId !== picking.id).flatMap(entry => entry.serials).filter(Boolean))}
      onClose={() => setPicker(null)} onApply={(next, verified) => {
        const replace = items => items.map(entry => next.find(item =>
          item.typeId === entry.typeId && item.proposalLineId === entry.proposalLineId) ?? entry)
        setMain(replace)
        setSpares(replace)
        setChecks(previous => ({ ...previous, ...verified }))
        setPicker(null)
      }} />}
    {confirm && <ManagementDialog title="Gửi báo cáo đề nghị xuất kho"
      onClose={() => { if (!pending) setConfirm(false) }} closeDisabled={pending} closeLabel="Đóng">
      <div className="management-form">
        {summary}
        {note.trim() && <p>Ghi chú: {note}</p>}
        <p>Sau khi gửi, báo cáo sẽ khóa chỉnh sửa cho đến khi quản trị viên xử lý.</p>
      </div>
      <footer>
        <button type="button" className="app-ui-button" disabled={pending} onClick={() => setConfirm(false)}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={pickupLocked || !ready}
          onClick={() => save(true)}>{pending ? 'Đang gửi…' : 'Xác nhận gửi'}</button>
      </footer>
    </ManagementDialog>}
    <StockReportHistory history={view.history} />
  </>
}
