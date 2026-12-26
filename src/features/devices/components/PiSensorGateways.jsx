import { api } from '../../../shared/api'
import ApiState from '../../../shared/components/ApiState'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { StatusBadge } from '../../../shared/ui'
import { displayTime } from '../../../shared/utils/display'
import '../styles/pi-sensor-gateways.css'

const labels = { ONLINE: 'Trực tuyến', OFFLINE: 'Ngoại tuyến', REVOKED: 'Đã thu hồi' }
const time = at => at ? displayTime(at) : 'Chưa ghi nhận'

function EspCard({ link }) {
  return <article className="pi-esp-card">
    <header><h3>{link.sensorGatewayCode}</h3>
      <StatusBadge status={link.status} label={labels[link.status] ?? 'Chưa có báo cáo'} />
    </header>
    <p>{link.sensorGatewayName && link.sensorGatewayName + ' · '}{link.farmName} · {link.zoneName}</p>
    <dl>
      <div><dt>Số sê-ri</dt><dd>{link.serialNumber || 'Chưa ghi nhận'}</dd></div>
      <div><dt>Mã nút cảm biến</dt><dd>{link.sensorNodeCode}</dd></div>
      <div><dt>Chip ID</dt><dd>{link.chipId || 'Chưa có báo cáo'}</dd></div>
      <div><dt>Firmware</dt><dd>{link.firmwareVersion || 'Chưa có báo cáo'}</dd></div>
      <div><dt>Đăng ký với Pi</dt><dd>{time(link.registeredAt)}</dd></div>
      {link.revokedAt && <div><dt>Thu hồi</dt><dd>{time(link.revokedAt)}</dd></div>}
      <div><dt>Liên lạc gần nhất với Pi</dt><dd>{time(link.lastSeenAt)}</dd></div>
      <div><dt>Máy chủ nhận số đo vận hành</dt><dd>{time(link.lastDataAt)}</dd></div>
      <div><dt>Máy chủ nhận mẫu kiểm thử mặt đất</dt><dd>{time(link.lastGroundTestAt)}</dd></div>
    </dl>
    {link.sensors.length ? <details>
      <summary>Cảm biến đã cấu hình ({link.sensors.length})</summary>
      <ul>{link.sensors.map(sensor => <li key={sensor.serial}>
        <strong>{sensor.driver} · {sensor.pin}</strong> · {sensor.serial}
      </li>)}</ul>
    </details> : <p>Chưa có thông tin cấu hình cảm biến.</p>}
  </article>
}

export default function PiSensorGateways({ gatewayId, history }) {
  const path = '/api/gateways/' + gatewayId + '/sensor-gateways/esp8266'
  const { data, loading, error, reload } = useApiQuery(path + ':' + history,
    signal => api.get(path, history ? { history: true } : {}, signal), true, history ? 0 : 30000)
  if (!data || error) return <ApiState loading={loading} error={error} reload={reload} />
  const links = data.filter(link => link.uavGatewayId === gatewayId && Boolean(link.revokedAt) === history)
  return <section className="pi-esp-list">
    <header><strong>{history ? 'Lượt thu hồi' : 'ESP8266 đã ghép'} ({links.length})</strong>
      <button type="button" className="app-ui-button" onClick={reload}>Tải lại</button>
    </header>
    {!history && links.length > 0 && <p>Danh sách theo đăng ký trên hệ thống. Trực tuyến khi Pi ghi nhận liên lạc trong 90 giây gần nhất.</p>}
    {!links.length && <p>{history ? 'Chưa có lượt thu hồi ESP8266.' : 'Chưa ghi nhận ESP8266 đã ghép với Pi này.'}</p>}
    {links.map(link => <EspCard key={link.id} link={link} />)}
  </section>
}
