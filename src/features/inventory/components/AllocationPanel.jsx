import { useState } from 'react'
import { Alert, Button, Checkbox, Form, Input, Select, Table } from 'antd'
import { api } from '../../../shared/api'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import CatalogProductImage from './CatalogProductImage'
import { StockReportHistory } from './StockReportDetails'
import { allocationSummary } from '../utils/stockPreparation'
import Icon from '../../../shared/components/Icon'
import '../styles/allocation.css'

const primary = 'app-ui-button app-ui-button--primary'
const scope = line => line.equipmentScope === 'FARM' ? 'Toàn nông trại' : line.zoneName || 'Chưa có tên khu vực'

function SpareControl({ row, onChange, disabled }) {
  const name = row.sku || row.name
  return <div className="allocation-counter">
    <button type="button" aria-label={'Giảm dự phòng ' + name} disabled={disabled || row.spare <= 0}
      onClick={() => onChange(row.id, row.spare - 1)}>−</button>
    <input aria-label={'Dự phòng ' + name} inputMode="numeric" value={row.input}
      disabled={disabled} aria-invalid={row.invalid} onFocus={event => event.target.select()}
      onBlur={() => { if (row.input === '') onChange(row.id, 0) }}
      onChange={event => onChange(row.id, event.target.value)} />
    <button type="button" aria-label={'Tăng dự phòng ' + name} disabled={disabled || row.spare >= 1000}
      onClick={() => onChange(row.id, row.spare + 1)}>+</button>
  </div>
}

export function AllocationTable({ view, summary = allocationSummary(view), amounts, setAmount, disabled, admin, invalidIds = [] }) {
  const { rows, main, spare, total, missing, unknown } = summary
  const entries = view.report?.entries ?? []
  const pending = Boolean(setAmount) || (!entries.length && !['Discarded', 'Approved'].includes(view.report?.status))
  const number = (title, dataIndex, width = 76) => ({ title, dataIndex, width, align: 'center',
    render: n => n ?? '—' })
  return <div className="allocation-data">
    <Table size="small" tableLayout="fixed" pagination={false} rowKey="id" dataSource={rows}
      locale={{ emptyText: 'Chưa có thiết bị trong phương án.' }} scroll={{ x: setAmount ? 808 : 764 }} columns={[
      { title: 'Thiết bị và phạm vi', key: 'device', render: (_, row) => <div className="allocation-device">
        <div className="allocation-photo"><Icon name="image" size={21} />
          {row.type && <CatalogProductImage product={row.type}
            imagePath={'/api/installation-jobs/' + view.jobId + '/stock-preparation/types/' + row.id + '/image'} />}
        </div>
        <div><strong>{row.name}</strong><small>{row.sku || 'Chưa có SKU'}</small>
          {row.lines.map(line => <span key={line.lineId}>{scope(line)} × {line.quantity}</span>)}</div>
      </div> },
      number('Chính', 'main'),
      { ...number('Dự phòng', 'spare', setAmount ? 136 : 92), render: (n, row) => setAmount
        ? <SpareControl row={{ ...row, input: amounts[row.id] ?? 0, invalid: invalidIds.includes(row.id) }} onChange={setAmount} disabled={disabled} /> : n },
      { ...number('Tổng', 'total'), render: n => <strong>{n}</strong> },
      ...(pending ? [
        { ...number('Đã giữ', 'held'), render: (_, row) => row.type?.heldForJob ?? '—' },
        number('Khả dụng bổ sung', 'available', 102),
        { ...number('Thiếu', 'missing'), render: n => n > 0 ? <strong className="allocation-short">{n}</strong> : n ?? '—' },
      ] : []),
    ]} />
    <dl className="allocation-summary" aria-live="polite">
      <div><dt>Thiết bị chính</dt><dd>{main}</dd></div>
      <div><dt>Thiết bị dự phòng</dt><dd>{spare}</dd></div>
      <div><dt>Tổng yêu cầu</dt><dd>{total}</dd></div>
    </dl>
    {pending && (missing > 0
      ? <Alert type="error" showIcon title={'Kho thiếu ' + missing + ' thiết bị. Cần bổ sung hoặc điều chỉnh yêu cầu trước khi duyệt.'} />
      : unknown ? <Alert type="warning" showIcon title="Chưa xác định đủ số liệu tồn kho." />
      : admin && view.report?.status === 'AllocationPending' && <Alert type="success" showIcon title="Kho đủ số lượng thiết bị để cấp phát." />)}
    {!setAmount && entries.length > 0 && <section className="allocation-serials">
      <h3>{view.receivedAt ? 'Thiết bị đã nhận' : 'Thiết bị được cấp'} · {entries.reduce((n, e) => n + e.serials.length, 0)} thiết bị</h3>
      {entries.map(entry => {
        const line = view.requirements.find(l => l.lineId === entry.proposalLineId)
        const row = rows.find(r => r.id === entry.typeId)
        return <div key={entry.proposalLineId ?? 'spare-' + entry.typeId}>
          <strong>{row?.name} · {row?.sku} · {line ? 'Chính · ' + scope(line) : 'Dự phòng'} ({entry.serials.length})</strong>
          <div>{entry.serials.map(code => <code key={code}>{code}</code>)}</div>
        </div>
      })}
    </section>}
  </div>
}

export default function AllocationPanel({ view, path, onSaved, offline }) {
  const [amounts, setAmounts] = useState(() => view.report?.status === 'AllocationRejected'
    ? Object.fromEntries((view.report.spareQuantities ?? []).map(item => [item.typeId, item.quantity])) : {})
  const [invalidIds, setInvalidIds] = useState([])
  function changeAmount(id, value) {
    const valid = /^\d*$/.test(value) && Number(value) <= 1000
    setInvalidIds(old => valid ? old.filter(key => key !== id) : [...new Set([...old, id])])
    if (valid) setAmounts(old => ({ ...old, [id]: value === '' ? '' : Number(value) }))
  }
  const [checked, setChecked] = useState(false)
  const [serial, setSerial] = useState()
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const { report } = view
  const editing = view.canRequestQuantities === true && !['AllocationPending', 'Allocated', 'Approved', 'PickupBlocked'].includes(report?.status)
  const summary = allocationSummary(view, editing ? amounts : undefined)
  const spares = view.types.map(t => ({ typeId: t.id, quantity: Number(amounts[t.id] || 0) }))
  const invalid = invalidIds.length > 0 || spares.some(s => !Number.isSafeInteger(s.quantity) || s.quantity < 0 || s.quantity > 1000)
  const disabled = busy || offline
  async function send(route, data) {
    if (disabled || (route === '/quantities' && (invalid || !summary.total || summary.total > 1000))) return
    setBusy(true)
    setError('')
    try {
      const result = await api.request(path + route, { method: 'POST', retry: false,
        body: { expectedRevision: view.jobRevision, ...data } })
      onSaved(result)
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }
  return <div className="allocation-panel">
    {report?.reviewReason && <Alert type="warning" showIcon title={report.reviewReason} />}
    {editing && <p className="allocation-guide"><Icon name="info" size={17} />
      {view.supplement ? 'Thiết bị chính được lấy từ phạm vi bổ sung đã duyệt. Chỉ nhập số lượng dự phòng nếu cần.'
        : 'Thiết bị chính được lấy tự động từ phương án thuê đã duyệt. Kỹ thuật viên chỉ cần nhập số lượng thiết bị dự phòng nếu cần.'}</p>}
    <AllocationTable view={view} summary={summary} amounts={amounts} disabled={disabled} invalidIds={invalidIds}
      setAmount={editing ? changeAmount : undefined} />
    {editing && <>
      {invalid && <p role="alert">Nhập lại số nguyên từ 0 đến 1.000 cho {summary.rows.filter(row => invalidIds.includes(row.id)).map(row => row.sku || row.name).join(', ')}.</p>}
      {summary.total > 1000 && <p role="alert">Mỗi yêu cầu được cấp tối đa 1.000 thiết bị.</p>}
      <div className="allocation-actions">
        <Button type="primary" loading={busy} icon={<Icon name="send" size={16} />} iconPlacement="end"
          disabled={disabled || invalid || !summary.total || summary.total > 1000}
          onClick={() => send('/quantities', { spares })}>Gửi yêu cầu cấp phát</Button>
      </div>
    </>}
    {!editing && !report && !view.automaticAllocation && <p>{view.quantityRequestBlockedReason}</p>}
    {view.serialEntryOpensAt && report?.status === 'PickupBlocked' && <p>Giờ nhận dự kiến {time(view.serialEntryOpensAt)}</p>}
    {view.pickupIssue && <Alert type="warning" title={view.pickupIssue} />}
    {view.receivedAt && <Alert type="success" title={'Đã nhận thiết bị lúc ' + time(view.receivedAt) +
      (view.jobStatus === 'READY_TO_TRAVEL' ? ' · Đã xuất kho. Kiểm tra lịch công tác trước khi khởi hành.' : '')} />}
    {report?.status === 'Allocated' && <>
      <div>Cần nhận <strong>{summary.total} thiết bị</strong>{view.serialEntryOpensAt && <> · Giờ nhận dự kiến <strong>{time(view.serialEntryOpensAt)}</strong></>}. Với cảm biến không có tem, đối chiếu loại, số lượng và tình trạng.</div>
      {!view.canReceiveEquipment && !view.automaticAllocation && <Alert type="info" title={view.equipmentPickupBlockedReason} />}
      <Checkbox checked={checked} disabled={disabled || !view.canReceiveEquipment || Boolean(serial || reason)}
        onChange={e => setChecked(e.target.checked)}>Tôi đã nhận đủ thiết bị đúng loại và tình trạng.</Checkbox>
      <button className={primary} disabled={disabled || !view.canReceiveEquipment || !checked || Boolean(serial || reason)}
        onClick={() => send('/receive', { reportId: report.id, receivedInFull: true })}>Xác nhận đã nhận thiết bị</button>
      <details><summary>Báo thiếu hoặc hỏng tại kho</summary>
        <Form layout="vertical" component="div">
          <Form.Item label="Mã nội bộ cần đối soát"><Select aria-label="Mã nội bộ cần đối soát" allowClear showSearch value={serial}
            onChange={value => { setSerial(value); setChecked(false) }}
            options={report.entries.flatMap(e => e.serials.map(value => ({ value, label: value })))} /></Form.Item>
          <Form.Item label="Tình trạng thực tế"><Input.TextArea aria-label="Tình trạng thực tế" maxLength={800} value={reason}
            onChange={e => { setReason(e.target.value); setChecked(false) }} /></Form.Item>
          <button className="app-ui-button" disabled={disabled || !serial || !reason.trim()}
            onClick={() => send('/discrepancy', { reportId: report.id, serial, reason })}>Gửi báo cáo sự cố</button>
        </Form>
      </details>
    </>}
    {error && <p role="alert">{error}</p>}
    {view.history?.length > 0 && <details><summary>Lịch sử cấp phát</summary>
      <StockReportHistory history={view.history} /></details>}
  </div>
}
