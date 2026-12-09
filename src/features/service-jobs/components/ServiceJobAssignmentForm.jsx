import { parseVietnamDateTime, vietnamDateTimeInput } from '../../../shared/utils/display'
import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import { readDraft, writeDraft } from '../utils/serviceMaterialDraft'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import { TablePagination } from '../../../shared/ui'

function scheduleWindow(values, job) {
  // Preserve the stored instant when a minute-precision input was left untouched.
  const instant = (value, stored) => stored && value === vietnamDateTimeInput(stored) ? Date.parse(stored) : +parseVietnamDateTime(value)
  if (!values.departureAt || !values.scheduledAt || !values.scheduledEndAt) return {}
  const start = instant(values.departureAt, job?.departureAt)
  const arrival = instant(values.scheduledAt, job?.scheduledAt)
  const end = instant(values.scheduledEndAt, job?.scheduledEndAt)
  if (!(start > Date.now())) return { error: 'Chọn giờ rời trụ sở trong tương lai.' }
  if (!(start <= arrival && arrival <= end && start < end)) return { error: 'Kiểm tra thứ tự giờ rời trụ sở, đến nông trại và về trụ sở.' }
  if (end - arrival > 24 * 3600000) return { error: 'Giờ về trụ sở cách giờ đến nông trại tối đa 24 giờ.' }
  return { from: new Date(start).toISOString(), arrival: new Date(arrival).toISOString(), to: new Date(end).toISOString() }
}

export default function ServiceJobAssignmentForm({ incidentId, needsDevice = false, job, onSaved, followUp = false, suggestedAt, draftKey, onConflict }) {
  const reopen = job?.status === 'CLOSED'
  const [open, setOpen] = useState(!needsDevice)
  const [page, setPage] = useState(1)
  const [assignmentId, setAssignmentId] = useState('')
  const [staleAssignment, setStaleAssignment] = useState(false)
  const [initial] = useState(() => ({
    type: job?.type ?? 'REPAIR', technicianId: String(job?.technicianId ?? ''), scheduledAt: vietnamDateTimeInput(followUp ? suggestedAt : job?.scheduledAt),
    departureAt: followUp ? '' : vietnamDateTimeInput(job?.departureAt),
    scheduledEndAt: !followUp && job?.departureAt ? vietnamDateTimeInput(job.scheduledEndAt) : '',
    note: '',
  }))
  const [values, setValues] = useState(() => draftKey && readDraft(draftKey) || initial)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const assignmentsPath = `/api/device-incidents/${incidentId}/eligible-assignments`
  const assignments = useApiQuery(assignmentsPath + ':' + page, signal => api.get(assignmentsPath, { page, pageSize: 20 }, signal), needsDevice && open)
  const options = assignments.data?.items ?? []
  const pagination = assignments.data?.pagination
  const selected = options.find(row => String(row.id) === assignmentId)
  const deviceRequired = needsDevice && (!selected || assignments.loading || !!assignments.error)
  const hasScheduleDraft = values.note !== initial.note || values.type !== initial.type || values.departureAt !== initial.departureAt || values.scheduledAt !== initial.scheduledAt ||
    values.scheduledEndAt !== initial.scheduledEndAt || Boolean(values.technicianId && values.technicianId !== initial.technicianId)
  const showSchedule = !needsDevice || Boolean(selected) || hasScheduleDraft
  const { from, arrival, to, error: timeError } = scheduleWindow(values, job)
  const availability = useApiQuery(`service-availability:${job?.id ?? 'new'}:${from}:${arrival}:${to}`, signal =>
    api.request('/api/operations/available-technicians', { signal, query: { from, to, fieldAppointment: arrival, installationTrip: true, ...(job && { excludeType: 'SERVICE', excludeId: job.id }) } }),
    open && showSchedule && Boolean(from))
  const free = availability.data?.technicians ?? []
  const busy = availability.data?.unavailableTechnicians ?? []
  const technician = free.find(row => String(row.id) === values.technicianId)
  const canAssign = Boolean(from && technician) && !deviceRequired && !availability.loading && !availability.error
  if (availability.data && values.technicianId && !technician) setValues({ ...values, technicianId: '' })

  function refreshAssignments() {
    setAssignmentId('')
    setPage(1)
    assignments.reload()
  }
  async function save(event) {
    event.preventDefault()
    if (pending || !canAssign) return
    if (Date.parse(from) <= Date.now()) { setError('Chọn lịch hẹn trong tương lai.'); return }
    setPending(true)
    setError('')
    try {
      const row = await api.request(job ? `/api/service-jobs/${job.id}/assignment` : `/api/device-incidents/${incidentId}/jobs`, {
        ...(needsDevice && { toast: false }),
        ...(!job && !needsDevice && { toastMessage: 'Đã tạo công việc dịch vụ.' }),
        method: 'POST',
        body: {
          type: values.type,
          expectedRevision: job?.revision ?? 0,
          technicianId: technician.id,
          departureAt: from,
          scheduledAt: arrival,
          scheduledEndAt: to,
          note: values.note,
          ...(needsDevice && { rentalDeviceAssignmentId: selected.id }),
          ...(reopen && { reopen: true }),
        },
      })
      if (draftKey) writeDraft(draftKey, null)
      onSaved(row)
    } catch (err) {
      if (needsDevice && err.status === 422 && err.message === 'Chọn thiết bị hiện thuộc nông trại đã báo sự cố.') {
        setStaleAssignment(true)
        refreshAssignments()
      } else {
        setError(err.message)
        if (err.status === 409) {
          availability.reload()
          if (err.message?.includes('đã thay đổi')) onConflict?.()
        }
      }
    } finally { setPending(false) }
  }
  const field = name => ({ value: values[name], onChange: event => {
    const next = { ...values, [name]: event.target.value }
    setValues(next)
    if (draftKey) writeDraft(draftKey, next)
    setError('')
  } })
  if (!open) return <button type="button" className="app-ui-button" onClick={() => setOpen(true)}>Giao việc cho kỹ thuật viên</button>
  return <form className={job ? 'management-form' : 'management-form incident-assignment'} onSubmit={save} aria-label="Phân công dịch vụ">
    <ConsultationDraftGuard isDirty={() => Boolean(assignmentId) || hasScheduleDraft}
      title="Phân công chưa lưu" guardSearch busy={pending} />
    <fieldset disabled={pending} className="management-form"><legend>{followUp ? 'Xếp chuyến bổ sung' : reopen ? 'Mở lại công việc dịch vụ' : job ? 'Đổi người hoặc đổi lịch' : 'Xếp lịch dịch vụ'}</legend>
      {needsDevice && <>
        <label>Thiết bị gặp sự cố<select required value={selected ? assignmentId : ''} disabled={assignments.loading || !!assignments.error || !options.length}
          aria-invalid={staleAssignment} aria-describedby={staleAssignment ? 'assignment-error' : undefined}
          onChange={event => { setAssignmentId(event.target.value); setStaleAssignment(false) }}>
          <option value="">Chọn thiết bị của nông trại</option>
          {options.map(row => <option key={row.id} value={row.id}>{row.code} · {row.name}</option>)}
        </select></label>
        {staleAssignment && <p id="assignment-error" role="alert" className="management-error">Thiết bị vừa chọn không còn đủ điều kiện. Vui lòng chọn lại.</p>}
        <ApiState loading={assignments.loading} error={assignments.error && { message: 'Không tải được danh sách thiết bị. ' + assignments.error.message }} reload={assignments.reload} />
        {assignments.data && !options.length && <div>
          <p role="status">{pagination?.totalItems ? 'Trang này không còn thiết bị.' : 'Không có thiết bị hợp đồng giấy đủ điều kiện cho hồ sơ này.'}</p>
          <button type="button" className="app-ui-button" onClick={refreshAssignments}>Tải lại danh sách thiết bị</button>
        </div>}
        {pagination?.totalPages > 1 && <TablePagination {...pagination} label="Phân trang thiết bị" itemLabel="thiết bị"
          onPageChange={next => { if (next !== page) { setAssignmentId(''); setPage(next) } }} />}
      </>}
      {showSchedule && <>
        <div className={job ? 'app-ui-stack' : 'app-ui-grid'}>
          <label>Loại dịch vụ<select required disabled={Boolean(job)} {...field('type')}><option value="REPAIR">Sửa chữa</option><option value="MAINTENANCE">Bảo trì</option></select></label>
          <label>Rời trụ sở (giờ Việt Nam)<input type="datetime-local" required {...field('departureAt')} /></label>
          <label>Đến nông trại (giờ Việt Nam)<input type="datetime-local" required {...field('scheduledAt')} /></label>
          <label>Về trụ sở (giờ Việt Nam)<input type="datetime-local" required {...field('scheduledEndAt')} /></label>
        </div>
        {timeError && <p role="alert" className="management-error">{timeError}</p>}
        <label>Kỹ thuật viên<select required aria-label="Kỹ thuật viên" disabled={!free.length || availability.loading || !!availability.error}
          {...field('technicianId')} value={technician ? values.technicianId : ''}>
          <option value="">{from ? 'Chọn kỹ thuật viên rảnh' : 'Nhập lịch hẹn để tìm kỹ thuật viên'}</option>
          {free.map(row => <option key={row.id} value={row.id}>{row.fullName}</option>)}</select></label>
        <ApiState loading={availability.loading} error={availability.error && { message: 'Không tải được lịch kỹ thuật viên. ' + availability.error.message }} reload={availability.reload} />
        {availability.data && !free.length && <p role="status">Không có kỹ thuật viên rảnh trong khung giờ này. Vui lòng chọn lịch khác.</p>}
        {busy.length > 0 && <details><summary>Kỹ thuật viên bận ({busy.length})</summary><ul>
          {busy.map(row => <li key={row.id}>{row.fullName} · {row.reason}</li>)}
        </ul></details>}
        <label>Ghi chú phân công<textarea required maxLength={2000} {...field('note')} /></label>
      </>}
      <button type="submit" className="app-ui-button" disabled={!canAssign}>{followUp ? 'Gửi lịch chuyến bổ sung' : reopen ? 'Mở lại công việc dịch vụ' : job ? 'Lưu phân công' : 'Tạo công việc dịch vụ'}</button>
    </fieldset>{error && <p role="alert">{error}</p>}
  </form>
}
