import { useId, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'

export default function ConsultationAssignmentDialog({ id, schedule, engineerId, pendingAssignmentId, canAssign, onClose, onSaved, refreshDetail, fallbackFocusRef,
  preferredEngineerLabel = 'Kỹ sư khảo sát ban đầu' }) {
  const searchRef = useRef(null)
  const radioName = useId()
  const inFlight = useRef(false)
  const handoff = schedule?.scheduleWarnings?.includes('REASSIGN_TO_RESCHEDULE')
  const [minutes, setMinutes] = useState('')
  const [reason, setReason] = useState('')
  const [search, setSearch] = useState('')
  const [selection, setSelection] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [detailStale, setDetailStale] = useState(false)
  const base = `/api/consultations/${id}`
  const candidates = useApiQuery(`consultation-candidates:${id}`, signal =>
    api.request(base + '/assignment-candidates', { signal }))
  const visible = (candidates.data ?? []).filter(candidate =>
    candidate.fullName.toLocaleLowerCase('vi').includes(search.trim().toLocaleLowerCase('vi')))
  const expectedEngineerId = engineerId ?? null
  const eligible = candidate => candidate.canAssign ?? !candidate.blockedReason
  const selected = visible.find(candidate => candidate.id === selection?.id && eligible(candidate) &&
    selection.expectedEngineerId === expectedEngineerId)
  const canSubmit = Boolean(selected && (!(pendingAssignmentId || schedule) || reason.trim()) && canAssign && !pending && !candidates.error && !detailStale)

  async function reloadDetail() {
    setDetailStale(true)
    try {
      await refreshDetail()
      setDetailStale(false)
    } catch {
      // Keep submission disabled until a current snapshot is available.
    }
  }

  async function assign(event) {
    event.preventDefault()
    if (!canSubmit || inFlight.current) return
    inFlight.current = true
    setPending(true)
    setError('')
    try {
      await api.request(base + '/assign', {
        method: 'POST', retry: false, body: {
          engineerId: selected.id,
          expectedEngineerId,
          ...(schedule && { expectedScheduleRevision: schedule.scheduleRevision, expectedEventId: schedule.eventId,
            replacementReason: reason.trim(), ...(!handoff && minutes && { replacementPreparationMinutes: Number(minutes) }) }),
          ...(pendingAssignmentId ? { expectedAssignmentId: pendingAssignmentId, replacementReason: reason.trim() } : {}),
        },
      })
      onSaved()
    } catch (err) {
      setError(schedule && err.status === 409 ? 'Lịch hoặc phân công đã thay đổi. ' + err.message : err.message)
      setSelection(null)
      setReason('')
      candidates.reload()
      if (err.status === 409) await reloadDetail()
    } finally {
      inFlight.current = false
      setPending(false)
    }
  }

  function dismiss() {
    if (!inFlight.current) onClose()
  }

  return <ManagementDialog title={pendingAssignmentId ? "Phân công lại kỹ sư" : "Phân công kỹ sư nông nghiệp"} description={`Yêu cầu #${id}`}
    className="consultation-assignment-dialog" onClose={dismiss} closeDisabled={pending}
    closeLabel="Đóng hộp thoại" initialFocusRef={searchRef} fallbackFocusRef={fallbackFocusRef}>
    <form onSubmit={assign}>
      <div className="consultation-assignment-dialog__controls">
        <label>Tìm kỹ sư theo tên<input type="search" ref={searchRef} value={search}
          onChange={event => { setSearch(event.target.value); setSelection(null) }} disabled={pending} /></label>
        {handoff && <p>Giờ xuất phát đã qua. Kỹ sư mới sẽ liên hệ khách để hẹn lại sau khi tiếp nhận hồ sơ.</p>}
        {!handoff && schedule?.scheduleCondition === 'AFFECTED' && <label>Chuẩn bị của người mới (phút)
          <input type="number" min="0" value={minutes} required={schedule.requiresReplacementPlan}
            placeholder="Theo định mức gốc" disabled={pending} onChange={event => setMinutes(event.target.value)} /></label>}
        {(pendingAssignmentId || schedule) && <label>Lý do phân công lại<textarea value={reason} onChange={event => setReason(event.target.value)}
          maxLength={1000} required disabled={pending} /></label>}
        {error && <p role="alert" className="management-error">{error}</p>}
        {detailStale && !pending && <button type="button" className="app-ui-button" onClick={reloadDetail}>Tải lại hồ sơ</button>}
        {!canAssign && <p role="status">Hồ sơ hiện không thể phân công. Hãy đóng hộp thoại để xem trạng thái mới.</p>}
        {error && canAssign && !detailStale && <p>Chọn lại kỹ sư sau khi danh sách được cập nhật.</p>}
      </div>
      <div className="consultation-assignment-dialog__list" role="group" aria-label="Danh sách kỹ sư">
        <ApiState vietnamese {...candidates} />
        {schedule && candidates.data?.length > 0 && !candidates.data.some(eligible) &&
          <p role="status">Chưa có kỹ sư khác đủ điều kiện nhận hồ sơ.
            {schedule.allowedActions?.includes('REQUEST_RESCHEDULE') && ' Bạn có thể yêu cầu kỹ sư hiện tại liên hệ khách để hẹn lại.'}</p>}
        {candidates.data && !visible.length && <p>{search.trim() ? 'Không tìm thấy kỹ sư phù hợp với tên đã nhập.' : 'Chưa có kỹ sư trong danh sách.'}</p>}
        {visible.map(candidate => <label key={candidate.id} className="consultation-assignment-dialog__candidate">
          <input type="radio" name={radioName} checked={selected?.id === candidate.id}
            disabled={!eligible(candidate) || pending || !canAssign || detailStale || Boolean(candidates.error)}
            onChange={() => setSelection({ id: candidate.id, expectedEngineerId })} />
          <span><strong>{candidate.fullName}</strong>
            {candidate.originalSurveyEngineer && <small>{preferredEngineerLabel}</small>}
            <small className={!eligible(candidate) ? 'consultation-assignment-dialog__blocked' : 'consultation-assignment-dialog__available'}>
              {{ REJECTED: 'Đã từ chối', AT_CAPACITY: 'Đã đủ tải', BLOCKED: 'Không thể phân công',
                AVAILABLE: 'Có thể phân công' }[candidate.availability] ??
                (candidate.blockedReason ? `Không thể phân công · ${candidate.blockedReason}` : 'Có thể phân công')}
            </small>
            {candidate.rejectionReason && <small>Lý do từ chối: {candidate.rejectionReason}</small>}
            {candidate.blockedReasons?.map(reason => <small key={reason}>{reason}</small>)}
          </span>
          <span className="consultation-assignment-dialog__capacity">{candidate.openCount}/{candidate.capacity} hồ sơ</span>
        </label>)}
      </div>
      <footer>
        <button type="button" className="app-ui-button" onClick={dismiss} disabled={pending}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!canSubmit}>
          {pending ? 'Đang phân công…' : 'Phân công'}
        </button>
      </footer>
    </form>
  </ManagementDialog>
}
