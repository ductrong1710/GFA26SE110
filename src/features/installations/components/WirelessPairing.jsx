import { useCallback, useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { setupStatusTimeout } from '../constants/fieldWork.js'

const messages = {
  SCANNING: 'Chờ Pi tìm ESP8266 mới trên kênh 6. Giữ board gần Pi. Nếu chờ quá 30 giây, kiểm tra dịch vụ ghép nối trên Pi hoặc hủy để dùng Quick Setup.',
  FOUND: 'Chọn đúng board theo mã Chip ID. Nếu chưa phân biệt được, chỉ cấp nguồn một board mới.',
  CONNECTING: 'Pi đang kết nối với board. Chưa nhấn FLASH.',
  COMPARE: 'Đếm 7 nhóm nháy đèn trên ESP8266, bắt đầu sau khoảng nghỉ dài. Nếu khác, hãy hủy.',
  BUTTON: 'Chờ đèn nháy hết một lượt. Nhấn và thả nút FLASH trên đúng ESP8266 trong khoảng một giây. Không nhấn RST.',
  DELIVER: 'Pi đang chuyển cấu hình. Giữ nguồn cho ESP8266.',
  SAVED: 'ESP8266 đã lưu cấu hình. Chờ board khởi động lại và kiểm tra đăng ký, firmware cùng kết quả đo.',
}
const failures = {
  BUSY: 'Pi đang có nhiệm vụ hoặc phiên kiểm thử. Chờ phiên kết thúc trước khi ghép nối.',
  NO_BOARD: 'Chưa tìm thấy board mới. Kiểm tra nguồn và firmware hỗ trợ ghép nối không dây.',
  RADIO: 'Pi chưa mở được kết nối. Kiểm tra dịch vụ ghép nối, kênh 6 và mạng 192.168.8.0/24.',
  REGISTERED: 'Thiết bị đã đăng ký. Hãy kiểm tra thiết lập hiện tại hoặc quy trình tái cấp phát.',
  EXPIRED: 'Phiên đã hết hạn. Kiểm tra trạng thái thiết bị trước khi thử lại.',
  UNKNOWN_SAVE: 'Chưa xác định được board đã lưu hay chưa. Kiểm tra đăng ký trên Pi trước khi thao tác tiếp.',
  TRANSFER: 'Chưa xác minh được ESP8266 đã thu hồi. Kiểm tra đúng sê-ri, hồ sơ cũ và chế độ chuyển Pi.',
  SCOPE: 'Phân công hoặc cấu hình đã thay đổi. Hãy tải lại công việc.',
}

export default function WirelessPairing({ view, path }) {
  const config = view.configuration
  if (!view.canEdit || !config?.configuration?.setupSensors?.length || config.sensorGatewayAcknowledgedAt || config.requiresReview ||
    view.checks?.some(c => ['redeployment', 'piCredential'].includes(c.code) ||
      (c.code === 'capability' && c.updatedAt) || (c.code === 'configuration' && c.status === 'SUCCESS'))) return null
  const transfer = view.checks?.find(c => c.code === 'wirelessTransfer')
  if (transfer && transfer.status !== 'WAITING') return null
  return <Session key={path + ':' + config.version + ':' + !!transfer} path={path} transfer={!!transfer} />
}

function Session({ path, transfer }) {
  const [session, setSession] = useState(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const request = useRef(null)
  const status = session?.status
  const active = !!session && !['SAVED', 'FAILED', 'CANCELLED'].includes(status)

  const send = useCallback(async (action, chip = session?.chip) => {
    request.current?.abort()
    const controller = new AbortController()
    request.current = controller
    setBusy(true)
    setError('')
    try {
      const next = await api.request(path + '/wireless', {
        method: 'POST', toast: false, retry: false, timeout: setupStatusTimeout, signal: controller.signal,
        body: action === 'start' ? { action } : { action, sessionId: session.sessionId, chip, ...(action === 'confirm' && { pattern: session.pattern }) },
      })
      if (!controller.signal.aborted) setSession(next)
    } catch (failure) {
      if (!controller.signal.aborted) {
        setSession(null)
        setError(failure.message || 'Không thể kiểm tra phiên ghép nối. Hãy tải lại.')
      }
    } finally {
      if (!controller.signal.aborted) setBusy(false)
    }
  }, [path, session])

  useEffect(() => () => request.current?.abort(), [])
  useEffect(() => {
    if (!active || busy) return
    const timer = setTimeout(() => send('status'), 3000)
    return () => clearTimeout(timer)
  }, [active, busy, send])

  const message = transfer && status === 'SCANNING'
    ? 'Pi đang tìm ESP8266 đã thu hồi trên kênh 6. Giữ thiết bị gần Pi.'
    : transfer && status === 'FOUND' ? 'Chọn đúng mã chip của ESP8266 đã thu hồi.' : messages[status]
  const failed = transfer && session?.error === 'NO_BOARD'
    ? 'Chưa tìm thấy ESP8266. Giữ FLASH khoảng 3 giây rồi thả sau khi thiết bị khởi động.'
    : failures[session?.error] || (transfer ? 'Chưa hoàn tất chuyển Pi. Kiểm tra kết nối và hồ sơ thiết bị.'
      : 'Ghép nối thất bại. Kiểm tra board, sau đó khởi động lại board chưa cấu hình.')

  return <section aria-label="Ghép nối ESP8266" className="automatic-setup-row wireless-pairing">
    <div>
      {error && <p role="alert">{error}</p>}
      {status === 'FAILED' && <p role="alert">{failed}</p>}
      {message && <p role="status">{message}</p>}
      {active && session.chip && <strong>ESP8266 {session.chip}</strong>}
      {status === 'FOUND' && session.candidates.map(code => <button key={code} type="button" className="app-ui-button"
        disabled={busy} onClick={() => send('select', code)}>Chọn ESP8266 {code}</button>)}
      {status === 'COMPARE' && <>
        <p><strong>{session.pattern.split('').join(' · ')}</strong></p>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy}
          onClick={() => send('confirm')}>Đèn nháy đúng</button>
      </>}
      {!active && status !== 'SAVED' && <button type="button" className="app-ui-button app-ui-button--primary"
        disabled={busy} onClick={() => send('start')}>
        {transfer ? 'Ghép ESP8266 với Pi mới' : 'Ghép nối ESP8266 không dây'}
      </button>}
    </div>
    {active && status !== 'DELIVER' && <button type="button" className="app-ui-button" disabled={busy}
      onClick={() => send('cancel')}>Hủy ghép nối</button>}
  </section>
}
