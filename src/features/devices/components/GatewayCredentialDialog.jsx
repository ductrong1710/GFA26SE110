import { useCallback, useEffect, useRef, useState } from 'react'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { displayTime } from '../../../shared/utils/display'
import { session } from '../../../shared/api/session'
import { createGatewayCredential, getGatewayCredentialStatus, revokeGatewayCredential, rotateGatewayCredential } from '../api/gatewayCredentials'
import ManagementDialog from '../../../shared/components/ManagementDialog'

export default function GatewayCredentialDialog({ gateway, onClose }) {
  const { can, user, activeRole } = useAuth()
  if (!user || !can(PERMISSIONS.DEVICES_MANAGE)) return null
  return <CredentialContent key={`${user.id}:${activeRole}:${session.identity()}:${gateway.id}`} gateway={gateway} onClose={onClose} />
}

function CredentialContent({ gateway, onClose }) {
  const [status, setStatus] = useState(null)
  const [secret, setSecret] = useState(null)
  const [pending, setPending] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [confirmation, setConfirmation] = useState(null)
  const lifetime = useRef(null)
  const busy = useRef(false)

  const load = useCallback((signal) =>
    getGatewayCredentialStatus(gateway.id, signal).then(metadata => {
      if (!signal.aborted) setStatus(metadata)
    }).catch(() => {
      if (!signal.aborted) setError('Không thể tải trạng thái khóa truy cập. Vui lòng thử lại.')
    }).finally(() => { if (!signal.aborted) setPending(false) }), [gateway.id])

  useEffect(() => {
    const controller = new AbortController()
    lifetime.current = controller
    load(controller.signal)
    // Closing unmounts all secret state; ignore even a response that raced abort.
    return () => controller.abort()
  }, [load])

  const close = () => {
    lifetime.current?.abort()
    setSecret(null)
    onClose()
  }
  async function mutate(action) {
    const signal = lifetime.current?.signal
    if (!signal || signal.aborted || busy.current || !status) return
    busy.current = true
    setPending(true); setError(''); setNotice(''); setConfirmation(null)
    try {
      if (action === 'revoke') {
        await revokeGatewayCredential(gateway.id, signal)
        if (signal.aborted) return
        setSecret(null)
        // Unknown metadata must be reloaded before another mutation is offered.
        setStatus(null)
        setNotice('Đã thu hồi khóa truy cập. Khóa API cũ đã mất hiệu lực.')
        await load(signal)
      } else {
        const created = await (action === 'rotate' ? rotateGatewayCredential : createGatewayCredential)(gateway.id, signal)
        if (signal.aborted) return
        setSecret({ apiKey: created.apiKey, gatewayCode: created.gatewayCode })
      }
    } catch (failure) {
      if (!signal.aborted) {
        // Do not render arbitrary response text in a credential surface.
        setError(failure.status === 403 ? 'Bạn không còn quyền quản lý khóa truy cập này.'
          : failure.status === 409 || failure.status === 422 ? 'Bộ thu hoặc khóa truy cập đã thay đổi. Đóng rồi mở lại hộp thoại để xem trạng thái mới nhất.'
            : 'Chưa xác nhận được kết quả yêu cầu. Hãy đóng rồi mở lại hộp thoại để kiểm tra trước khi thử lại. Nếu khóa đã được tạo mà chưa nhận được, hãy cấp lại khóa.')
        setStatus(null)
      }
    } finally { busy.current = false; if (!signal.aborted) setPending(false) }
  }
  async function copy(value, label) {
    const signal = lifetime.current?.signal
    if (!signal || signal.aborted) return
    try {
      await navigator.clipboard.writeText(value)
      if (!signal.aborted) { setNotice(`Đã sao chép ${label}.`); setError('') }
    } catch {
      if (!signal.aborted) setError('Không thể sao chép tự động. Hãy chọn và sao chép giá trị trước khi đóng hộp thoại.')
    }
  }
  const active = status?.isActive
  const hasUnrevokedCredential = status?.hasCredential && !status.revokedAt
  return <ManagementDialog title="Khóa truy cập bộ thu dữ liệu" onClose={close}>
    <div className="management-form">
      <p>Bộ thu dữ liệu: <strong>{gateway.code}</strong></p>
      <>
        {pending && <p role="status">{status ? 'Đang cập nhật khóa truy cập…' : 'Đang tải trạng thái khóa truy cập…'}</p>}
        {secret ? <>
          <p className="management-error">Hãy sao chép khóa API ngay. Khóa chỉ hiển thị một lần.</p>
          <label>Mã bộ thu<input readOnly value={secret.gatewayCode} autoComplete="off" spellCheck={false} /></label>
          <label>Khóa API<textarea readOnly value={secret.apiKey} autoComplete="off" spellCheck={false} rows={3} /></label>
          <div className="management-row-actions">
            <button className="app-ui-button" onClick={() => copy(secret.gatewayCode, 'mã bộ thu')}>Sao chép mã bộ thu</button>
            <button className="app-ui-button" onClick={() => copy(secret.apiKey, 'khóa API')}>Sao chép khóa API</button>
            <button className="app-ui-button" onClick={() => copy(`GATEWAY_CODE=${secret.gatewayCode}\nAPI_KEY=${secret.apiKey}`, 'cấu hình ESP32')}>Sao chép cấu hình ESP32</button>
          </div>
        </> : status && <>
          {!status.hasCredential ? <p>Bộ thu này chưa có khóa API.</p> : <dl className="management-detail-grid">
            <div><dt>Trạng thái</dt><dd>{active ? 'Đang hoạt động' : status.revokedAt ? 'Đã thu hồi' : 'Ngừng hoạt động'}</dd></div>
            <div><dt>Ngày tạo</dt><dd>{displayTime(status.createdAt)}</dd></div>
            <div><dt>Lần dùng gần nhất</dt><dd>{status.lastUsedAt ? displayTime(status.lastUsedAt) : 'Chưa sử dụng'}</dd></div>
            <div><dt>Tiền tố khóa</dt><dd>{status.keyPrefix || 'Không có dữ liệu'}</dd></div>
            {status.revokedAt && <div><dt>Thời điểm thu hồi</dt><dd>{displayTime(status.revokedAt)}</dd></div>}
          </dl>}
          {!gateway.isActive && <p className="management-note">Kích hoạt bộ thu trước khi tạo hoặc cấp lại khóa để thiết bị có thể xác thực.</p>}
          {confirmation ? <>
            <p className="management-note">{confirmation === 'rotate' ? 'Cấp lại khóa sẽ làm khóa API hiện tại mất hiệu lực ngay. Hãy cập nhật khóa mới trên ESP32.' : 'Sau khi thu hồi, khóa API này sẽ mất hiệu lực xác thực ngay.'}</p>
            <div className="management-row-actions"><button className="app-ui-button" disabled={pending} onClick={() => setConfirmation(null)}>Hủy</button><button className="app-ui-button app-ui-button--primary" disabled={pending} onClick={() => mutate(confirmation)}>Xác nhận {confirmation === 'rotate' ? 'Cấp lại' : 'Thu hồi'}</button></div>
          </> : <div className="management-row-actions">
            {hasUnrevokedCredential ? <>
              <button className="app-ui-button" disabled={pending || !gateway.isActive || !active} onClick={() => setConfirmation('rotate')}>Cấp lại khóa truy cập</button>
              <button className="app-ui-button" disabled={pending} onClick={() => setConfirmation('revoke')}>Thu hồi khóa truy cập</button>
            </> : <button className="app-ui-button app-ui-button--primary" disabled={pending || !gateway.isActive} onClick={() => mutate('create')}>Tạo khóa truy cập</button>}
          </div>}
        </>}
        {error && <p className="management-error" role="alert">{error}</p>}
        {!status && !pending && !secret && <button className="app-ui-button" onClick={() => { setPending(true); setError(''); load(lifetime.current.signal) }}>Thử lại</button>}
        {notice && <p className="management-success" role="status">{notice}</p>}
        <section aria-label="Cấu hình trên ESP32"><p className="management-note">Dùng các giá trị này để cấu hình bộ thu ESP32.</p>
          <pre className="gateway-credential-example">{`POST /api/device/gateways/${gateway.id}/sync\n\nX-Gateway-Code: ${gateway.code}\nX-Api-Key: <API KEY>\nContent-Type: application/json`}</pre>
        </section>
      </>
    </div>
    <footer><button className="app-ui-button" onClick={close}>Đóng</button></footer>
  </ManagementDialog>
}
