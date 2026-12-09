import { displayVietnameseTime, parseVietnamDateTime, vietnamDateTimeInput } from '../../../shared/utils/display'
import { Fragment, useId, useState } from 'react'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import Icon from '../../../shared/components/Icon'
import SiteVisitRouteMap, { routeDistance, routeDuration } from '../../consultations/components/SiteVisitRouteMap'

const duration = seconds => Number.isFinite(seconds) && seconds >= 0
  ? `${Math.floor(seconds / 60)} phút ${seconds % 60} giây` : '—'
const asHours = minutes => minutes == null ? ''
  : `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`

function asMinutes(input) {
  const match = /^(\d+):([0-5]\d)$/.exec(input)
  if (!match) return null
  const minutes = Number(match[1]) * 60 + Number(match[2])
  return minutes <= 2147483647 ? minutes : null
}

export function InstallationTripTimes({ trip, className, children }) {
  const facts = [
    ['Trụ sở', trip.officeName],
    ['Di chuyển chiều đi', duration(trip.outboundSeconds)],
    ['Di chuyển chiều về', duration(trip.returnSeconds)],
    ['Xuất phát sớm nhất', displayVietnameseTime(trip.earliestDepartureAt)],
    ['Xuất phát muộn nhất', displayVietnameseTime(trip.latestDepartureAt)],
    ['Hoàn thành dự kiến', displayVietnameseTime(trip.expectedCompletionAt)],
    ['Về trụ sở dự kiến', displayVietnameseTime(trip.expectedReturnAt)],
  ]
  return <dl className={className}>
    {facts.map(([label, value]) => className
      ? <div key={label}><dt>{label}</dt><dd>{value}</dd></div>
      : <Fragment key={label}><dt>{label}</dt><dd>{value}</dd></Fragment>)}
    {children}
  </dl>
}

export default function JobAssignmentForm({ requestId, job, onSaved, requiresAcceptance = false, vietnamese = false,
  requestedInstallationAt = job?.requestedInstallationAt, supplement = false, lockAppointment = false, suggestedReturnAt = null, compact = false, farmAddress }) {
  const label = (vi, en) => vietnamese ? vi : en
  const now = Date.now()
  const suggested = Date.parse(requestedInstallationAt) > now ? requestedInstallationAt : null
  const initialStart = supplement ? (lockAppointment ? requestedInstallationAt : null)
    : job?.scheduledAt ?? (requiresAcceptance ? requestedInstallationAt : null)
  const appointmentWarningId = useId()
  const [values, setValues] = useState({ technicianId: job?.technicianId ?? '', scheduledAt: vietnamDateTimeInput(initialStart),
    officeCode: job?.trip?.officeCode ?? '', preparationHours: asHours(job?.trip?.preparationMinutes),
    installationHours: asHours(job?.trip?.installationMinutes), note: '' })
  const [pending, setPending] = useState(false)
  const [previewing, setPreviewing] = useState(false)
  const [preview, setPreview] = useState(null)
  const [error, setError] = useState('')
  const from = lockAppointment && suggested ? new Date(suggested) : parseVietnamDateTime(values.scheduledAt)
  const futureAppointment = +from > now
  const expiredAppointment = !supplement && Number.isFinite(+from) && !futureAppointment
  const preparationMinutes = asMinutes(values.preparationHours)
  const installationMinutes = asMinutes(values.installationHours)
  const validTrip = Boolean(values.officeCode && futureAppointment && preparationMinutes !== null && installationMinutes > 0)
  const trip = validTrip ? { officeCode: values.officeCode, appointmentAt: from.toISOString(),
    preparationMinutes, installationMinutes } : null
  const tripKey = JSON.stringify(trip)
  const autoPlan = useApiQuery('installation-trip:' + JSON.stringify([requestId, job?.id, tripKey]),
    async signal => {
      await new Promise(resolve => setTimeout(resolve, 350))
      signal.throwIfAborted()
      return api.request(`/api/installation-requests/${requestId ?? job.installationRequestId}/trip-preview`,
        { method: 'POST', retry: false, toast: false, body: trip, signal, timeout: 16000 })
    }, Boolean(compact && requiresAcceptance && validTrip))
  const plan = compact ? autoPlan.data : validTrip && preview?.key === tripKey ? preview.plan : null
  const offices = useApiQuery('installation-offices', signal => api.request('/api/site-visit-offices', { signal }), requiresAcceptance)
  const destinationPreview = useApiQuery(JSON.stringify(['installation-destination', requestId]),
    signal => api.request('/api/installation-requests/' + requestId + '/route-preview', { signal, toast: false }),
    Boolean(compact && requiresAcceptance && requestId))
  const routePreview = useApiQuery(JSON.stringify(['installation-route', requestId, values.officeCode]),
    signal => api.request('/api/installation-requests/' + requestId + '/route-preview',
      { signal, query: { officeCode: values.officeCode }, toast: false, timeout: 16000 }),
    Boolean(compact && requiresAcceptance && requestId && values.officeCode))
  const appointment = plan ? (plan.appointmentAt ?? trip.appointmentAt)
    : !requiresAcceptance && futureAppointment ? from.toISOString() : null
  const end = plan?.expectedReturnAt ?? (appointment ? new Date(Date.parse(appointment) + 7200000).toISOString() : null)
  const windowStart = plan?.earliestDepartureAt ?? appointment
  const technicians = useApiQuery('installation-technicians', signal => listAll('/api/installation-jobs/technicians', {}, signal),
    !requiresAcceptance && !appointment)
  const availability = useApiQuery(`installation-availability:${job?.id ?? requestId}:${appointment}:${windowStart}:${end}`, signal =>
    api.request('/api/operations/available-technicians', { signal, query: { from: windowStart, to: end,
      fieldAppointment: appointment, installationTrip: requiresAcceptance, ...(job && { excludeType: 'INSTALLATION', excludeId: job.id }) } }),
  Boolean(appointment && end))
  const options = availability.data?.technicians
  const blockedTechnicians = availability.data?.unavailableTechnicians ?? []
  const validTechnician = options?.some(item => String(item.id) === String(values.technicianId))
  const selectedConflict = blockedTechnicians.find(row => String(row.id) === String(values.technicianId))
  const conflict = selectedConflict && <p role="status">{selectedConflict.fullName} · {selectedConflict.reason}</p>
  const excluded = !supplement && blockedTechnicians.length > 0 && <details><summary>Kỹ thuật viên không khả dụng</summary>
    <ul>{blockedTechnicians.map(row => <li key={row.id}>{row.fullName} · {row.reason}</li>)}</ul>
  </details>
  async function previewTrip() {
    if (!trip || previewing) return
    setPreviewing(true); setError(''); setPreview(null)
    try {
      const result = await api.request(`/api/installation-requests/${requestId ?? job.installationRequestId}/trip-preview`, {
        method: 'POST', retry: false, body: trip, timeout: 16000,
      })
      setPreview({ key: tripKey, plan: result })
    } catch (err) { setError(err.message) } finally { setPreviewing(false) }
  }
  async function save(event) {
    event.preventDefault()
    if (pending || !appointment || !validTechnician || availability.loading || requiresAcceptance && !plan) return
    setPending(true); setError('')
    try {
      if (supplement) {
        await api.request('/api/installation-jobs/' + job.id + '/field-work/trip/schedule', {
          method: 'POST', retry: false, body: { expectedRevision: job.revision, trip },
          toastMessage: 'Đã lập lịch chuyến lắp đặt bổ sung.',
        })
        onSaved()
        return
      }
      const row = await api.request(job ? `/api/installation-jobs/${job.id}/assignment` : `/api/installation-requests/${requestId}/jobs`, {
        method: 'POST', toastMessage: requiresAcceptance ? 'Đã phân công. Chờ kỹ thuật viên tiếp nhận.' : label('Đã phân công kỹ thuật viên.', 'Đã phân công kỹ thuật viên.'),
        body: { expectedRevision: job?.revision ?? 0, technicianId: Number(values.technicianId), scheduledAt: from.toISOString(),
          ...(requiresAcceptance && { trip }), note: values.note },
      })
      onSaved(row)
    } catch (err) {
      setError(err.message)
    } finally { setPending(false) }
  }
  const field = name => ({ value: values[name], onChange: event => setValues({ ...values, [name]: event.target.value }) })
  function applyReturnSuggestion() {
    setValues(current => ({ ...current, scheduledAt: vietnamDateTimeInput(suggestedReturnAt) }))
    setPreview(null)
    setError('')
  }
  const durationField = name => ({ value: values[name], onChange: event => {
    const value = event.target.value.replace(/[^\d:]/g, '')
    setValues(previous => ({ ...previous, [name]: value.replace(/^(\d{2})(\d{2})$/, '$1:$2') }))
  } })
  const formClass = compact ? 'management-form installation-assignment-compact' : 'management-form'
  if (requiresAcceptance) {
    const office = offices.data?.find(item => item.code === values.officeCode)
    const road = routePreview.data?.route
    const destination = routePreview.data?.destination ?? destinationPreview.data?.destination
    const scheduleFields = <>
      <label>Trụ sở<select required {...field('officeCode')}>
        <option value="">Chọn trụ sở</option>
        {(offices.data ?? []).filter(office => office.coordinates).map(office => <option key={office.code} value={office.code}>{office.label}</option>)}
      </select></label>
      <label>Giờ hẹn lắp đặt<input type="datetime-local" required readOnly={lockAppointment}
        aria-invalid={expiredAppointment || undefined} aria-describedby={expiredAppointment ? appointmentWarningId : undefined}
        {...field('scheduledAt')} /></label>
      {supplement && suggestedReturnAt && !lockAppointment &&
        <button type="button" className="app-ui-button" onClick={applyReturnSuggestion}>Dùng giờ gợi ý</button>}
      {expiredAppointment && <p id={appointmentWarningId} role="status">
        Giờ hẹn đã qua. Chọn giờ mới trong tương lai để tính lịch công tác.
      </p>}
      <label>Thời gian chuẩn bị<input inputMode="numeric" placeholder="00:30" required
        aria-invalid={Boolean(values.preparationHours && preparationMinutes === null)} {...durationField('preparationHours')} /></label>
      <label>Thời gian lắp đặt dự kiến<input inputMode="numeric" placeholder="01:30" required
        aria-invalid={Boolean(values.installationHours && !(installationMinutes > 0))} {...durationField('installationHours')} /></label>
    </>
    const previewButton = <button type="button" className="app-ui-button" disabled={!validTrip || previewing} onClick={previewTrip}>
      {compact && <Icon name="clock3" size={17} />}{previewing ? 'Đang tính tuyến…' : 'Tính lịch công tác'}
    </button>
    const noteField = <label>Ghi chú nhiệm vụ<textarea required maxLength={2000} rows={compact ? 3 : undefined}
      placeholder={compact ? 'Nhập nội dung phân công hoặc lưu ý cho kỹ thuật viên' : undefined} {...field('note')} /></label>
    const assignButton = <button type="submit" className={compact ? 'app-ui-button app-ui-button--primary' : 'app-ui-button'}
      disabled={!plan || !validTechnician || availability.loading || !!availability.error}>
      {compact && <Icon name="userCheck" size={17} />}{supplement ? 'Xác nhận lịch bổ sung' : job ? 'Lưu phân công lại' : 'Phân công KTV'}
    </button>
    return <form className={formClass} onSubmit={save} aria-label="Lập lịch và phân công kỹ thuật viên">
      {!compact && <p>{lockAppointment ? 'Lịch KTV đã thống nhất với khách' : supplement ? 'Lịch khách đề nghị' : 'Lịch đề nghị từ báo cáo AE'} {displayVietnameseTime(requestedInstallationAt)}</p>}
      <ApiState vietnamese {...offices} />
      <ApiState vietnamese {...availability} />
      <fieldset disabled={pending || previewing} className="management-form">
        {compact ? <section aria-label="Tuyến đường và lịch công tác" className="installation-assignment-planning">
          <div className="installation-assignment-controls">
            <div className="installation-assignment-schedule">{scheduleFields}</div>
            {(farmAddress || destination) && <div className="installation-assignment-destination"><strong>Điểm đến (B)</strong>
              {farmAddress && !/^https:\/\/maps\.app\.goo\.gl\/[\w-]+\/?$/.test(farmAddress) && <span>{farmAddress}</span>}
              <a className="app-ui-button" href={/^https:\/\/maps\.app\.goo\.gl\/[\w-]+\/?$/.test(farmAddress)
                ? farmAddress : 'https://www.google.com/maps/search/?api=1&query=' + encodeURIComponent(
                  destination ? `${destination.latitude},${destination.longitude}` : farmAddress)}
                target="_blank" rel="noreferrer">Mở Google Maps <Icon name="arrow" size={15} /></a>
            </div>}
            <ApiState vietnamese {...autoPlan} />
          </div>
          <div className="installation-assignment-map">
            <ApiState vietnamese {...destinationPreview} />
            <ApiState vietnamese {...routePreview} />
            {road && <p className="installation-assignment-map-summary" role="status">Chiều đi · {routeDistance(road.distanceMeters)} · {routeDuration(road.durationSeconds)}</p>}
            <SiteVisitRouteMap readOnly compact origin={office?.coordinates}
              destination={destination} route={road ? { systemRoute: road } : undefined} />
          </div>
        </section> : scheduleFields}
        {((values.preparationHours && preparationMinutes === null) || (values.installationHours && !(installationMinutes > 0))) &&
          <p role="alert">Nhập thời lượng theo dạng HH:MM, phút từ 00 đến 59. Thời gian lắp đặt phải lớn hơn 00:00.</p>}
        {!compact && previewButton}
        {plan && (compact ? <div className="installation-assignment-route"><InstallationTripTimes trip={plan} /></div> : <InstallationTripTimes trip={plan} />)}
        {!supplement && <label>Kỹ thuật viên<select required disabled={!plan || availability.loading} {...field('technicianId')}>
          <option value="">{compact && !plan ? 'Nhập đủ thông tin lịch và thời lượng' : 'Chọn kỹ thuật viên có lịch phù hợp'}</option>
          {selectedConflict && <option value={selectedConflict.id} disabled>{selectedConflict.fullName} · Đang bận</option>}
          {(options ?? []).map(row => <option key={row.id} value={row.id}>{row.fullName}</option>)}
        </select></label>}
        {conflict}
        {excluded}
        {plan && !availability.loading && options?.length === 0 && <p>Không có kỹ thuật viên rảnh trong khoảng này.</p>}
        {supplement && plan && !availability.loading && !validTechnician && <p>Kỹ thuật viên phụ trách bận trong khung giờ này.</p>}
        {!supplement && (compact ? <div className="installation-assignment-note">{noteField}
          <span aria-hidden="true">{values.note.length}/2000</span>
        </div> : noteField)}
        {compact ? <div className="installation-assignment-actions">{assignButton}</div> : assignButton}
      </fieldset>{error && <p role="alert">{error}</p>}
    </form>
  }
  return <form className={formClass} onSubmit={save} aria-label={label('Lập lịch và phân công kỹ thuật viên', 'Phân công lắp đặt')}>
    <ApiState vietnamese={vietnamese} loading={technicians.loading} error={technicians.error &&
      (vietnamese ? { message: 'Không thể tải danh sách kỹ thuật viên.' } : technicians.error)} />
    {appointment && <ApiState vietnamese={vietnamese} {...availability} />}
    <fieldset disabled={pending} className="management-form"><legend>{job ? label('Phân công lại hoặc đổi lịch', 'Phân công lại hoặc đổi lịch') : label('Lập lịch lắp đặt', 'Đặt lịch lắp đặt')}</legend>
      <label>{label('Kỹ thuật viên', 'Kỹ thuật viên')}<select required {...field('technicianId')}><option value="">{label('Chọn kỹ thuật viên', 'Chọn kỹ thuật viên đang hoạt động')}</option>
        {selectedConflict && <option value={selectedConflict.id} disabled>{selectedConflict.fullName} · Đang bận</option>}
        {((appointment ? options : technicians.data) ?? []).map(row => <option key={row.id} value={row.id}>{row.fullName}</option>)}</select></label>
      <label>{label('Giờ hẹn lắp đặt', 'Lịch hẹn')}<input type="datetime-local" required {...field('scheduledAt')} /></label>
      {conflict}
      {excluded}
      <label>{label('Ghi chú nhiệm vụ', 'Ghi chú phân công')}<textarea required maxLength={2000} {...field('note')} /></label>
      <button type="submit" className="app-ui-button" disabled={!appointment || !validTechnician || availability.loading || !!availability.error}>
        {job ? label('Lưu phân công', 'Lưu phân công') : 'Phân công kỹ thuật viên'}</button>
    </fieldset>{error && <p role="alert">{error}</p>}
  </form>
}
