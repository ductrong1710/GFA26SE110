import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import { displayTime, formatVnd } from '../../utils/display'
import { PaperGroup } from './PaperEvidence'
import { readPaper } from '../../utils/paperEvidence'
export default function ServiceQuoteReview({ plan, busy, submit }) {
  const [lines, setLines] = useState(() => (readPaper(plan.priceLinesJson) ?? []).map(x => ({ publicContentId: x.publicContentId ?? 0, name: x.name ?? '', kind: x.kind ?? 'COMPONENT', quantity: x.quantity, unitPriceVnd: x.unitPriceVnd ?? '', warranty: !!x.warranty, reason: x.reason ?? '' })))
  const [note, setNote] = useState('')
  const [evidence, setEvidence] = useState([])
  const [reading, setReading] = useState(false)
  const [error, setError] = useState('')
  const contract = readPaper(plan.contractSnapshotJson)
  const update = (i, values) => setLines(previous => previous.map((line, index) => index === i ? { ...line, ...values } : line))
  function review(approve) {
    if (busy || reading) return
    if (!note.trim()) { setError('Nhập lý do duyệt hoặc trả phương án.'); return }
    if (approve && lines.some(x => !x.name.trim() || !x.reason.trim() || !Number.isInteger(Number(x.quantity)) || x.quantity < 1 || x.quantity > 1000 || x.unitPriceVnd === '' || !Number.isFinite(Number(x.unitPriceVnd)) || x.unitPriceVnd < 0 || x.unitPriceVnd >= 1e13 || Math.abs(Number(x.unitPriceVnd) * 100 - Math.round(Number(x.unitPriceVnd) * 100)) > 0.001)) {
      setError('Kiểm tra nội dung, căn cứ, số lượng nguyên và đơn giá tối đa hai chữ số thập phân.'); return
    }
    if (approve && lines.some(x => x.warranty) && !evidence.length) { setError('Bổ sung bằng chứng bảo hành.'); return }
    setError('')
    submit({ approve, note: note.trim(), ...(approve && { lines: lines.map(x => ({ ...x, quantity: Number(x.quantity), unitPriceVnd: Number(x.unitPriceVnd) })), warrantyEvidence: evidence }) })
  }
  return <form onSubmit={e => { e.preventDefault(); review(true) }}>
    <fieldset disabled={busy || reading}><legend>Quản trị viên: kết luận bảo hành và báo giá</legend>
      <p>Phiên bản {plan.version ?? '—'}. Kiểm tra hợp đồng và bằng chứng trước khi chốt giá. Có phí phải chờ chủ nông trại đồng ý; 0 đồng chỉ cần quản trị viên duyệt phương án.</p>
      {contract ? <dl><dt>Hợp đồng</dt><dd>#{contract.contractId} · {displayStatus(contract.status)}</dd><dt>Nông trại / Chủ nông trại</dt><dd>#{contract.farmId} / #{contract.ownerId}</dd><dt>Thời hạn hợp đồng</dt><dd>{displayTime(contract.startAt)} – {displayTime(contract.endAt)}</dd><dt>Thiết bị</dt><dd>{contract.code}</dd></dl> : <p>Chưa có thông tin hợp đồng tại thời điểm lập phương án. Kiểm tra hồ sơ trước khi kết luận bảo hành.</p>}
      <p>Tổng tiền đang lưu trên hệ thống: {formatVnd(plan.totalVnd)}. Tổng mới được hệ thống tính lại sau khi duyệt.</p>
      {lines.map((line, i) => <fieldset key={i}><legend>Dòng {i + 1}</legend>
        <label>Loại<select value={line.kind} onChange={e => update(i, { kind: e.target.value })}>{['DEVICE', 'COMPONENT', 'LABOR', 'TRAVEL'].map(k => <option key={k} value={k}>{displayStatus(k)}</option>)}</select></label>
        <label>Nội dung<input required maxLength={200} value={line.name} onChange={e => update(i, { name: e.target.value })} /></label>
        <label>Số lượng<input required min="1" max="1000" step="1" type="number" value={line.quantity} onChange={e => update(i, { quantity: e.target.value })} /></label>
        <label>Đơn giá VND<input required min="0" max="9999999999999.99" step="0.01" type="number" value={line.unitPriceVnd} onChange={e => update(i, { unitPriceVnd: e.target.value })} /></label>
        <label><input type="checkbox" checked={line.warranty} onChange={e => update(i, { warranty: e.target.checked })} />Được bảo hành toàn bộ dòng</label>
        <label>Căn cứ tính phí / bảo hành<input required maxLength={1000} value={line.reason} onChange={e => update(i, { reason: e.target.value })} /></label>
        <button type="button" onClick={() => setLines(lines.filter((_, n) => n !== i))}>Xóa dòng</button>
      </fieldset>)}
      <button type="button" disabled={lines.length >= 100} onClick={() => setLines([...lines, { publicContentId: 0, name: '', kind: 'LABOR', quantity: 1, unitPriceVnd: '', warranty: false, reason: '' }])}>Thêm khoản phí</button>
      {lines.some(x => x.warranty) && <PaperGroup label="Bằng chứng bảo hành" images={evidence} onChange={setEvidence} onBusyChange={setReading} />}
      <label>Ghi chú duyệt phương án<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      <button type="submit" disabled={lines.some(x => x.warranty) && !evidence.length}>Duyệt phương án dịch vụ</button><button type="button" onClick={() => review(false)}>Trả phương án dịch vụ</button>
    </fieldset>{error && <p role="alert">{error}</p>}
  </form>
}
