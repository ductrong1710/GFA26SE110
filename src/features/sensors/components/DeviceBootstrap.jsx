import { useEffect, useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { api } from '../../../shared/api'

const fields = [['deviceCode', 'Mã thiết bị'], ['nodeId', 'Node ID'], ['farmId', 'Farm ID'], ['zoneId', 'Zone ID'],
  ['gatewaySsid', 'Wi-Fi Gateway'], ['gatewayBaseUrl', 'Địa chỉ Gateway'], ['gatewayPassword', 'Mật khẩu Wi-Fi'],
  ['deviceSecret', 'Device Secret'], ['provisioningSecret', 'Provisioning Secret']]
const secrets = new Set(['gatewayPassword', 'deviceSecret', 'provisioningSecret'])

export default function DeviceBootstrap({ nodeId }) {
  const [open, setOpen] = useState(false)
  return <><button type="button" className="app-ui-button" onClick={() => setOpen(true)}>Copy cấu hình ESP8266</button>
    {open && <BootstrapDialog key={nodeId} nodeId={nodeId} onClose={() => setOpen(false)} />}</>
}

function BootstrapDialog({ nodeId, onClose }) {
  const [data, setData] = useState(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [revealed, setRevealed] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    // Secrets stay in this mounted dialog only: no query cache, draft or storage.
    api.get(`/api/sensor-nodes/${nodeId}/bootstrap`, {}, controller.signal).then(value => {
      if (!controller.signal.aborted) setData(value)
    }).catch(e => { if (!controller.signal.aborted) setError(e.message) })
    return () => controller.abort()
  }, [nodeId])
  async function copy() {
    try {
      await navigator.clipboard.writeText(JSON.stringify(data))
      setNotice('Đã sao chép. Kết nối Wi-Fi setup của ESP8266, mở 192.168.4.1 và dán vào Quick Setup.')
    } catch {
      setNotice('Không thể sao chép. Hãy mở SmartFarm bằng HTTPS và cho phép quyền clipboard, rồi thử lại.')
    }
  }
  return <ManagementDialog title="Cấu hình ESP8266" onClose={onClose}>
    <div className="management-drawer-body">
    <p>Cấu hình do Pi cung cấp cho thiết bị đã được cấp quyền. Sao chép không thay đổi credential.</p>
    <p>JSON chứa secret. Chỉ dán vào ESP8266 tương ứng và xóa clipboard sau khi thiết lập.</p>
    {error ? <p role="alert">{error}</p> : !data ? <p role="status">Đang lấy cấu hình từ Backend…</p> : <>
      <dl className="operations-details">{fields.map(([key, label]) => <div key={key}><dt>{label}</dt>
        <dd style={{ overflowWrap: 'anywhere' }}>{secrets.has(key) && !revealed ? '••••••••' : data[key]}</dd></div>)}</dl>
      <button type="button" className="app-ui-button" aria-pressed={revealed} onClick={() => setRevealed(!revealed)}>{revealed ? 'Ẩn secret' : 'Hiện secret'}</button>
      <button type="button" className="app-ui-button app-ui-button--primary" onClick={copy}>Sao chép JSON cấu hình</button>
    </>}
    <p role="status">{notice}</p>
    </div>
  </ManagementDialog>
}
