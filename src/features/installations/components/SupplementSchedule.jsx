import { useEffect, useState } from 'react'
import { api } from '../../../shared/api'
import { SectionCard } from '../../../shared/ui'
import { displayVietnameseTime, parseVietnamDateTime } from '../../../shared/utils/display'
import { button, primary } from '../constants/fieldWork'

const labels = {
  pendingReview: 'Lịch dự kiến chờ duyệt báo cáo',
  waitingReturn: 'Chờ xác nhận về trụ sở',
  waitingStock: 'Chờ bổ sung thiết bị',
  needsScheduling: 'Chờ hẹn lại',
  confirmed: 'Đã chốt lịch mới',
}

export default function SupplementSchedule({ job, view, onSaved }) {
  const schedule = view.supplementSchedule
  const [date, setDate] = useState('')
  const [agreed, setAgreed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [plan, setPlan] = useState(null)
  // Stock can be replenished by another user's action; refresh server state.
  useEffect(() => {
    if (!['waitingStock', 'waitingReturn'].includes(schedule.status)) return
    const timer = setInterval(onSaved, 30000)
    return () => clearInterval(timer)
  }, [schedule.status, onSaved])

  async function update(preview) {
    setBusy(true)
    setError('')
    try {
      const appointmentAt = parseVietnamDateTime(date).toISOString()
      const result = await api.request('/api/mf01/schedules/installation/' + job.id + '/' + (preview ? 'preview' : 'confirm'), {
        method: 'POST', retry: false,
        body: { expectedRevision: view.revision, expectedEventId: job.supplementScheduleEventId ?? 0, outcome: 'AGREED', appointmentAt },
      })
      if (preview) setPlan(result)
      else { setPlan(null); setDate(''); setAgreed(false); onSaved() }
    } catch (e) { setPlan(null); setError(e.message) }
    finally { setBusy(false) }
  }

  return <SectionCard title="Kế hoạch lắp đặt bổ sung">
    <p role="status"><strong>{labels[schedule.status] ?? 'Đang kiểm tra lịch'}</strong></p>
    {schedule.proposedReturnVisitAt && <p>Lịch dự kiến: {displayVietnameseTime(schedule.proposedReturnVisitAt)}</p>}
    {schedule.reason && <p>{schedule.reason}</p>}
    {schedule.status === 'waitingStock' && <p>Khi kho đủ thiết bị, hệ thống sẽ tự động kiểm tra lại lịch và cấp phát nếu hợp lệ. Không cần duyệt lại báo cáo.</p>}
    {schedule.status === 'waitingReturn' && <p>Không cần đợi Admin duyệt báo cáo để xác nhận đã về trụ sở.</p>}
    {schedule.status === 'needsScheduling' && view.canWork && <form className="management-form" onSubmit={e => { e.preventDefault(); if (plan && agreed) update(false) }}>
      <label>Giờ hẹn mới<input type="datetime-local" required value={date} onChange={e => { setDate(e.target.value); setPlan(null); setAgreed(false) }} /></label>
      <button className={button} type="button" disabled={!date || busy} onClick={() => update(true)}>Kiểm tra lịch</button>
      {plan && <>
        <p>Chuẩn bị: {displayVietnameseTime(plan.workStartAt)} · Về dự kiến: {displayVietnameseTime(plan.expectedReturnAt)}</p>
        <label><input type="checkbox" checked={agreed} onChange={e => setAgreed(e.target.checked)} /> Khách hàng đã đồng ý giờ hẹn mới</label>
        <button className={primary} disabled={!agreed || busy}>Xác nhận lịch mới</button>
      </>}
    </form>}
    {error && <p role="alert">{error}</p>}
  </SectionCard>
}
