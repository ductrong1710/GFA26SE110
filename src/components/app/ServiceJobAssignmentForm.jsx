import { vietnamDateTimeInput } from '../../utils/display'
import { serviceSchedule } from '../../utils/serviceSchedule'
import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import TechnicianSchedulePicker from './TechnicianSchedulePicker'

export default function ServiceJobAssignmentForm({ incidentId, job, onSaved, onReload }) {
  const reopen = job?.status === 'CLOSED'
  const [values, setValues] = useState({ type: job?.type ?? 'REPAIR', technicianId: '', scheduledAt: vietnamDateTimeInput(job?.scheduledAt), scheduledEndAt: vietnamDateTimeInput(job?.scheduledEndAt), departureAt: vietnamDateTimeInput(job?.departureAt), returnAt: vietnamDateTimeInput(job?.returnAt), note: '' })
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [conflict, setConflict] = useState(false)
  const interval = serviceSchedule(values)
  const technicians = useApiQuery(`available:${job?.id}:${JSON.stringify(interval.dates)}`,
    signal => api.request('/api/operations/available-technicians', { query: { from: interval.dates.scheduledAt, to: interval.dates.scheduledEndAt, departureAt: interval.dates.departureAt, returnAt: interval.dates.returnAt, ...(job && { excludeType: 'SERVICE', excludeId: job.id }) }, signal }), !interval.error)
  const eligible = !interval.error && !technicians.loading && !technicians.error && technicians.data?.technicians?.some(row => row.id === Number(values.technicianId))
  async function save(event) {
    event.preventDefault(); if (pending || conflict) return
    if (!eligible) { setError(interval.error ?? "Chọn kỹ thuật viên trống lịch trong khoảng thời gian này."); return }
    setPending(true); setError('')
    try {
      const row = await api.request(job ? `/api/service-jobs/${job.id}/assignment` : `/api/device-incidents/${incidentId}/jobs`, {
        ...(!job && { toastMessage: "Đã tạo công việc dịch vụ." }), method: 'POST',
        body: { type: job?.type ?? values.type, expectedRevision: job?.revision ?? 0, technicianId: Number(values.technicianId), ...interval.dates, note: values.note, ...(reopen && { reopen: true }) },
      })
      setValues(previous => ({ ...previous, technicianId: '', note: '' })); onSaved(row)
    } catch (err) { setError(err.message); if (err.status === 409) setConflict(true) } finally { setPending(false) }
  }
  async function reload() {
    setPending(true)
    try {
      if (job) {
        if (!onReload) throw new Error("Mở lại công việc để tải phiên bản mới nhất trước khi thử lại.")
        await onReload()
      }
      setValues(previous => ({ ...previous, technicianId: '' })); technicians.reload(); setConflict(false); setError('')
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const change = (name, value) => setValues(previous => ({ ...previous, [name]: value, ...(name.endsWith('At') ? { technicianId: '' } : {}) }))
  return <form className="management-form" onSubmit={save} aria-label="Phân công dịch vụ">
    <fieldset disabled={pending} className="management-form"><legend>{reopen ? "Mở lại công việc dịch vụ" : job?.status === 'UNASSIGNED' ? "Phân công công việc đang chờ" : job ? "Đổi người hoặc đổi lịch" : "Xếp lịch dịch vụ"}</legend>
      <label>Loại dịch vụ<select required disabled={Boolean(job)} value={values.type} onChange={event => change('type', event.target.value)}><option value="REPAIR">Sửa chữa</option><option value="MAINTENANCE">Bảo trì</option></select></label>
      <TechnicianSchedulePicker values={values} onChange={change} interval={interval} technicians={technicians} job={job} />
      <label>Ghi chú phân công<textarea required maxLength={2000} value={values.note} onChange={event => change('note', event.target.value)} /></label>
      <button type="submit" className="app-ui-button" disabled={!eligible || conflict}>{reopen ? "Mở lại công việc dịch vụ" : job ? "Lưu phân công" : "Tạo công việc dịch vụ"}</button>
    </fieldset>{error && <p role="alert">{error}</p>}
    {conflict && <><p>Bản nháp đã được giữ. Tải lại công việc và lịch trống, kiểm tra rồi gửi lại.</p><button type="button" disabled={pending} onClick={reload}>Tải lại công việc và lịch trống mới nhất</button></>}
  </form>
}
