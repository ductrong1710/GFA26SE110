import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { setupStatusTimeout } from '../constants/fieldWork.js'
import WirelessPairing from './WirelessPairing'
import DeviceBootstrap from '../../sensors/components/DeviceBootstrap'
import './AutomaticSetupStatus.css'

function GatewayStatus({ jobId, gateway, zoneName, issue, revision, retry, pending }) {
  const path = '/api/installation-jobs/' + jobId + '/device-setup/' + gateway.serialId
  const { data, error, reload } = useApiQuery(path + ':' + revision,
    signal => api.request(path, { signal, timeout: setupStatusTimeout }), true, 15000,
    { keepDataOnReload: true })
  // A failed refresh must not expose a previously authorized dialog or trigger a wiring write.
  if (error) return <div className="gateway-setup-card">
    <div><strong>{zoneName} · {gateway.serial}</strong>
      <p role="alert">Chưa tải được trạng thái thiết bị. {error.message}</p>
    </div>
    <button type="button" className="app-ui-button" onClick={reload}>Tải lại trạng thái</button>
  </div>
  const config = data?.configuration
  // The setup endpoint validates the ESP8266 profile. Only the dialog fetches credentials.
  const currentSetup = data?.jobId === jobId && data?.serialId === gateway.serialId
  const applied = data?.checks?.find(check => check.code === 'configuration')
  const dynamic = data?.checks?.find(check => check.code === 'revision')
  const credential = data?.checks?.find(check => check.code === 'credential')
  const managed = data?.checks?.find(check => check.code === 'piManagedEsp')
  const confirmed = managed ? managed.status === 'SUCCESS' : config?.sensorGatewayAcknowledgedAt
  const setupPending = data?.checks?.find(check => check.code === 'setupPending')
  const piKey = data?.checks?.find(check => check.code === 'piCredential')
  const transfer = data?.checks?.find(check => ['redeployment', 'wirelessTransfer'].includes(check.code))
  const linked = data?.checks?.some(check => check.code === 'identity' && check.status === 'SUCCESS')
  const ground = config?.configuration?.commissioningScope === 'GROUND_COMMISSIONING'
  const passed = currentSetup && !ground && !piKey && applied?.status === 'SUCCESS' && confirmed &&
    config?.uavGatewayAcknowledgedAt && data?.checks?.some(check => check.code === 'installationTest' && check.status === 'SUCCESS')
  const problem = data?.blockedReason || issue || setupPending?.message ||
    (applied?.status === 'ERROR' && 'ESP8266 báo lỗi cấu hình · ' + applied.message)
  const status = !data ? 'Đang kiểm tra cấu hình…' : !config ? 'Chưa tạo cấu hình từ đấu nối đã lưu.' :
    piKey ? 'Cần kết nối Raspberry Pi với máy chủ trước khi kiểm tra ESP8266.' :
    !config.uavGatewayAcknowledgedAt ? 'Chờ Raspberry Pi xác nhận đã nhận cấu hình.' :
    managed?.status === 'WAITING' && managed.message ? managed.message :
    applied?.status !== 'SUCCESS' ? dynamic?.status === 'SUCCESS' ? 'Chờ ESP8266 áp dụng cấu hình.' :
      'Pi đã nhận cấu hình. Chờ thông tin firmware từ ESP8266.' :
    !confirmed ? 'ESP8266 đã áp dụng. Chờ xác nhận phiên bản cụm.' :
      ground ? 'Đã áp dụng cấu hình tại mặt đất.' : 'Đã áp dụng cấu hình. Xem kết quả đo tại mục Kiểm thử.'
  const state = passed ? 'Kiểm thử đạt' : setupPending ? 'Cần kiểm tra đấu nối' : piKey || credential ? 'Đang chờ xác thực phần cứng' :
    linked && applied?.status === 'WAITING' && !problem ? 'Đang chờ nhận cấu hình' : null
  return <article className="gateway-setup-card">
    <header>
      <div><h4>{data?.zoneName || zoneName || 'Sensor Gateway'}</h4><code>{gateway.serial}</code></div>
      {state && <span className={passed ? 'is-passed' : 'is-waiting'}>{state}</span>}
    </header>
    <div className="gateway-setup-checks">
      <p className="gateway-setup-done">Đã xác nhận lắp đặt{linked && ' · Đã liên kết thiết bị'}</p>
      <p role="status">{problem || status}</p>
      {(piKey?.message || credential?.message) && <div className="gateway-setup-attention">
        <strong>Cần xử lý</strong>
        <ul>
          {piKey?.message && <li>{piKey.message}</li>}
          {credential?.message && <li>{credential.message}</li>}
        </ul>
      </div>}
      {currentSetup && transfer && <p role="status"><strong>{transfer.label}</strong> · {transfer.message}</p>}
      {currentSetup && <WirelessPairing view={data} path={path} />}
      {ground && <ul aria-label="Kiểm tra kết nối mặt đất">
        {data.checks?.filter(check => ['pi', 'capability', 'configuration', 'readings'].includes(check.code))
          .map(check => <li key={check.code}>{check.label} · {check.code === 'readings' ? check.message
            : check.status === 'SUCCESS' ? 'Đã xác nhận' : check.status === 'ERROR' ? 'Có lỗi' : 'Đang chờ'}</li>)}
      </ul>}
    </div>
    {currentSetup && data.canEdit && !transfer && <div className="gateway-setup-copy">
      <DeviceBootstrap key={config?.version} jobId={jobId} serialId={gateway.serialId} showMaintenance={false}
        context={`${data.farmName} · ${data.zoneName} · ${gateway.serial}`}
        blockedReason={data.bootstrapReady ? null : piKey
          ? 'Chờ cấp khóa và kết nối Raspberry Pi với máy chủ.'
          : 'Chưa có cấu hình ESP8266 còn hiệu lực từ Raspberry Pi.'} />
    </div>}
    {(issue || (data && !config && !data.blockedReason)) &&
      <button type="button" className="app-ui-button" disabled={pending} onClick={retry}>Thử lại</button>}
  </article>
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
      gateways.length > 0 && <section className="gateway-setup-panel">
        <h3>Kết nối Gateway cảm biến</h3>
        <p>Chỉ cần sao chép cấu hình khi cài đặt thủ công qua Quick Setup trên ESP8266.
          Nếu đã ghép nối không dây thành công hoặc chỉ xem dữ liệu giả lập, bạn có thể bỏ qua bước này.</p>
        <div className="gateway-setup-grid">
          {gateways.map(gateway => <GatewayStatus key={gateway.serialId} gateway={gateway} jobId={jobId}
            zoneName={view.zones?.find(zone => zone.id === gateway.zoneId)?.name}
            issue={view.setupIssues?.[gateway.serialId]} revision={view.revision} retry={retry} pending={pending} />)}
        </div>
      </section>}
    {view.canLinkFarm && !view.farmLinked
      ? <>
        <p>Chưa ghép UAV. Thiết lập tại mặt đất không thay thế kiểm thử bay.</p>
        {piConfirmed && onTests && <button type="button" className="app-ui-button" onClick={onTests}>Mở kiểm thử IoT mặt đất</button>}
      </>
      : <button type="button" className="app-ui-button app-ui-button--primary" onClick={onTests}>Bay kiểm thử thiết bị →</button>}
  </div>
}
