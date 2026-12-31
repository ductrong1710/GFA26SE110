import { useState } from 'react'
import { api } from '../../shared/api'
import ManagementDialog from '../../shared/components/ManagementDialog'
import { showToast } from '../../shared/utils/toast'
import { allowed, pathFor, staleMessage } from './scheduleApi'
import { Times } from './Schedule'

const dateVN = value => new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(value))

export default function Reschedule({ schedule, reload }) {
  const [draft, setDraft] = useState(null)
  if (!schedule?.canReschedule || !allowed(schedule, 'RESCHEDULE')) return null
  return <>
    <button type="button" className="app-ui-button" onClick={() => setDraft(schedule)}>Hẹn lại lịch</button>
    {draft && <ContactForm original={draft} current={schedule} reload={reload} close={() => setDraft(null)} />}
  </>
}

function ContactForm({ original, current, reload, close }) {
  const [agreed, setAgreed] = useState(true)
  const [appointment, setAppointment] = useState('')
  const [minutes, setMinutes] = useState('')
  const [note, setNote] = useState('')
  const [preview, setPreview] = useState(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const day = dateVN(current.serverNow)
  const sameDay = agreed && dateVN(original.scheduledAt) === day && appointment.slice(0, 10) === day
  const stale = original.scheduleRevision !== current.scheduleRevision || original.eventId !== current.eventId ||
    original.tripId !== current.tripId || original.employeeId !== current.employeeId
  const payload = { expectedRevision: original.scheduleRevision, expectedEventId: original.eventId,
    outcome: agreed ? 'AGREED' : 'DECLINED', note: note.trim(),
    ...(agreed && appointment && { appointmentAt: appointment + ':00+07:00' }),
    ...(sameDay && minutes !== '' && { remainingPreparationMinutes: Number(minutes) }) }
  const ready = preview && JSON.stringify(payload) === preview.key
  async function submit(event) {
    event.preventDefault()
    if (stale || busy) return
    const check = agreed && !ready
    setBusy(true)
    setError('')
    try {
      const data = await api.request(pathFor(original) + (check ? '/preview' : '/confirm'),
        { method: 'POST', body: payload, retry: false, toast: false })
      if (check) setPreview({ plan: data, key: JSON.stringify(payload) })
      else {
        close()
        reload()
        showToast('success', agreed ? 'Đã chốt lịch mới.' : 'Đã ghi nhận và thông báo cho quản trị viên.')
      }
    } catch (err) {
      setPreview(null)
      if ([409, 403, 404].includes(err.status)) {
        close()
        reload()
        showToast('error', err.status === 409 ? staleMessage + ' ' + err.message : 'Bạn không còn quyền xử lý lịch này.')
      } else setError(err.message)
    } finally { setBusy(false) }
  }
  return <ManagementDialog title="Hẹn lại lịch" description={'Hồ sơ #' + original.id + ' · Giờ Việt Nam'}
    closeDisabled={busy} onClose={() => !busy && close()}>
    <form className="mf-form" onSubmit={submit} onChange={() => { setPreview(null); setError('') }}>
      <label>Kết quả liên hệ<select value={agreed ? 'AGREED' : 'DECLINED'} disabled={busy}
        onChange={event => setAgreed(event.target.value === 'AGREED')}>
        <option value="AGREED">Khách đồng ý hẹn lại</option>
        <option value="DECLINED">Khách không đồng ý đổi lịch</option>
      </select></label>
      {agreed && <label>Ngày giờ hẹn mới<input type="datetime-local" required disabled={busy} value={appointment}
        onChange={event => { setAppointment(event.target.value); setMinutes('') }} /></label>}
      {sameDay && <label>Thời gian chuẩn bị còn lại (phút)
        <input type="number" min="0" value={minutes} disabled={busy} onChange={event => setMinutes(event.target.value)} />
        <small>Nhập 0 nếu đã chuẩn bị xong. Để trống để tính đủ thời gian ban đầu.</small></label>}
      <label>{agreed ? 'Ghi chú liên hệ' : 'Lý do khách từ chối'}
        <textarea required={!agreed} maxLength={1000} disabled={busy} value={note} onChange={event => setNote(event.target.value)} /></label>
      {ready && <Times plan={preview.plan} />}
      {(error || stale) && <p role="alert">{stale ? staleMessage : error}</p>}
      <div className="mf-controls">
        <button type="button" className="app-ui-button" onClick={close} disabled={busy}>Hủy</button>
        <button className="app-ui-button app-ui-button--primary" disabled={busy || stale || (agreed ? !appointment : !note.trim())}>
          {busy ? 'Đang xử lý…' : !agreed ? 'Ghi nhận từ chối' : ready ? 'Xác nhận lịch mới' : 'Xem trước lịch'}
        </button>
      </div>
    </form>
  </ManagementDialog>
}
