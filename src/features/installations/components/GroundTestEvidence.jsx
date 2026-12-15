import { StatusBadge } from '../../../shared/ui'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { measurementLabels } from '../api/installationHardware'
import { groundReason, isOpen, sensorLabels, sessionLabels } from '../constants/groundTests'

const sensorName = { SOIL_MOISTURE: 'Độ ẩm đất', SOIL_MOISTURE_ANALOG: 'Độ ẩm đất' }
const measurement = { temperature: 'air_temperature', humidity: 'air_humidity' }

function Reading({ channel }) {
  const code = channel.measurementCode.toLowerCase()
  const label = measurementLabels[measurement[code] ?? code] ?? channel.measurementCode
  const value = channel.qualityStatus === 'VALID' && channel.value != null
    ? channel.value.toLocaleString('vi-VN', { maximumFractionDigits: 12 })
    : channel.qualityStatus === 'SENSOR_ERROR' ? 'Lỗi cảm biến' : 'Chưa có mẫu'
  return <li>{label} ({channel.channelCode}) <strong>{value}</strong></li>
}

export function Connections({ scope, blockers, view }) {
  // Readiness is aggregate. A blocker for one board must not be attributed to every board.
  const waiting = code => blockers.includes(code)
  return <>
    <div className="ground-checks">
      <div><strong>Raspberry Pi #{scope.gatewayId}</strong>
        <span>{waiting('PI_HEARTBEAT_REQUIRED') ? 'Chờ tín hiệu' : 'Đã nhận tín hiệu'} · {waiting('PI_CLUSTER_ACK_REQUIRED')
          ? 'Chờ xác nhận cấu hình' : 'Đã nhận cấu hình'}</span></div>
      <div><strong>ESP8266 · {scope.targets.length} bộ thu</strong>
        <span>{waiting('CAPABILITY_STALE') ? 'Chờ thông tin phần cứng' : 'Đã báo phần cứng'} · {waiting('FIRMWARE_APPLIED_REQUIRED')
          ? 'Chờ áp dụng cấu hình' : 'Đã áp dụng cấu hình'}</span></div>
    </div>
    {scope.targets.map(t => <p className="app-ui-description" key={t.registrationId}>
      {view.zones.find(z => z.id === t.zoneId)?.name ?? 'Khu vực #' + t.zoneId} · {t.deviceCode}
      {' · Phần mềm nhúng '}{t.firmwareVersion} · Cụm v{t.clusterVersion} · Cảm biến v{t.sensorVersion}
    </p>)}
  </>
}

export function GroundTestEvidence({ session, view }) {
  const { evaluation, state, receiptKeys, scope } = session
  const results = evaluation?.sensors ?? []
  const received = results.filter(sensor => sensor.sampleKey && receiptKeys.includes(sensor.sampleKey)).length
  const open = isOpen(session)
  const reason = session.reason ?? (!session.current && state === 'VERIFIED' ? session.blockers[0] : null)
  return <>
    <div className="ground-summary" role="status">
      <StatusBadge status={state === 'VERIFIED' ? 'SUCCESS' : state} label={sessionLabels[state]} />
      <span>{session.startedAt ? 'Bắt đầu ' + time(session.startedAt) : 'Tạo lúc ' + time(session.createdAt)}</span>
      {open && <span>Hết hạn {time(session.expiresAt)}</span>}
      {session.closedAt && <span>Kết thúc {time(session.closedAt)}</span>}
    </div>
    {state === 'VERIFIED' && !session.current && <p>Kết quả lịch sử · Phạm vi không còn hiệu lực.</p>}
    {reason && <p>{groundReason(reason)}</p>}
    {open && session.current && <Connections scope={scope} blockers={session.blockers} view={view} />}
    {open && session.blockers.map(code => <p key={code}>{groundReason(code)}</p>)}
    <div className="ground-summary">
      {results.length > 0 && <span>Có mẫu {received}/{results.length} cảm biến</span>}
      <span>{receiptKeys.length} bản ghi đã nhận · {session.sealedAt ? 'Đã chốt đồng bộ' : open ? 'Chưa chốt đồng bộ' : 'Đã dừng đồng bộ'}</span>
      {evaluation?.finalized && <strong>{evaluation.passed} đạt · {evaluation.failed} chưa đạt</strong>}
    </div>
    {scope.targets.map(target => {
      const zone = view.zones.find(z => z.id === target.zoneId)
      return <div key={target.registrationId} className="ground-node">
        <h3>{zone?.name ?? 'Khu vực #' + target.zoneId} · {target.deviceCode}</h3>
        {!open && <p className="app-ui-description">Phần mềm nhúng {target.firmwareVersion} · Cụm v{target.clusterVersion} · Cảm biến v{target.sensorVersion}</p>}
        {results.filter(row => row.registrationId === target.registrationId).map(row =>
          <article key={row.serialId} aria-label={row.serial}>
            <div><strong>{row.serial}</strong> · {sensorName[row.driverCode] ?? row.driverCode}
              <p className="app-ui-description">{row.measuredAt != null
                ? 'Đo lúc ' + time(new Date(row.measuredAt * 1000).toISOString()) : 'Chưa nhận mẫu'}</p>
            </div>
            <ul>{row.channels.map(channel => <Reading key={channel.channelId} channel={channel} />)}</ul>
            <StatusBadge status={row.status === 'PASSED' ? 'SUCCESS' : ['MISSING_CHANNELS', 'INVALID_DATA'].includes(row.status) ? 'ERROR' : row.status} label={sensorLabels[row.status]} />
          </article>)}
      </div>
    })}
    {!evaluation && <p>Chưa có kết quả đánh giá. Kiểm tra lại trạng thái phiên trên máy chủ.</p>}
  </>
}
