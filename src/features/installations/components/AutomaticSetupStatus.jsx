import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'

function GatewayStatus({ jobId, gateway, issue, revision, retry, pending }) {
  const path = '/api/installation-jobs/' + jobId + '/device-setup/' + gateway.serialId
  const { data, error } = useApiQuery(path + ':' + revision, signal => api.request(path, { signal }), true, 15000,
    { keepDataOnReload: true })
  const config = data?.configuration
  const applied = data?.checks?.find(check => check.code === 'configuration')
  const dynamic = data?.checks?.find(check => check.code === 'revision')
  const credential = data?.checks?.find(check => check.code === 'credential')
  const piKey = data?.checks?.find(check => check.code === 'piCredential')
  const linked = data?.checks?.some(check => check.code === 'identity' && check.status === 'SUCCESS')
  const ground = config?.configuration?.commissioningScope === 'GROUND_COMMISSIONING'
  const passed = !ground && applied?.status === 'SUCCESS' && config?.sensorGatewayAcknowledgedAt &&
    config.uavGatewayAcknowledgedAt && data?.checks?.some(check => check.code === 'installationTest' && check.status === 'SUCCESS')
  const problem = error?.message || data?.blockedReason || issue ||
    (applied?.status === 'ERROR' && 'ESP8266 báo lỗi cấu hình · ' + applied.message)
  const status = !data ? 'Đang kiểm tra cấu hình…' : !config ? 'Chưa tạo cấu hình từ đấu nối đã lưu.' :
    !config.uavGatewayAcknowledgedAt ? 'Chờ Raspberry Pi xác nhận đã nhận cấu hình.' :
    applied?.status !== 'SUCCESS' ? dynamic?.status === 'SUCCESS' ? 'Chờ ESP8266 áp dụng cấu hình.' :
      'Pi đã nhận cấu hình. Chờ thông tin firmware từ ESP8266.' :
    !config.sensorGatewayAcknowledgedAt ? 'ESP8266 đã áp dụng. Chờ xác nhận phiên bản cụm.' :
      ground ? 'Đã áp dụng cấu hình tại mặt đất.' : 'Đã áp dụng cấu hình. Xem kết quả đo tại mục Kiểm thử.'
  return <div className="automatic-setup-row">
    <div><strong>{gateway.serial}</strong>{config && ' · Cấu hình v' + config.version}
      <p>Đã xác nhận lắp đặt{linked && ' · Đã liên kết thiết bị'}</p>
      {passed ? <strong>Kiểm thử đạt</strong> : piKey || credential ? <strong>Đang chờ xác thực phần cứng</strong> :
        linked && applied?.status === 'WAITING' && !problem && <strong>Đang chờ nhận cấu hình</strong>}
      <p role="status">{problem || status}</p>
      {ground && <ul aria-label="Kiểm tra kết nối mặt đất">
        {data.checks?.filter(check => ['pi', 'capability', 'configuration', 'readings'].includes(check.code))
          .map(check => <li key={check.code}>{check.label} · {check.code === 'readings' ? check.message
            : check.status === 'SUCCESS' ? 'Đã xác nhận' : check.status === 'ERROR' ? 'Có lỗi' : 'Đang chờ'}</li>)}
      </ul>}
      {piKey?.message && <p>{piKey.message}</p>}
      {credential?.message && <p>{credential.message}</p>}
    </div>
    {(issue || (data && !config && !data.blockedReason)) &&
      <button type="button" className="app-ui-button" disabled={pending} onClick={retry}>Thử lại</button>}
  </div>
}

export default function AutomaticSetupStatus({ view, jobId, selectedZone, retry, pending, onTests }) {
  const wiring = view.draft?.wiring ?? view.wiring ?? []
  const piConfirmed = view.devices.some(d => d.deploymentRole === 'UAV_GATEWAY' &&
    d.equipmentScope === 'FARM' && d.lineId != null && d.positionConfirmed &&
    !view.faults?.some(fault => fault.serialId === d.serialId))
  const legacyFarm = view.canLinkFarm == null && !view.canConfigureFarm &&
    view.devices.some(d => d.equipmentScope === 'FARM' && d.lineId != null && !d.positionConfirmed)
  const gateways = view.devices.filter(device => device.deploymentRole === 'SENSOR_GATEWAY' &&
    device.positionConfirmed && (!selectedZone || String(device.zoneId) === selectedZone) &&
    wiring.some(row => row.gatewaySerialId === device.serialId))
  return <div className="automatic-setup">
    {legacyFarm ?
      <p role="status">Phiên bản Backend hiện tại chưa hỗ trợ liên kết UAV và Raspberry Pi từ kho. Cần cập nhật Backend để xác nhận cặp thiết bị.</p> :
      view.canLinkFarm && !view.farmLinked && !piConfirmed ?
      <p role="status">Xác nhận Raspberry Pi ở mục Thiết bị cấp nông trại bên dưới. Các đấu nối đã lưu sẽ được dùng lại.</p> :
      gateways.map(gateway => <GatewayStatus key={gateway.serialId} gateway={gateway} jobId={jobId}
      issue={view.setupIssues?.[gateway.serialId]} revision={view.revision} retry={retry} pending={pending} />)}
    {view.canLinkFarm && !view.farmLinked
      ? <>
        <p>Chưa ghép UAV. Thiết lập tại mặt đất không thay thế kiểm thử bay.</p>
        {piConfirmed && onTests && <button type="button" className="app-ui-button" onClick={onTests}>Mở kiểm thử IoT mặt đất</button>}
      </>
      : <button type="button" className="app-ui-button app-ui-button--primary" onClick={onTests}>Bay kiểm thử thiết bị →</button>}
  </div>
}
