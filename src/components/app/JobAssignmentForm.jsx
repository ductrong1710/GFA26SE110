import { parseVietnamDateTime, vietnamDateTimeInput } from '../../utils/display'
import { useState } from 'react'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'

export default function JobAssignmentForm({ requestId, job, onSaved }) {
  const [values, setValues] = useState({ technicianId: job?.technicianId ?? '', scheduledAt: vietnamDateTimeInput(job?.scheduledAt), note: '' })
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const technicians = useApiQuery('installation-technicians', signal => listAll('/api/installation-jobs/technicians', {}, signal))
  async function save(event) {
    event.preventDefault(); if (pending) return
    setPending(true); setError('')
    try {
      const row = await api.request(job ? `/api/installation-jobs/${job.id}/assignment` : `/api/installation-requests/${requestId}/jobs`, {
        method: 'POST', toastMessage: "Đã phân công kỹ thuật viên.", body: { expectedRevision: job?.revision ?? 0, technicianId: Number(values.technicianId), scheduledAt: parseVietnamDateTime(values.scheduledAt).toISOString(), note: values.note },
      })
      onSaved(row)
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const field = name => ({ value: values[name], onChange: event => setValues({ ...values, [name]: event.target.value }) })
  return <form className="management-form" onSubmit={save} aria-label="Phân công lắp đặt">
    <ApiState loading={technicians.loading} error={technicians.error} />
    <fieldset disabled={pending} className="management-form"><legend>{job ? "Đổi người hoặc đổi lịch" : "Xếp lịch lắp đặt"}</legend>
      <label>Kỹ thuật viên<select required {...field('technicianId')}><option value="">Chọn kỹ thuật viên đang hoạt động</option>
        {(technicians.data ?? []).map(row => <option key={row.id} value={row.id}>{row.fullName}</option>)}</select></label>
      <label>Lịch hẹn<input type="datetime-local" required {...field('scheduledAt')} /></label>
      <label>Ghi chú phân công<textarea required maxLength={2000} {...field('note')} /></label>
      <button type="submit" className="app-ui-button" disabled={technicians.loading || !!technicians.error}>{job ? "Lưu phân công" : "Tạo công việc lắp đặt"}</button>
    </fieldset>{error && <p role="alert">{error}</p>}
  </form>
}
