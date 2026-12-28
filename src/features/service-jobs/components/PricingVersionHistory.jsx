import { DataTable } from '../../../shared/ui'
import ManagementDialog from '../../../shared/components/ManagementDialog'

const number = value => value.toLocaleString('vi-VN', { maximumFractionDigits: 3 })

export function pricingDetailColumn(open) {
  return { key: 'actions', header: 'Thao tác', render: (_, row) =>
    <button type="button" className="app-ui-button" style={{ whiteSpace: 'nowrap' }}
      aria-haspopup="dialog" onClick={() => open(row)}>Chi tiết</button> }
}

export function pricingVersionChanges(versions, version, fields) {
  const previous = versions.find(row => row.id === version.id - 1)
  return {
    previous,
    initial: version.id === 1,
    rows: fields.map(({ id, label, unit, read, scale = 1, differenceUnit = unit }) => {
      const after = read(version) / scale
      const before = previous ? read(previous) / scale : null
      const delta = previous ? (read(version) - read(previous)) / scale : null
      return { id, label, unit, before, after, delta, differenceUnit }
    }),
  }
}

export function pricingChangeSummary(versions, version, fields) {
  const { initial, previous, rows } = pricingVersionChanges(versions, version, fields)
  if (initial) return 'Phiên bản khởi tạo'
  if (!previous) return 'Chưa có dữ liệu đối chiếu'
  const changed = rows.filter(row => row.delta !== 0)
  if (changed.length !== 1) return changed.length ? `Thay đổi ${changed.length} thông số` : 'Không đổi'
  const { label, before, after, unit } = changed[0]
  return `${label} · ${number(before)} → ${number(after)} ${unit}`
}

export default function PricingVersionHistory({ versions, version, fields, code, appliedAt, activeId, reload, close }) {
  const { initial, previous, rows } = pricingVersionChanges(versions, version, fields)
  return <ManagementDialog title={code(version)} className="pricing-history-dialog" closeLabel="Đóng hộp thoại" onClose={close}>
    <div className="management-form pricing-history-detail">
      <p>{appliedAt(version)} · {version.updatedByName ?? 'Hệ thống'} · {version.id === activeId ? 'Đang áp dụng' : 'Đã thay thế'}</p>
      <p>{version.changeReason}</p>
      {previous ? <p>Phiên bản liền trước <strong>{code(previous)}</strong></p>
        : initial ? <p>Phiên bản khởi tạo</p>
          : <p>Chưa có dữ liệu đối chiếu. <button type="button" className="app-ui-button" onClick={reload}>Tải lại lịch sử</button></p>}
      {previous && <p>Tổng số thông số thay đổi <strong>{rows.filter(row => row.delta !== 0).length}/{rows.length}</strong></p>}
      <DataTable vietnamese caption={previous ? 'So sánh phiên bản' : 'Thông số phiên bản'} rows={rows} columns={[
        { key: 'label', header: 'Thông số' },
        { key: 'unit', header: 'Đơn vị' },
        ...(previous ? [{ key: 'before', header: 'Giá trị cũ', align: 'end', render: number }] : []),
        { key: 'after', header: previous ? 'Giá trị mới' : 'Giá trị', align: 'end', render: (value, row) =>
          row.delta ? <strong>{number(value)}</strong> : number(value) },
        ...(previous ? [{ key: 'delta', header: 'Chênh lệch', align: 'end', render: (delta, row) =>
          delta === 0 ? 'Không đổi' : <strong>{delta > 0 ? '+' : ''}{number(delta)} {row.differenceUnit}</strong> }] : []),
      ]} />
    </div>
  </ManagementDialog>
}
