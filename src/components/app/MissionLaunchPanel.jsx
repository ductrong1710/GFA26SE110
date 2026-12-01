import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayTime } from '../../utils/display'
import { SectionCard } from './ui'

const labels = {
  WAITING_FOR_GATEWAY: "Chờ bộ thu tải kế hoạch và báo sẵn sàng.",
  AWAITING_CONFIRMATION: "Bộ thu đã sẵn sàng. Kiểm tra thiết bị bay và khu vực bay trước khi khởi hành.",
  WAITING_FOR_TIME: "Đã xác nhận. Bộ thu sẽ chuẩn bị vào giờ đã lên lịch.",
  READY_TO_START: "Đã xác nhận và đến giờ. Chờ bộ thu nhận lệnh.",
  CONSUMED: "Bộ thu đã nhận lệnh. Cần kiểm tra dữ liệu thực tế để xác nhận thiết bị đã cất cánh.",
  MISSED: "Đã quá thời gian khởi hành. Hãy tạo nhiệm vụ mới hoặc đổi lịch.",
  TERMINAL: "Nhiệm vụ đã đóng. Hệ thống không gửi lệnh khởi hành.",
  UNAVAILABLE: "Trạng thái nhiệm vụ hiện tại chưa cho phép khởi hành.",
}

export default function MissionLaunchPanel({ missionId, planRevision, canManage }) {
  const query = useApiQuery(`mission-launch:${missionId}`, signal => api.get(`/api/missions/${missionId}/launch`, {}, signal), true, 5000)
  const [aircraft, setAircraft] = useState(false)
  const [area, setArea] = useState(false)
  const [confirmedVersion, setConfirmedVersion] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const launch = query.data
  const version = launch ? `${launch.planRevision}:${launch.session}` : ''
  const sameVersion = confirmedVersion === version
  const changeCheck = (kind, checked) => {
    if (!sameVersion) { setAircraft(false); setArea(false); setConfirmedVersion(version) }
    if (kind === 'aircraft') setAircraft(checked)
    else setArea(checked)
  }
  const confirm = async event => {
    event.preventDefault()
    if (!sameVersion || !aircraft || !area || planRevision !== launch.planRevision) return
    setPending(true); setError('')
    try {
      const updated = await api.post(`/api/missions/${missionId}/launch/approve`, { confirmAircraftReady: aircraft, confirmAreaClear: area, planRevision: launch.planRevision, session: launch.session })
      query.replaceData(updated)
      setAircraft(false); setArea(false)
    } catch (cause) { setError(cause.message) }
    finally { setPending(false) }
  }
  return <SectionCard title="Khởi hành theo lịch">
    <p role="status">{launch ? labels[launch.state] ?? launch.state : "Đang kiểm tra sẵn sàng khởi hành…"}</p>
    {launch && <p>Lịch dự kiến: {displayTime(launch.scheduledStartAt)} · Hạn bắt đầu: {displayTime(launch.expiresAt)}</p>}
    <p>Giữ máy tính kết nối Internet. Xác nhận trong 10 phút trước giờ khởi hành. Bộ thu sẽ tự chuyển kết nối sang Tello sau khi nhận lệnh.</p>
    <p>Khi kết nối Tello, bộ thu không thể nhận lệnh dừng ngay từ trang web. Luôn quan sát thiết bị bay và sẵn sàng dùng điều khiển hạ cánh tại chỗ.</p>
    {(query.error || error) && <p role="alert">{error || query.error.message}</p>}
    {launch && planRevision !== launch.planRevision && <p role="status">Kế hoạch đã đổi. Chờ tuyến cập nhật trước khi xác nhận.</p>}
    {canManage && planRevision === launch?.planRevision && launch?.state === 'AWAITING_CONFIRMATION' && <form className="monitor-report-form" onSubmit={confirm}>
      <label><input type="checkbox" checked={sameVersion && aircraft} onChange={e => changeCheck('aircraft', e.target.checked)} /> Thiết bị bay đã bật, đang trên mặt đất và sẵn sàng bay</label>
      <label><input type="checkbox" checked={sameVersion && area} onChange={e => changeCheck('area', e.target.checked)} /> Khu vực bay thông thoáng và tôi sẽ giám sát chuyến bay</label>
      <button className="app-ui-button app-ui-button--primary" type="submit" disabled={pending || !!query.error || !sameVersion || !aircraft || !area}>Xác nhận chuyến bay theo lịch</button>
    </form>}
  </SectionCard>
}
