import { parseVietnamDateTime, vietnamDateTimeInput } from '../../utils/display'
import { useState } from 'react'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import ConsultationDraftGuard from './ConsultationDraftGuard'
import { TablePagination } from './ui'

export default function ServiceJobAssignmentForm({ incidentId, needsDevice = false, job, onSaved }) {
  const reopen = job?.status === 'CLOSED'
  const [open, setOpen] = useState(!needsDevice)
  const [page, setPage] = useState(1)
  const [assignmentId, setAssignmentId] = useState('')
  const [staleAssignment, setStaleAssignment] = useState(false)
  const [values, setValues] = useState({ type: job?.type ?? 'REPAIR', technicianId: job?.technicianId ?? '', scheduledAt: vietnamDateTimeInput(job?.scheduledAt), note: '' })
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const assignmentsPath = `/api/device-incidents/${incidentId}/eligible-assignments`
  const assignments = useApiQuery(assignmentsPath + ':' + page, signal => api.get(assignmentsPath, { page, pageSize: 20 }, signal), needsDevice && open)
  const options = assignments.data?.items ?? []
  const pagination = assignments.data?.pagination
  const selected = options.find(row => String(row.id) === assignmentId)
  const deviceRequired = needsDevice && (!selected || assignments.loading || !!assignments.error)
  const hasScheduleDraft = Boolean(values.note || values.technicianId || values.scheduledAt || values.type !== 'REPAIR')
  const showSchedule = !needsDevice || Boolean(selected) || hasScheduleDraft
  const technicians = useApiQuery('installation-technicians', signal => listAll('/api/installation-jobs/technicians', {}, signal), open && showSchedule)

  function refreshAssignments() {
    setAssignmentId('')
    setPage(1)
    assignments.reload()
  }
  async function save(event) {
    event.preventDefault()
    if (pending || deviceRequired) return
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
          technicianId: Number(values.technicianId),
          scheduledAt: parseVietnamDateTime(values.scheduledAt).toISOString(),
          note: values.note,
          ...(needsDevice && { rentalDeviceAssignmentId: selected.id }),
          ...(reopen && { reopen: true }),
        },
      })
      onSaved(row)
    } catch (err) {
      if (needsDevice && err.status === 422 && err.message === 'Chọn thiết bị hiện thuộc nông trại đã báo sự cố.') {
        setStaleAssignment(true)
        refreshAssignments()
      } else setError(err.message)
    } finally { setPending(false) }
  }
  const field = name => ({ value: values[name], onChange: event => setValues({ ...values, [name]: event.target.value }) })
  if (!open) return <button type="button" className="app-ui-button" onClick={() => setOpen(true)}>Giao việc cho kỹ thuật viên</button>
  return <form className={job ? 'management-form' : 'management-form incident-assignment'} onSubmit={save} aria-label="Phân công dịch vụ">
    {!job && <ConsultationDraftGuard isDirty={() => Boolean(assignmentId) || hasScheduleDraft}
      title="Phân công chưa lưu" guardSearch busy={pending} />}
    <fieldset disabled={pending} className="management-form"><legend>{reopen ? 'Mở lại công việc dịch vụ' : job ? 'Đổi người hoặc đổi lịch' : 'Xếp lịch dịch vụ'}</legend>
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
          <label>Kỹ thuật viên<select required disabled={technicians.loading || !!technicians.error} {...field('technicianId')}><option value="">Chọn kỹ thuật viên đang hoạt động</option>
            {(technicians.data ?? []).map(row => <option key={row.id} value={row.id}>{row.fullName}</option>)}</select></label>
          <label>Lịch hẹn<input type="datetime-local" required {...field('scheduledAt')} /></label>
        </div>
        <ApiState loading={technicians.loading} error={technicians.error} reload={technicians.reload} />
        <label>Ghi chú phân công<textarea required maxLength={2000} {...field('note')} /></label>
      </>}
      <button type="submit" className="app-ui-button" disabled={technicians.loading || !!technicians.error || deviceRequired}>{reopen ? 'Mở lại công việc dịch vụ' : job ? 'Lưu phân công' : 'Tạo công việc dịch vụ'}</button>
    </fieldset>{error && <p role="alert">{error}</p>}
  </form>
}
