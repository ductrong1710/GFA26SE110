import { useState } from 'react'
import { formatVnd } from '../../utils/display'

export default function ServiceQuoteDecision({ plan, busy, submit }) {
  const [note, setNote] = useState('')
  function decide(event) {
    event.preventDefault()
    const action = event.nativeEvent.submitter?.value
    if (busy || !note.trim() || !['approve', 'reject'].includes(action)) return
    submit({ approve: action === 'approve', note: note.trim() })
  }
  return <form aria-label="Chủ nông trại duyệt chi phí" onSubmit={decide}><fieldset disabled={busy}>
    <legend>Duyệt chi phí cho phiên bản phương án {plan.version}</legend>
    <p>Số tiền phải trả: {formatVnd(plan.totalVnd)}. Vui lòng xem từng khoản báo giá và bằng chứng bảo hành phía trên.</p>
    <p>Đây là bước duyệt chi phí, chưa phải nghiệm thu. Không thanh toán trực tuyến tại đây. Báo giá thay đổi cần được duyệt lại.</p>
    <label>Ghi chú duyệt chi phí<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
    <button type="submit" value="approve" disabled={!note.trim()}>Đồng ý chi phí dịch vụ</button>
    <button type="submit" value="reject" disabled={!note.trim()}>Từ chối báo giá</button>
  </fieldset></form>
}
