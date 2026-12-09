import { useRef, useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'

export function ConsultationChannelDialog({ channel, reviewStatus, consultationId, canChange, onConfirm, onClose }) {
  const [reason, setReason] = useState('')
  const [choice, setChoice] = useState(channel ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const inFlight = useRef(false)
  const withdrawing = choice === 'ONLINE' && channel === 'ON_SITE' && reviewStatus && reviewStatus !== 'WITHDRAWN'
  const reasonRequired = withdrawing && reviewStatus === 'PENDING'
  const valid = canChange && choice && choice !== channel && (!reasonRequired || reason.trim())
  async function submit(event) {
    event.preventDefault()
    if (!valid || inFlight.current) return
    inFlight.current = true
    setBusy(true)
    setError('')
    try { await onConfirm(choice, withdrawing ? reason.trim() : undefined) }
    catch (err) { setError(err.message) }
    finally { inFlight.current = false; setBusy(false) }
  }
  return <ManagementDialog title="Đổi hình thức tư vấn" closeLabel="Đóng hộp thoại" closeDisabled={busy}
    onClose={() => { if (!busy) onClose() }}>
    <form onSubmit={submit} className="consultation-channel-dialog">
      <p>Yêu cầu #{consultationId}</p>
      <fieldset disabled={busy}>
        <legend className="app-ui-sr-only">Hình thức tư vấn</legend>
        <label className="consultation-channel-option">
          <input type="radio" name="consultation-channel" checked={choice === 'ONLINE'}
            onChange={() => setChoice('ONLINE')} aria-labelledby="consultation-option-online" />
          <span><strong id="consultation-option-online">Tư vấn trực tuyến</strong><span>Miễn phí (0 đ).</span>
            <small>Lập báo cáo khảo sát và đề xuất kỹ thuật dựa trên thông tin khách hàng cung cấp.</small></span>
        </label>
        <label className="consultation-channel-option">
          <input type="radio" name="consultation-channel" checked={choice === 'ON_SITE'}
            onChange={() => setChoice('ON_SITE')} aria-labelledby="consultation-option-on-site" />
          <span><strong id="consultation-option-on-site">Tư vấn tại vườn</strong><span>Tính phí theo khoảng cách di chuyển.</span>
            <small>Lập báo cáo chi phí và lịch khảo sát trước khi thực hiện khảo sát thực tế tại vườn.</small></span>
        </label>
      </fieldset>
      {withdrawing && <label>Lý do thu hồi {reasonRequired && '(bắt buộc)'}
        <textarea value={reason} onChange={event => setReason(event.target.value)} maxLength={1000} required={reasonRequired} disabled={busy} />
      </label>}
      {withdrawing && reviewStatus === 'APPROVED' && <p>Hệ thống sẽ xác minh và đóng liên kết thanh toán còn mở trước khi đổi hình thức.</p>}
      {!canChange && <p role="status">Hồ sơ đã thay đổi. Hãy đóng hộp thoại và kiểm tra trạng thái mới nhất.</p>}
      {error && <p role="alert">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={onClose}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!valid || busy}>
          {busy ? 'Đang xác nhận…' : 'Xác nhận thay đổi'}
        </button>
      </footer>
    </form>
  </ManagementDialog>
}
