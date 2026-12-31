import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api } from '../../../shared/api'
import Icon from '../../../shared/components/Icon'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { SectionCard, StatusBadge } from '../../../shared/ui'
import { unknownName } from '../constants/consultationStatus.js'
import { historyTime } from './ConsultationHistory.jsx'
import { ConsultationFacts } from './ConsultationOverview.jsx'

export function AssignmentResponse({ id, assignment, onAccepted, onExpired }) {
  const navigate = useNavigate()
  const [now, setNow] = useState(Date.now)
  const deadline = Date.parse(assignment.responseDeadline)
  const overdue = deadline <= now
  useEffect(() => {
    if (!Number.isFinite(deadline)) return
    const timer = setTimeout(() => {
      setNow(Date.now())
      onExpired()
    }, Math.max(0, deadline - Date.now()))
    return () => clearTimeout(timer)
  }, [deadline, onExpired])
  const [rejecting, setRejecting] = useState(false)
  const [reason, setReason] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')

  async function respond(accept) {
    if (pending || overdue || deadline <= Date.now()) return
    setPending(true)
    setError('')
    try {
      await api.request(`/api/consultations/${id}/assignment-response`, {
        method: 'POST', body: { assignmentId: assignment.id, accept, reason: accept ? null : reason.trim() }, retry: false,
      })
      if (accept) onAccepted()
      else navigate('/app/consultations')
    } catch (err) {
      setError(err.message)
    } finally { setPending(false) }
  }

  return <SectionCard className="consultation-response-card" title={<><Icon name="userCheck" size={16} /> Phản hồi công việc</>}>
    <div className="consultation-response-card__row">
      <AssignmentTiming assignment={{ ...assignment, status: 'PENDING_ACCEPTANCE' }} compact />
      <div className="app-ui-actions consultation-response-card__actions">
        <button type="button" className="app-ui-button" disabled={pending || overdue} onClick={() => { setError(''); setRejecting(true) }}>Từ chối</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending || overdue} onClick={() => respond(true)}>Chấp nhận</button>
      </div>
    </div>
    {overdue && <p role="status">Đã hết thời hạn tiếp nhận.</p>}
    {!rejecting && error && <p role="alert">{error}</p>}
    {rejecting && !overdue && <ManagementDialog title="Từ chối phân công" onClose={() => { if (!pending) { setRejecting(false); setError('') } }}>
      <form className="management-form" onSubmit={event => { event.preventDefault(); respond(false) }}>
        <label>Lý do từ chối<textarea required maxLength={1000} value={reason} disabled={pending}
          onChange={event => setReason(event.target.value)} /></label>
        {error && <p role="alert">{error}</p>}
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || !reason.trim()}>Xác nhận từ chối</button>
      </form>
    </ManagementDialog>}
  </SectionCard>
}

export function AssignmentTiming({ assignment, compact = false, showAssignedAt = !compact }) {
  const pending = assignment.status === 'PENDING_ACCEPTANCE'
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!pending) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [pending])
  const seconds = Math.max(0, Math.ceil((Date.parse(assignment.responseDeadline) - now) / 1000))
  const remaining = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60]
    .map(value => String(value).padStart(2, '0')).join(':')
  if (compact) return <dl className="consultation-response-card__timing">
    <div><dt>Hạn tiếp nhận</dt><dd><time dateTime={assignment.responseDeadline}>{historyTime(assignment.responseDeadline)}</time></dd></div>
    {pending && <div><dt>Thời gian còn lại</dt><dd className="consultation-response-card__countdown">{remaining}</dd></div>}
  </dl>
  return <div className="consultation-history__timing">
    <p>Kỹ sư được phân công: <strong>{assignment.engineerName || unknownName}</strong></p>
    <p>{showAssignedAt && <>Phân công lúc <time dateTime={assignment.assignedAt}>{historyTime(assignment.assignedAt)}</time> · </>}
      Hạn tiếp nhận <time dateTime={assignment.responseDeadline}>{historyTime(assignment.responseDeadline)}</time></p>
    {pending && <p>Thời gian còn lại: <strong>{remaining}</strong></p>}
    {assignment.status === 'EXPIRED' && <p className="management-error">Kỹ sư chưa tiếp nhận công việc trong 5 giờ. Lượt phân công đã tự động hết hạn.</p>}
  </div>
}

export function AssignmentSummary({ row, canAssign, onOpen }) {
  const assignment = row.assignment
  const status = {
    PENDING_ACCEPTANCE: 'Chờ tiếp nhận', ACCEPTED: 'Đã tiếp nhận',
    REJECTED: 'Đã từ chối', EXPIRED: 'Đã hết hạn',
  }[assignment?.status]
  const assignmentLabel = status ?? (row.status === 'NEEDS_REASSIGNMENT' ? 'Chờ phân công lại' : 'Đang chờ phân công')
  return <SectionCard title={<span className="consultation-visit__title"><Icon name="userCog" size={17} />Kỹ sư phụ trách</span>} className="consultation-assignment-summary"
    actions={canAssign && <button type="button" className="app-ui-button app-ui-button--primary" onClick={onOpen}>
      {row.rentalAdjustment ? 'Phân công kỹ sư' : row.engineerId || row.status === 'NEEDS_REASSIGNMENT' ? 'Phân công lại' : 'Phân công'}
    </button>}>
    <div className="consultation-assignment-summary__person">
      <strong>{row.engineerId ? row.engineerName || assignment?.engineerName || unknownName : 'Chưa phân công'}</strong>
      <StatusBadge status={assignment?.status ?? row.status} label={assignmentLabel} />
      {row.engineerId && row.status === 'PENDING_ACCEPTANCE' && assignment?.responseDeadline && <span className="consultation-assignment-summary__deadline">Hạn tiếp nhận <time dateTime={assignment.responseDeadline}>
        {historyTime(assignment.responseDeadline)}</time></span>}
    </div>
  </SectionCard>
}

export function AssignmentRequestDialog({ id, end, requestId, onSaved, onClose, fallbackFocusRef }) {
  const [reason, setReason] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const busy = useRef(false)
  const reasonField = useRef(null)
  const review = requestId != null
  const title = review ? 'Xác nhận kết thúc tư vấn' : end ? 'Yêu cầu kết thúc tư vấn' : 'Yêu cầu trả hồ sơ'

  async function save(event) {
    event.preventDefault()
    if (busy.current || (!review && !reason.trim())) return
    busy.current = true
    setPending(true)
    setError('')
    try {
      const path = review ? 'return-requests/review' : 'return-requests'
      const body = review ? { requestId, approve: true } : { reason: reason.trim(), cancelConsultation: end }
      const fresh = await api.request(`/api/consultations/${id}/${path}`, { method: 'POST', body, retry: false })
      onSaved(fresh)
    } catch (err) {
      setError(err.message)
    } finally {
      busy.current = false
      setPending(false)
    }
  }

  const description = review ? 'Xác nhận kết thúc hồ sơ tư vấn vì khách hàng không còn nhu cầu thuê thiết bị.'
    : end ? 'Gửi quản trị viên xem xét kết thúc tư vấn khi khách hàng không còn nhu cầu.'
      : 'Khi quản trị viên duyệt, hồ sơ sẽ chuyển về danh sách chờ phân công cho kỹ sư khác.'
  return <ManagementDialog title={title} className="consultation-request-dialog"
    description={'Hồ sơ tư vấn #' + id} closeLabel="Đóng hộp thoại" closeDisabled={pending}
    onClose={() => { if (!busy.current) onClose() }} initialFocusRef={reasonField} fallbackFocusRef={fallbackFocusRef}>
    <form className="management-form" onSubmit={save}>
      <p className="consultation-request-note">{description}</p>
      {!review && <div className="consultation-request-reason">
        <label htmlFor="consultation-request-reason">{end ? 'Lý do kết thúc tư vấn' : 'Lý do xin trả hồ sơ'} <span aria-hidden="true">*</span></label>
        <textarea id="consultation-request-reason" rows={5} required maxLength={1000} value={reason} ref={reasonField} disabled={pending}
          placeholder={end ? 'Nhập lý do khách hàng không tiếp tục tư vấn…' : 'Nhập lý do bạn không thể tiếp tục phụ trách hồ sơ…'}
          onChange={event => setReason(event.target.value)} />
        <small>{reason.length}/1000 ký tự</small>
      </div>}
      {error && <p role="alert">{error}</p>}
      <footer className="management-row-actions">
        <button type="button" className="app-ui-button" disabled={pending} onClick={onClose}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || (!review && !reason.trim())}>
          {review ? 'Xác nhận kết thúc tư vấn' : 'Gửi yêu cầu'}
        </button>
      </footer>
    </form>
  </ManagementDialog>
}

export function PendingAssignmentRequest({ id, request, admin, canApprove, onConfirmEnd, onSaved }) {
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const end = request.action === 'CANCEL_REQUESTED'
  const status = end ? (admin ? 'Chờ xác nhận kết thúc' : 'Chờ quản trị viên xác nhận kết thúc') : 'Chờ quản trị viên duyệt trả hồ sơ'

  async function review(approve) {
    setPending(true)
    setError('')
    try {
      const fresh = await api.request(`/api/consultations/${id}/return-requests/review`, {
        method: 'POST', body: { requestId: request.id, approve }, retry: false,
      })
      onSaved(fresh)
    } catch (err) {
      setError(err.message)
    } finally {
      setPending(false)
    }
  }

  return <ConsultationFacts title={status} fields={[
    ...(admin ? [['Kỹ sư nông nghiệp gửi yêu cầu', request.actorName || unknownName]] : []),
    ['Thời điểm gửi', <time dateTime={request.createdAt}>{historyTime(request.createdAt)}</time>],
    [end ? 'Lý do kết thúc tư vấn' : 'Lý do xin trả hồ sơ', request.notes],
  ]} actions={admin && <>
    {canApprove && <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending}
      onClick={end ? onConfirmEnd : () => review(true)}>{end ? 'Xác nhận kết thúc tư vấn' : 'Duyệt trả hồ sơ'}</button>}
    <button type="button" className="app-ui-button" disabled={pending}
      onClick={() => review(false)}>{end ? 'Từ chối kết thúc tư vấn' : 'Từ chối trả hồ sơ'}</button>
    {error && <p role="alert">{error}</p>}
  </>} />
}
