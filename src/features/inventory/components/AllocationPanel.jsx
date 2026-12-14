import { useState } from 'react'
import { Alert, Checkbox, Form, Input, Select, Space, Table } from 'antd'
import { api } from '../../../shared/api'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import CatalogProductImage from './CatalogProductImage'
import { StockReportHistory } from './StockReportDetails'
import { quantityRows } from '../utils/stockPreparation'

const primary = 'app-ui-button app-ui-button--primary'
const scope = line => line.equipmentScope === 'FARM' ? 'Toàn nông trại' : line.zoneName

export function AllocationTable({ view, amounts, setAmount }) {
  const rows = quantityRows(view, true).map(row => {
    const type = view.types.find(t => t.id === row.id)
    const spare = amounts ? Number(amounts[row.id] || 0) :
      view.report?.spareQuantities?.find(s => s.typeId === row.id)?.quantity ?? 0
    const total = row.main + spare
    return { ...row, type, spare, total, missing: type?.allocatable == null ? null : Math.max(0, total - type.allocatable) }
  })
  const entries = view.report?.entries ?? []
  const pending = !entries.length && view.report?.status !== 'Discarded'
  const number = (title, dataIndex) => ({ title, dataIndex, width: 90, align: 'right' })
  return <Space direction="vertical" style={{ width: '100%', minWidth: 0 }}>
    {pending && rows.some(row => row.missing > 0) &&
      <Alert type="warning" showIcon message="Không đủ tồn kho. Kho cần bổ sung hoặc điều chỉnh yêu cầu trước khi duyệt." />}
    <Table size="small" pagination={false} rowKey="id" dataSource={rows} scroll={{ x: 810 }} columns={[
      { title: 'Thiết bị và phạm vi', key: 'device', render: (_, row) => <Space>
        {row.type && <CatalogProductImage product={row.type}
          imagePath={'/api/installation-jobs/' + view.jobId + '/stock-preparation/types/' + row.id + '/image'} />}
        <div><strong>{row.name}</strong> · {row.sku}
          {row.lines.map(l => <div key={l.lineId}>{scope(l)} × {l.quantity}</div>)}</div>
      </Space> },
      number('Chính', 'main'),
      { ...number('Dự phòng', 'spare'), width: 116, render: (n, row) => setAmount
        ? <Input type="number" min={0} step={1} max={1000} aria-label={'Dự phòng ' + row.sku}
          value={amounts[row.id] ?? 0} onChange={e => setAmount(row.id, e.target.value)} /> : n },
      number('Tổng', 'total'),
      ...(pending ? [
        { ...number('Đã giữ', 'held'), render: (_, row) => row.type?.heldForJob ?? '—' },
        number('Khả dụng bổ sung', 'available'),
        { ...number('Thiếu', 'missing'), render: n => n > 0 ? <strong role="alert">{n}</strong> : n ?? '—' },
      ] : []),
    ]} />
    {entries.map(entry => {
      const line = view.requirements.find(l => l.lineId === entry.proposalLineId)
      const row = rows.find(r => r.id === entry.typeId)
      return <div key={entry.proposalLineId ?? 'spare-' + entry.typeId} style={{ overflowWrap: 'anywhere' }}>
        <strong>{row?.name} · {row?.sku} · {line ? 'Chính · ' + scope(line) : 'Dự phòng'} ({entry.serials.length})</strong>
        <div>{entry.serials.join(', ')}</div>
      </div>
    })}
  </Space>
}

export default function AllocationPanel({ view, path, onSaved, offline }) {
  const [amounts, setAmounts] = useState({})
  const [checked, setChecked] = useState(false)
  const [serial, setSerial] = useState()
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const { report } = view
  const editing = view.canRequestQuantities
  const spares = view.types.map(t => ({ typeId: t.id, quantity: Number(amounts[t.id] || 0) }))
  const invalid = spares.some(s => !Number.isSafeInteger(s.quantity) || s.quantity < 0 || s.quantity > 1000)
  const disabled = busy || offline
  async function send(route, data) {
    if (disabled) return
    setBusy(true)
    setError('')
    try {
      const result = await api.request(path + route, { method: 'POST', retry: false,
        body: { expectedRevision: view.jobRevision, ...data } })
      onSaved(result)
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }
  return <Space direction="vertical" size="middle" style={{ width: '100%', minWidth: 0 }}>
    <strong>{view.farmName} · {view.supplement ? 'Thiết bị cần bổ sung' : 'Thiết bị theo phương án đã duyệt'}</strong>
    {report?.reviewReason && <Alert type="warning" message={report.reviewReason} />}
    <AllocationTable view={view} amounts={editing ? amounts : undefined}
      setAmount={editing ? (id, value) => setAmounts(old => ({ ...old, [id]: value })) : undefined} />
    {editing && <>
      <p>Để 0 nếu không cần dự phòng. Kho sẽ kiểm tra lại số lượng khi duyệt.</p>
      {invalid && <p role="alert">Số lượng phải là số nguyên từ 0 đến 1.000.</p>}
      <button className={primary} disabled={disabled || invalid} onClick={() => send('/quantities', { spares })}>Gửi yêu cầu cấp phát</button>
    </>}
    {!editing && !report && <p>{view.quantityRequestBlockedReason}</p>}
    {view.serialEntryOpensAt && report?.status === 'PickupBlocked' && <p>Giờ nhận dự kiến {time(view.serialEntryOpensAt)}</p>}
    {view.pickupIssue && <Alert type="warning" message={view.pickupIssue} />}
    {view.receivedAt && <Alert type="success" message={'Đã nhận thiết bị lúc ' + time(view.receivedAt) +
      (view.jobStatus === 'READY_TO_TRAVEL' ? ' · Sẵn sàng khởi hành' : '')} />}
    {report?.status === 'Allocated' && <>
      <div>Được nhận từ <strong>{time(view.serialEntryOpensAt)}</strong>. Với cảm biến không có tem, đối chiếu loại, số lượng và tình trạng.</div>
      {!view.canReceiveEquipment && <Alert type="info" message={view.equipmentPickupBlockedReason} />}
      <Checkbox checked={checked} disabled={disabled || !view.canReceiveEquipment || Boolean(serial || reason)}
        onChange={e => setChecked(e.target.checked)}>Tôi đã nhận đủ thiết bị đúng loại và tình trạng.</Checkbox>
      <button className={primary} disabled={disabled || !view.canReceiveEquipment || !checked || Boolean(serial || reason)}
        onClick={() => send('/receive', { reportId: report.id, receivedInFull: true })}>Xác nhận đã nhận thiết bị</button>
      <details><summary>Báo thiếu hoặc hỏng tại kho</summary>
        <Form layout="vertical" component="div">
          <Form.Item label="Mã nội bộ cần đối soát"><Select allowClear showSearch value={serial}
            onChange={value => { setSerial(value); setChecked(false) }}
            options={report.entries.flatMap(e => e.serials.map(value => ({ value, label: value })))} /></Form.Item>
          <Form.Item label="Tình trạng thực tế"><Input.TextArea maxLength={800} value={reason}
            onChange={e => { setReason(e.target.value); setChecked(false) }} /></Form.Item>
          <button className="app-ui-button" disabled={disabled || !serial || !reason.trim()}
            onClick={() => send('/discrepancy', { reportId: report.id, serial, reason })}>Gửi báo cáo sự cố</button>
        </Form>
      </details>
    </>}
    {error && <p role="alert">{error}</p>}
    {view.history?.length > 0 && <details><summary>Lịch sử cấp phát</summary>
      <StockReportHistory history={view.history} /></details>}
  </Space>
}
