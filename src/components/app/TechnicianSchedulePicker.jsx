import { displayStatus } from '../../utils/vietnamese.js'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayTime } from '../../utils/display'
import ApiState from './ApiState'

export default function TechnicianSchedulePicker({ values, onChange, interval, technicians, job }) {
  const calendar = useApiQuery(`assignment-calendar:${interval.from}:${interval.to}:${values.technicianId}`,
    signal => api.request('/api/operations/calendar', { query: { from: interval.from, to: interval.to, ...(values.technicianId && { technicianId: Number(values.technicianId) }) }, signal }), !interval.error)
  const field = name => ({ value: values[name], onChange: event => onChange(name, event.target.value) })
  const events = [...(calendar.data?.installations ?? []).map(row => ({ ...row, module: 'MF-02' })),
    ...(calendar.data?.services ?? []).map(row => ({ ...row, module: 'MF-03' }))]
    .sort((a, b) => Date.parse(a.departureAt ?? a.scheduledAt) - Date.parse(b.departureAt ?? b.scheduledAt))
  return <section aria-label="Lịch kỹ thuật viên">
    <p>Giờ Việt Nam (UTC+7). Mặc định hoàn tất sau khi đến 2 giờ. Lịch trống tính cả thời gian đi lại và khoảng đệm 30 phút.</p>
    <label>Ngày giờ đi<input type="datetime-local" {...field('departureAt')} /></label>
    <label>Lịch hẹn<input type="datetime-local" required {...field('scheduledAt')} /></label>
    <label>Hoàn tất dự kiến<input type="datetime-local" {...field('scheduledEndAt')} /></label>
    <label>Ngày giờ về<input type="datetime-local" {...field('returnAt')} /></label>
    {interval.error && <p role="status">{interval.error}</p>}
    <ApiState loading={technicians.loading} error={technicians.error} reload={technicians.reload} />
    <label>Kỹ thuật viên<select required disabled={!!interval.error || technicians.loading || !!technicians.error} {...field('technicianId')}>
      <option value="">Chọn kỹ thuật viên trống lịch</option>{(technicians.data?.technicians ?? []).map(row => <option key={row.id} value={row.id}>{row.fullName}</option>)}
    </select></label>
    {!interval.error && !technicians.loading && !technicians.error && technicians.data?.technicians?.length === 0 && <p role="status">Không có kỹ thuật viên phù hợp còn trống lịch. Hãy chọn thời gian khác.</p>}
    <p>Chỉ hiển thị kỹ thuật viên đang hoạt động và trống lịch. Người đã từ chối công việc này sẽ không được phân công lại.</p>
    {!!job?.rejectedTechnicianIds?.length && <p>Đã từ chối công việc này: {job.rejectedTechnicianIds.map(id => `Kỹ thuật viên #${id}`).join(', ')}.</p>}
    {!interval.error && <details><summary>Lịch lắp đặt / dịch vụ trong khoảng thời gian này</summary>
      <ApiState loading={calendar.loading} error={calendar.error} reload={calendar.reload} />
      {!calendar.loading && !calendar.error && (events.length ? <ul>{events.map(row => <li key={`${row.module}:${row.id}`}>
        {row.module} công việc #{row.id} · Kỹ thuật viên #{row.technicianId} · {displayStatus(row.status)}<br />
        Ngày giờ đi: {displayTime(row.departureAt)} · Đến: {displayTime(row.scheduledAt)} · Hoàn tất: {displayTime(row.endAt)} · Về: {displayTime(row.returnAt)}
      </li>)}</ul> : <p>Chưa có lịch hẹn trong khoảng này. Hệ thống vẫn kiểm tra khoảng đệm đi lại.</p>)}
      <button type="button" onClick={() => { calendar.reload(); technicians.reload() }}>Cập nhật lịch và người còn trống</button>
    </details>}
  </section>
}
