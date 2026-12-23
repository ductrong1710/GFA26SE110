import { useEffect, useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { api } from '../../../shared/api'

const fields = [['schemaVersion', 'Phiên bản schema'], ['deviceCode', 'Mã thiết bị'], ['nodeId', 'Node ID'], ['farmId', 'Farm ID'], ['zoneId', 'Zone ID'],
  ['gatewaySsid', 'Wi-Fi Gateway'], ['gatewayBaseUrl', 'Địa chỉ Gateway'], ['gatewayPassword', 'Mật khẩu Wi-Fi'],
  ['deviceSecret', 'Device Secret'], ['provisioningSecret', 'Provisioning Secret']]
const secrets = new Set(['gatewayPassword', 'deviceSecret', 'provisioningSecret'])

export default function DeviceBootstrap({ nodeId, jobId, serialId, context, blockedReason, showMaintenance = true, embedded = false }) {
  const [open, setOpen] = useState(false)
  const path = jobId != null ? `/api/installation-jobs/${jobId}/field-work/sensor-gateways/${serialId}/bootstrap`
    : `/api/sensor-nodes/${nodeId}/bootstrap`
  return <><button type="button" className="app-ui-button" disabled={Boolean(blockedReason)} onClick={() => setOpen(true)}>Copy cấu hình ESP8266</button>
    {blockedReason && <p role="status">{blockedReason}</p>}
    {open && !blockedReason && <BootstrapDialog key={path} path={path} context={context} jobId={jobId} showMaintenance={showMaintenance} embedded={embedded} onClose={() => setOpen(false)} />}</>
}

function BootstrapDialog({ path, context, jobId, showMaintenance, embedded, onClose }) {
  const [data, setData] = useState(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [revealed, setRevealed] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    // Secrets stay in this mounted dialog only: no query cache, draft or storage.
    api.get(path, {}, controller.signal).then(value => {
      if (!controller.signal.aborted) setData(value)
    }).catch(e => { if (!controller.signal.aborted) setError(e.message) })
    return () => controller.abort()
  }, [path])
  async function copy() {
    try {
      await navigator.clipboard.writeText(JSON.stringify(data))
      setNotice('Đã sao chép. Kết nối Wi-Fi setup của ESP8266, mở 192.168.4.1 và dán vào Quick Setup.')
    } catch {
      setNotice('Không thể sao chép. Hãy mở SmartFarm bằng HTTPS và cho phép quyền clipboard, rồi thử lại.')
    }
  }
  const Container = embedded ? EmbeddedBootstrap : ManagementDialog
  return <Container title="Cấu hình ESP8266" onClose={onClose}>
    <div className="management-drawer-body">
    {context && <p>{context}</p>}
    <p>Cấu hình do Pi cung cấp cho thiết bị đã được cấp quyền. Sao chép không thay đổi credential.</p>
    <p>JSON chứa secret. Chỉ dán vào ESP8266 tương ứng và xóa clipboard sau khi thiết lập.</p>
    <ol><li>Với firmware hỗ trợ ghép không dây, giữ FLASH 5 giây sau khi board khởi động. Kết nối Wi-Fi setup của ESP8266.</li><li>Truy cập http://192.168.4.1.</li>
      <li>Mở Quick Setup.</li><li>Dán JSON cấu hình và kiểm tra Preview.</li>
      <li>Lưu cấu hình và thực hiện theo hướng dẫn của ESP8266.</li><li>Quay lại SmartFarm để kiểm thử kết nối.</li></ol>
    {jobId != null && showMaintenance && <p>Nếu Pi chưa publish hoặc bootstrap hết hạn, người vận hành Pi cần chạy:
      <code style={{ display: 'block', overflowWrap: 'anywhere' }}>python -m gateway.main --config /etc/pi-gateway/gateway.json publish-setup DEVICE_CODE --job-id {jobId}</code>
      Thay DEVICE_CODE bằng mã Node đã liên kết trong Cấu hình cảm biến; không dùng số serial kho.</p>}
    {error ? <p role="alert">{error}</p> : !data ? <p role="status">Đang lấy cấu hình từ Backend…</p> : <>
      <dl className="operations-details">{fields.map(([key, label]) => <div key={key}><dt>{label}</dt>
        <dd style={{ overflowWrap: 'anywhere' }}>{secrets.has(key) && !revealed ? '••••••••' : data[key]}</dd></div>)}</dl>
      <button type="button" className="app-ui-button" aria-pressed={revealed} onClick={() => setRevealed(!revealed)}>{revealed ? 'Ẩn secret' : 'Hiện secret'}</button>
      <button type="button" className="app-ui-button app-ui-button--primary" onClick={copy}>Sao chép JSON cấu hình</button>
    </>}
    <p role="status">{notice}</p>
    </div>
  </Container>
}

function EmbeddedBootstrap({ title, onClose, children }) {
  return <section aria-label={title}><h3>{title}</h3>{children}<button type="button" className="app-ui-button" onClick={onClose}>Đóng cấu hình</button></section>
}
