import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayTime } from '../../../shared/utils/display'
import { SectionCard } from '../../../shared/ui'

const labels = {
  WAITING_FOR_GATEWAY: 'Đang chờ bộ thu tải kế hoạch và báo sẵn sàng.',
  AWAITING_CONFIRMATION: 'Bộ thu đã sẵn sàng. Xác nhận thiết bị và khu vực bay trước khi khởi hành.',
  WAITING_FOR_TIME: 'Đã xác nhận. Bộ thu sẽ bắt đầu chuẩn bị vào giờ đã định.',
  READY_TO_START: 'Đã xác nhận và đã đến giờ. Đang chờ bộ thu tiếp nhận.',
  CONSUMED: 'Bộ thu đã tiếp nhận yêu cầu khởi hành. Kiểm tra dữ liệu bay để xác nhận đã cất cánh.',
  MISSED: 'Đã quá thời gian khởi hành. Hãy tạo nhiệm vụ mới hoặc đổi lịch nhiệm vụ này.',
  TERMINAL: 'Nhiệm vụ đã đóng. Yêu cầu khởi hành sẽ không được gửi.',
  UNAVAILABLE: 'Trạng thái hiện tại chưa cho phép khởi hành.',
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
  return <SectionCard title="Xác nhận khởi hành theo lịch">
    <p role="status">{launch ? labels[launch.state] ?? launch.state : 'Đang kiểm tra điều kiện khởi hành…'}</p>
    {launch && <p>Lịch bay: {displayTime(launch.scheduledStartAt)} · Hạn khởi hành: {displayTime(launch.expiresAt)}</p>}
    <p>Giữ máy tính kết nối Internet. Xác nhận trong vòng 10 phút trước giờ khởi hành.</p>
    <p>Nếu dùng trạm mặt đất Raspberry Pi, duy trì một kết nối Wi-Fi với Tello và một điểm truy cập riêng cho ESP32 GPS và cảm biến ESP8266. Chế độ trực tuyến cần kết nối Internet riêng. Giữ nguyên các kết nối trong suốt chuyến bay.</p>
    <p>Khi chỉ có hai kết nối Wi-Fi và mất Internet, hệ thống vẫn có thể lưu dữ liệu GPS và cảm biến tại chỗ. Chỉ khởi hành khi máy chủ đã phê duyệt và xác nhận. Dữ liệu đang chờ sẽ đồng bộ khi có Internet trở lại.</p>
    <p>Bộ thu đời cũ chỉ có một kết nối Wi-Fi có thể chuyển sang mạng Tello sau khi xác nhận khởi hành. Hãy làm theo cấu hình mạng của bộ thu đang dùng.</p>
    <p>Luôn giữ thiết bị bay trong tầm nhìn và sẵn sàng dùng bộ điều khiển tại chỗ để hạ cánh khẩn cấp.</p>
    {(query.error || error) && <p role="alert">{error || query.error.message}</p>}
    {launch && planRevision !== launch.planRevision && <p role="status">Kế hoạch bay đã thay đổi. Vui lòng đợi tải đường bay mới trước khi xác nhận.</p>}
    {canManage && planRevision === launch?.planRevision && launch?.state === 'AWAITING_CONFIRMATION' && <form className="monitor-report-form" onSubmit={confirm}>
      <label><input type="checkbox" checked={sameVersion && aircraft} onChange={e => changeCheck('aircraft', e.target.checked)} /> Thiết bị bay đã bật, đang ở mặt đất và sẵn sàng cất cánh</label>
      <label><input type="checkbox" checked={sameVersion && area} onChange={e => changeCheck('area', e.target.checked)} /> Khu vực bay thông thoáng và tôi sẽ giám sát chuyến bay</label>
      <button className="app-ui-button app-ui-button--primary" type="submit" disabled={pending || !!query.error || !sameVersion || !aircraft || !area}>Xác nhận chuyến bay theo lịch</button>
    </form>}
  </SectionCard>
}
