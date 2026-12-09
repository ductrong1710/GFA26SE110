import { Link } from 'react-router-dom'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { DataTable, SectionCard } from '../../../shared/ui'
import { status, fieldKey } from '../utils/stockPreparation.js'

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
