import { useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { displayVietnameseTime } from '../../../shared/utils/display'
import { actualDuration, appointmentCountdown, arrivalTiming, departureTone, formatElapsed, formatEstimatedDuration } from '../utils/siteVisitTime'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { SectionCard, StatusBadge } from '../../../shared/ui'
import Icon from '../../../shared/components/Icon'

const labels = {
  WAITING_DEPARTURE: 'Chờ xuất phát',
  ARRIVED: 'Đã đến, chờ khảo sát',
  UNINITIALIZED: 'Chưa sẵn sàng',
  TRAVELING: 'Đang di chuyển',
  SURVEYING: 'Đang khảo sát',
  WAITING_RETURN: 'Chờ quay về công ty',
  RETURNING: 'Đang quay về công ty',
  COMPLETED: 'Đã hoàn thành công tác',
}
const monotonicNow = () => globalThis.performance?.now?.() ?? Date.now()

const journeyActions = {
  'start-return': 'Bắt đầu quay về',
  'finish-return': 'Xác nhận đã về trụ sở',
  interrupt: 'Báo gián đoạn khảo sát',
  late: 'Báo đến muộn',
  declined: 'Báo khách không đồng ý hẹn lại',
}

export default function SiteVisitWorkProgressPanel({ consultationId, visit, editable = false, admin = false, onSaved, editorHandle, engineerTaskCompleted = false }) {
  const current = visit?.current
  const status = current?.workStatus ?? 'UNINITIALIZED'
  const clockRuns = status === 'RETURNING' ||
    ['WAITING_DEPARTURE', 'TRAVELING', 'ARRIVED', 'SURVEYING'].includes(status) && !current?.surveyCompletedAt
  const inFlight = useRef(false)
  const clockRef = useRef(null)
  const [now, setNow] = useState(() => Date.now())
  const [images, setImages] = useState([])
  const [readingImages, setReadingImages] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [confirm, setConfirm] = useState('')
  const [arrivalDraft, setArrivalDraft] = useState(null)
  const [note, setNote] = useState('')
  useEffect(() => {
    const serverMilliseconds = Date.parse(visit?.serverNow ?? '')
    if (!Number.isFinite(serverMilliseconds)) return
    clockRef.current = { serverMilliseconds, monotonicMilliseconds: monotonicNow() }
    setNow(serverMilliseconds)
  }, [visit?.serverNow])
  useEffect(() => {
    if (!clockRuns) return undefined
    const tick = () => {
      const synced = clockRef.current
      setNow(synced
        ? synced.serverMilliseconds + (monotonicNow() - synced.monotonicMilliseconds)
        : Date.now())
    }
    const timer = window.setInterval(tick, 1000)
    document.addEventListener('visibilitychange', tick)
    window.addEventListener('focus', tick)
    return () => {
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', tick)
      window.removeEventListener('focus', tick)
    }
  }, [clockRuns])
  if (!current || current.reviewStatus === 'WITHDRAWN' || current.channel !== 'ON_SITE' || !current.scheduledAt || !current.proposedAt ||
      !Number.isFinite(Date.parse(current.scheduledAt)) || !Number.isFinite(Date.parse(current.proposedAt))) return null

  const departed = current.departedAt ? Date.parse(current.departedAt) : null
  const arrived = current.arrivedAt ? Date.parse(current.arrivedAt) : null
  const surveyStarted = current.surveyStartedAt ? Date.parse(current.surveyStartedAt) : null
  const completed = current.surveyCompletedAt ? Date.parse(current.surveyCompletedAt) : null
  const appointment = Date.parse(current.proposedAt)
  const waitingForSurvey = status === 'ARRIVED'
  const compactArrival = !admin && (waitingForSurvey || status === 'SURVEYING')
  const editingArrival = !admin && waitingForSurvey && editable
  const arrivalResult = arrivalTiming(arrived, appointment)
  const arrivalLabel = arrivalResult.match(/^Đến (sớm|muộn|đúng giờ)/)?.[0] ?? arrivalResult
  const canReportLate = Number.isFinite(arrived) && arrived > appointment
  const workStart = current.workStartAt ? Date.parse(current.workStartAt) : NaN
  const beforeWorkStart = status === 'WAITING_DEPARTURE' && Number.isFinite(workStart) && now < workStart
  const distance = current.route?.appliedDistanceMeters ?? current.routeDistanceMeters
  const driveSeconds = current.drivingDurationSeconds ?? current.route?.appliedDurationSeconds
  const waitingOrTraveling = status === 'WAITING_DEPARTURE' || status === 'TRAVELING'
  const isCompleted = status === 'COMPLETED' || completed != null
  const returnStarted = Date.parse(current.returnStartedAt ?? '')
  const returned = Date.parse(current.returnedAt ?? '')
  const expectedReturn = Date.parse(current.expectedReturnAt ?? '')
  const returnDate = timestamp => Number.isFinite(timestamp) ? displayVietnameseTime(new Date(timestamp).toISOString()) : 'Chưa ghi nhận'
  const returnEstimate = current.returnDurationSeconds > 0 ? formatEstimatedDuration(current.returnDurationSeconds) : 'Chưa ghi nhận'
  const legacyReturnMissing = status === 'COMPLETED' && engineerTaskCompleted &&
    !current.surveyDurationMinutes && !current.returnDurationSeconds &&
    !current.expectedReturnAt && !current.returnStartedAt && !current.returnedAt
  const returnAction = status === 'WAITING_RETURN' ? 'start-return' : status === 'RETURNING' ? 'finish-return' : null
  const needsNote = ['interrupt', 'late', 'declined'].includes(confirm)
  const showConfirmation = ['depart', 'arrive', 'start-survey'].includes(confirm)
  const closeConfirmation = () => {
    if (busy) return
    setConfirm('')
    setError('')
  }
  const countdown = status === 'WAITING_DEPARTURE'
    ? appointmentCountdown(beforeWorkStart ? workStart : appointment, now)
    : status === 'TRAVELING' ? appointmentCountdown(appointment, now) : null
  const tone = waitingOrTraveling && !beforeWorkStart ? departureTone(appointment, now, driveSeconds, status) : 'normal'
  const expectedDeparture = current.expectedDepartureAt ? Date.parse(current.expectedDepartureAt)
    : Number.isFinite(appointment) && Number.isFinite(Number(driveSeconds)) ? appointment - Number(driveSeconds) * 1000 : NaN
  const canDepart = current.canDepart === true && (!visit.schedule ||
    (visit.schedule.canDepart && visit.schedule.allowedActions.includes('DEPART')))
  const shouldLeave = canDepart && status === 'WAITING_DEPARTURE' && !beforeWorkStart && Number.isFinite(expectedDeparture) && now >= expectedDeparture
  const actualTrip = actualDuration(departed, arrived ?? (status === 'TRAVELING' ? now : NaN))
  const actualSurvey = actualDuration(surveyStarted, completed ?? (status === 'SURVEYING' ? now : NaN))

  async function transition(action) {
    if (inFlight.current || busy || readingImages) return
    const updateEvidence = action === 'update-arrival-evidence'
    const arrivalImages = updateEvidence ? arrivalDraft : images
    if ((action === 'arrive' || updateEvidence) && !arrivalImages?.length) {
      setError('Đính kèm ít nhất một ảnh tổng quan trang trại.')
      return
    }
    inFlight.current = true
    setBusy(true)
    setError('')
    try {
      if (action === 'interrupt' && editorHandle?.current?.dirty && !(await editorHandle.current.saveDraft())) {
        setError('Chưa lưu được bản nháp. Hãy lưu dữ liệu khảo sát rồi thử lại.')
        return
      }
      const base = `/api/consultations/${consultationId}`
      if (action === 'late' || action === 'declined') {
        await api.request(base + '/follow-ups', {
          method: 'POST', retry: false, toast: true,
          body: { notes: note.trim(), contactResult: action === 'late' ? 'SITE_VISIT_LATE' : 'AFFECTED_RESCHEDULE_DECLINED',
            nextAction: action === 'late' ? 'Tiếp tục công tác' : 'Đề nghị quản trị viên phân công kỹ sư khác' },
        })
        setConfirm('')
        setNote('')
        onSaved?.(visit)
        return
      }
      const endpoint = updateEvidence ? 'arrive' : action === 'interrupt' ? 'complete' : action
      const fresh = await api.request(base + '/site-visit/' + endpoint, {
        method: 'POST',
        retry: false,
        toast: false,
        body: { expectedRevision: visit.revision,
          ...(action === 'arrive' || updateEvidence
            ? { images: arrivalImages.map(({ contentType, dataBase64 }) => ({ contentType, dataBase64 })), updateEvidence }
            : {}),
          ...(action === 'interrupt' ? { issue: note.trim() } : {}),
        },
      })
      if (updateEvidence && (fresh.current?.arrivalImages?.length !== arrivalImages.length ||
        !arrivalImages.every((image, index) => image.dataBase64 === fresh.current.arrivalImages[index].dataBase64 &&
          image.contentType === fresh.current.arrivalImages[index].contentType))) {
        throw new Error('Máy chủ chưa xác nhận bộ ảnh đã lưu. Vui lòng thử lại.')
      }
      setImages([])
      setArrivalDraft(null)
      setConfirm('')
      setNote('')
      onSaved?.(fresh)
    } catch (err) {
      setError(err.message || 'Không thể cập nhật tiến độ công tác.')
      if (err.status === 409) {
        try { onSaved?.(await api.request(`/api/consultations/${consultationId}/site-visit`)) } catch { /* preserve the action error for retry */ }
      }
    } finally {
      inFlight.current = false
      setBusy(false)
    }
  }
  const facts = [
    ['Lịch hẹn', displayVietnameseTime(current.proposedAt)],
    ['Thời điểm được phép xuất phát', current.workStartAt ? displayVietnameseTime(current.workStartAt) : '—'],
    ['Thời điểm xuất phát dự kiến theo OSRM', current.expectedDepartureAt ? displayVietnameseTime(current.expectedDepartureAt) : '—'],
    ['Thời gian chuẩn bị và dự phòng', current.preparationDurationSeconds == null ? '—' : formatEstimatedDuration(current.preparationDurationSeconds)],
    ['Quãng đường một chiều', distance == null ? '—' : `${(distance / 1000).toLocaleString('vi-VN')} km`],
    ['Thời gian di chuyển dự kiến', formatEstimatedDuration(driveSeconds)],
    ['Thời gian xuất phát thực tế', current.departedAt ? displayVietnameseTime(current.departedAt) + (current.departedLate ? ' · Xuất phát muộn' : '') : '—'],
    ['Thời gian đến trang trại', current.arrivedAt ? displayVietnameseTime(current.arrivedAt) : '—'],
    ['Bắt đầu khảo sát', current.surveyStartedAt ? displayVietnameseTime(current.surveyStartedAt) : '—'],
    ['Kết thúc khảo sát', current.surveyCompletedAt ? displayVietnameseTime(current.surveyCompletedAt) : '—'],
    ...(status === 'COMPLETED' || returnAction ? [
      ['Bắt đầu quay về', returnDate(returnStarted)],
      ['Về trụ sở dự kiến', returnDate(expectedReturn)],
      ['Về trụ sở thực tế', returnDate(returned)],
      ['Tổng thời gian công tác', actualDuration(departed, returned)],
    ] : []),
  ]
  const timers = []
  if (waitingOrTraveling) {
    timers.push({
      key: status === 'WAITING_DEPARTURE' && beforeWorkStart ? 'work-start' : 'appointment',
      label: status === 'WAITING_DEPARTURE' && beforeWorkStart ? 'Thời gian còn lại đến giờ được phép xuất phát' : countdown?.state === 'overdue' ? 'Thời gian đã quá hẹn' : 'Thời gian còn lại đến lịch hẹn',
      value: countdown?.text ?? '—',
      detail: status === 'WAITING_DEPARTURE' && beforeWorkStart ? '' : countdown?.state === 'overdue' ? 'Đã quá giờ hẹn' : '',
      primary: true, tone,
    })
    if (status === 'TRAVELING' && departed != null)
      timers.push({ key: 'travel', label: 'Thời gian đã di chuyển', value: formatElapsed(now - departed) })
  } else if (waitingForSurvey || (status === 'SURVEYING' && !isCompleted)) {
    timers.push({ key: 'arrival-result', label: 'Kết quả đến trang trại', value: compactArrival ? arrivalLabel : arrivalResult,
      detail: compactArrival ? arrivalResult.slice(arrivalLabel.length).trim() : '', primary: true })
    timers.push({ key: 'travel-total', label: compactArrival ? 'Thời gian di chuyển thực tế' : 'Tổng thời gian di chuyển thực tế',
      value: actualTrip, detail: compactArrival && actualTrip !== '—' ? 'Đã hoàn thành' : '' })
    timers.push({ key: waitingForSurvey ? 'waiting' : 'waiting-total',
      label: compactArrival ? 'Thời gian chờ khảo sát' : 'Thời gian chờ bắt đầu khảo sát',
      value: actualDuration(arrived, waitingForSurvey ? now : surveyStarted),
      detail: compactArrival && waitingForSurvey ? 'Đang chờ khách hàng' : '' })
    if (!waitingForSurvey) {
      timers.push({ key: 'survey', label: 'Thời gian đang khảo sát', value: formatElapsed(now - surveyStarted) })
    }
  } else if (isCompleted) {
    timers.push({ key: 'arrival-result', label: 'Kết quả đến trang trại', value: arrivalTiming(arrived, appointment), primary: true })
    timers.push({ key: 'travel-total', label: 'Tổng thời gian di chuyển thực tế', value: actualTrip })
    timers.push({ key: 'waiting-total', label: 'Thời gian chờ bắt đầu khảo sát', value: actualDuration(arrived, surveyStarted) })
    timers.push({ key: 'survey-total', label: 'Tổng thời gian khảo sát thực tế', value: actualSurvey })
  }

  return <SectionCard className={`site-work-progress${compactArrival ? ' site-work-progress--arrived' : ''}`} title={<>
    <span className="site-work-progress__title">{!compactArrival && <Icon name="route" size={17} />}Tiến độ công tác tại vườn</span>
    <StatusBadge status={status} label={status === 'WAITING_DEPARTURE' && beforeWorkStart ? 'Chờ đến giờ công tác' : labels[status] || 'Chưa ghi nhận'} />
  </>}>
    {timers.length > 0 && <div className="site-work-progress__timers" aria-live="off">
      {timers.map(timer => <div key={timer.key} className={`site-work-progress__timer${timer.primary ? ' site-work-progress__timer--primary' : ''}${timer.tone && timer.tone !== 'normal' ? ` is-${timer.tone}` : ''}`}>
        <span>{timer.label}</span>
        <strong>{timer.value}</strong>
        {timer.detail && <small>{timer.detail}</small>}
      </div>)}
      {shouldLeave && <p className={`site-work-progress__warning${tone === 'late' ? ' is-late' : ''}`} role="status">
        Bạn nên xuất phát ngay để đảm bảo lịch hẹn.
      </p>}
    </div>}
    {!visit.schedule && current.affectedAt && <p role="status">Lịch công tác bị ảnh hưởng.</p>}
    {current.workIssue && <p>Lý do gián đoạn: {current.workIssue}</p>}
    {(returnAction || status === 'COMPLETED') && <>
      {status === 'WAITING_RETURN' && current.surveyCompletedAt && <p>Đã hoàn thành khảo sát.</p>}
      <dl className="site-work-progress__facts">
        <div><dt>Thời gian di chuyển về dự kiến</dt><dd>{returnEstimate}</dd></div>
        <div><dt>Về trụ sở dự kiến</dt><dd>{returnDate(expectedReturn)}</dd></div>
        {status !== 'WAITING_RETURN' && <div><dt>Bắt đầu quay về</dt><dd>{returnDate(returnStarted)}</dd></div>}
        {status === 'RETURNING' && <div><dt>Thời gian đã di chuyển về</dt><dd>{actualDuration(returnStarted, now)}</dd></div>}
        {status === 'COMPLETED' && <>
          <div><dt>Về trụ sở thực tế</dt><dd>{returnDate(returned)}</dd></div>
          <div><dt>Tổng thời gian di chuyển về thực tế</dt><dd>{actualDuration(returnStarted, returned) === '—' ? 'Chưa ghi nhận' : actualDuration(returnStarted, returned)}</dd></div>
          {Number.isFinite(returned) && Number.isFinite(expectedReturn) &&
            <div><dt>Kết quả về trụ sở</dt><dd>{arrivalTiming(returned, expectedReturn).replace(/^Đến/, 'Về')}</dd></div>}
        </>}
      </dl>
      {status === 'RETURNING' && now > expectedReturn && <p className="site-work-progress__warning is-late" role="status">Đã quá thời điểm về trụ sở dự kiến.</p>}
      {legacyReturnMissing && <p>Chuyến công tác lịch sử chưa có dữ liệu theo dõi chiều về.</p>}
    </>}
    <details className="site-work-progress__milestones"><summary>{compactArrival ? <>
      <span><Icon name="clock3" size={17} /> Mốc thời gian công tác</span>
      <span className="site-work-progress__milestone-toggle">Xem chi tiết</span>
    </> : 'Mốc thời gian công tác'}</summary>
      <dl className="site-work-progress__facts">{facts.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
    </details>
    {editingArrival ? <fieldset className="site-work-progress__arrival-proof" disabled={busy}>
      <EvidenceImages vietnamese surveyUpload arrivalUpload images={arrivalDraft ?? current.arrivalImages ?? []}
        onChange={setArrivalDraft} onBusyChange={setReadingImages} />
      {arrivalDraft && <div className="site-work-progress__proof-actions">
        <button type="button" className="app-ui-button" disabled={readingImages}
          onClick={() => { setArrivalDraft(null); setError('') }}>Hủy thay đổi ảnh</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={readingImages || !arrivalDraft.length}
          onClick={() => transition('update-arrival-evidence')}>Lưu ảnh</button>
      </div>}
    </fieldset> : current.arrivalImages?.length > 0 && <div className={compactArrival ? 'site-work-progress__arrival-proof' : 'site-work-progress__evidence'}>
      {!compactArrival && <h3>Ảnh xác nhận đến trang trại</h3>}
      <EvidenceImages vietnamese arrivalUpload={compactArrival} images={current.arrivalImages} />
    </div>}
    {editable && !admin && status === 'WAITING_DEPARTURE' && <>
      {current.canDepart !== true && current.canDepartReason && <p className="site-work-progress__departure-reason" role="status">{current.canDepartReason}</p>}
      <div className="site-work-progress__actions">
        <button type="button" className="app-ui-button app-ui-button--primary"
          disabled={busy || !canDepart} onClick={() => setConfirm('depart')}>{busy ? 'Đang cập nhật…' : 'Bắt đầu di chuyển'}</button>
      </div>
    </>}
    {editable && !admin && status === 'TRAVELING' && <div className="site-work-progress__arrival">
      <h3>Xác nhận đã đến trang trại</h3>
      <p>Tải ảnh để xác nhận kỹ sư đã đến trang trại. Ảnh được lưu trong thông tin quá trình công tác.</p>
      <EvidenceImages vietnamese images={images} onChange={setImages} onBusyChange={setReadingImages} dropzone />
      <div className="site-work-progress__actions"><button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || readingImages || images.length === 0}
        onClick={() => setConfirm('arrive')}>{busy ? 'Đang lưu…' : 'Xác nhận đến trang trại'}</button></div>
    </div>}
    {status === 'ARRIVED' && editable && !admin && <div className="site-work-progress__arrival">
      <h3>Khách hàng đã sẵn sàng?</h3>
      <p>Bạn có thể bắt đầu khảo sát trước giờ hẹn nếu khách hàng đồng ý.</p>
      <div className="site-work-progress__actions site-work-progress__arrived-actions">
        {current.surveyDurationMinutes > 0 && <button type="button" className="app-ui-button" disabled={busy}
          onClick={() => setConfirm('interrupt')}>ⓘ {journeyActions.interrupt}</button>}
        {canReportLate && <button type="button" className="app-ui-button" disabled={busy}
          onClick={() => setConfirm('late')}>{journeyActions.late}</button>}
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || readingImages || arrivalDraft !== null}
          onClick={() => setConfirm('start-survey')}>{busy ? 'Đang cập nhật…' : 'Bắt đầu khảo sát →'}</button>
      </div>
    </div>}
    {status === 'SURVEYING' && <p role="status">Mở biểu mẫu từ thẻ Khảo sát và đề xuất thiết bị.</p>}
    {editable && !admin && <div className="site-work-progress__actions">
      {returnAction && <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy}
        onClick={() => setConfirm(returnAction)}>{journeyActions[returnAction]}</button>}
      {current.surveyDurationMinutes > 0 && ['TRAVELING', 'SURVEYING'].includes(status) &&
        <button type="button" className="app-ui-button" onClick={() => setConfirm('interrupt')}>{journeyActions.interrupt}</button>}
      {!visit.schedule?.canReschedule && current.affectedAt && !current.departedAt && current.reviewStatus === 'RESCHEDULE_REQUESTED' &&
        <button type="button" className="app-ui-button" onClick={() => setConfirm('declined')}>{journeyActions.declined}</button>}
    </div>}
    {error && !showConfirmation && <p role="alert">{error}</p>}
    {journeyActions[confirm] && <ManagementDialog title={journeyActions[confirm]} closeDisabled={busy}
      onClose={() => { if (!busy) { setConfirm(''); setNote('') } }}>
      {needsNote && <div className="management-form"><label>{confirm === 'declined' ? 'Kết quả liên hệ' : 'Lý do'}
        <textarea value={note} maxLength={1000} onChange={event => setNote(event.target.value)} />
      </label></div>}
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => { setConfirm(''); setNote('') }}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || needsNote && !note.trim()}
          onClick={() => transition(confirm)}>Xác nhận</button>
      </footer>
    </ManagementDialog>}
    {showConfirmation && <ManagementDialog title={confirm === 'depart' ? 'Bắt đầu di chuyển' : <>
      <span className="site-work-progress__confirmation-icon" aria-hidden="true">
        <Icon name={confirm === 'arrive' ? 'mapPin' : 'clipboardList'} size={24} />
      </span>
      {confirm === 'arrive' ? 'Xác nhận đến trang trại' : 'Bắt đầu khảo sát'}
    </>}
      className={confirm === 'depart' ? 'site-work-progress__depart-dialog' : 'site-work-progress__confirmation-dialog'}
      closeDisabled={busy} onClose={closeConfirmation}>
      <p>{confirm === 'depart'
        ? 'Xác nhận bắt đầu chuyến đi theo lịch đã chốt? Thời gian sẽ được ghi nhận từ máy chủ.'
        : confirm === 'arrive' ? 'Xác nhận đã đến trang trại? Ảnh sẽ được lưu cùng thời điểm đến nơi.'
          : 'Bạn xác nhận khách hàng đã sẵn sàng và đồng ý bắt đầu khảo sát tại trang trại?'}</p>
      {error && <div className="management-error" role="alert">{error}</div>}
      <div className="site-work-progress__dialog-actions">
        <button type="button" className="app-ui-button" disabled={busy} onClick={closeConfirmation}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy}
          onClick={() => transition(confirm)}>{busy ? 'Đang lưu…' : confirm === 'start-survey' ? 'Bắt đầu khảo sát' : 'Xác nhận'}</button>
      </div>
    </ManagementDialog>}
  </SectionCard>
}
