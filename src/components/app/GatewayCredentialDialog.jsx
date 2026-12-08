import { useCallback, useEffect, useRef, useState } from 'react'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { displayTime } from '../../utils/display'
import { session } from '../../services/api/session'
import { createGatewayCredential, getGatewayCredentialStatus, revokeGatewayCredential, rotateGatewayCredential } from '../../services/api/gatewayCredentials'
import ManagementDialog from './ManagementDialog'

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
      if (!signal.aborted) setError('Không tải được trạng thái khóa truy cập. Vui lòng thử lại.')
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
        setNotice('Đã thu hồi khóa truy cập. Khóa cũ không còn dùng được.')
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
          : failure.status === 409 || failure.status === 422 ? 'Bộ thu hoặc khóa truy cập đã thay đổi. Đóng và mở lại hộp thoại để cập nhật.'
            : 'Chưa xác nhận được yêu cầu. Đóng và mở lại để kiểm tra trạng thái trước khi thử tiếp. Nếu khóa đã tạo nhưng chưa nhận được, hãy đổi khóa mới.')
        setStatus(null)
      }
    } finally { busy.current = false; if (!signal.aborted) setPending(false) }
  }
  async function copy(value, label) {
    const signal = lifetime.current?.signal
    if (!signal || signal.aborted) return
    try {
      await navigator.clipboard.writeText(value)
      if (!signal.aborted) { setNotice(`${label} copied.`); setError('') }
    } catch {
      if (!signal.aborted) setError('Không sao chép được. Hãy chọn và sao chép thủ công trước khi đóng.')
    }
  }
  const active = status?.isActive
  const hasUnrevokedCredential = status?.hasCredential && !status.revokedAt
  return <ManagementDialog title="Khóa truy cập bộ thu" onClose={close}>
    <div className="management-form">
      <p>Bộ thu: <strong>{gateway.code}</strong></p>
      <>
        {pending && <p role="status">{status ? 'Đang cập nhật khóa…' : 'Đang tải trạng thái khóa…'}</p>}
        {secret ? <>
          <p className="management-error">Sao chép khóa truy cập ngay. Khóa sẽ không được hiển thị lại.</p>
          <label>Mã bộ thu<input readOnly value={secret.gatewayCode} autoComplete="off" spellCheck={false} /></label>
          <label>Khóa truy cập API<textarea readOnly value={secret.apiKey} autoComplete="off" spellCheck={false} rows={3} /></label>
          <div className="management-row-actions">
            <button className="app-ui-button" onClick={() => copy(secret.gatewayCode, 'Mã bộ thu')}>Sao chép mã bộ thu</button>
            <button className="app-ui-button" onClick={() => copy(secret.apiKey, 'Khóa truy cập API')}>Sao chép khóa API</button>
            <button className="app-ui-button" onClick={() => copy(`GATEWAY_CODE=${secret.gatewayCode}\nAPI_KEY=${secret.apiKey}`, 'ESP32 configuration')}>Sao chép cấu hình ESP32</button>
          </div>
        </> : status && <>
          {!status.hasCredential ? <p>Bộ thu chưa có khóa truy cập.</p> : <dl className="management-detail-grid">
            <div><dt>Trạng thái</dt><dd>{active ? 'Đang hoạt động' : status.revokedAt ? 'Đã thu hồi' : 'Ngừng hoạt động'}</dd></div>
            <div><dt>Đã tạo</dt><dd>{displayTime(status.createdAt)}</dd></div>
            <div><dt>Lần dùng gần nhất</dt><dd>{status.lastUsedAt ? displayTime(status.lastUsedAt) : 'Chưa sử dụng'}</dd></div>
            <div><dt>Tiền tố khóa</dt><dd>{status.keyPrefix || 'Chưa có thông tin'}</dd></div>
            {status.revokedAt && <div><dt>Thời điểm thu hồi</dt><dd>{displayTime(status.revokedAt)}</dd></div>}
          </dl>}
          {!gateway.isActive && <p className="management-note">Kích hoạt bộ thu trước khi tạo hoặc đổi khóa. Bộ thu ngừng hoạt động không thể xác thực.</p>}
          {confirmation ? <>
            <p className="management-note">{confirmation === 'rotate' ? 'Đổi khóa sẽ vô hiệu hóa khóa cũ ngay. Cập nhật khóa mới trên ESP32.' : 'Thu hồi sẽ ngăn khóa này xác thực bộ thu ngay lập tức.'}</p>
            <div className="management-row-actions"><button className="app-ui-button" disabled={pending} onClick={() => setConfirmation(null)}>Hủy</button><button className="app-ui-button app-ui-button--primary" disabled={pending} onClick={() => mutate(confirmation)}>Xác nhận {confirmation === 'rotate' ? 'Đổi khóa' : 'Thu hồi'}</button></div>
          </> : <div className="management-row-actions">
            {hasUnrevokedCredential ? <>
              <button className="app-ui-button" disabled={pending || !gateway.isActive || !active} onClick={() => setConfirmation('rotate')}>Đổi khóa truy cập</button>
              <button className="app-ui-button" disabled={pending} onClick={() => setConfirmation('revoke')}>Thu hồi khóa truy cập</button>
            </> : <button className="app-ui-button app-ui-button--primary" disabled={pending || !gateway.isActive} onClick={() => mutate('create')}>Tạo khóa truy cập</button>}
          </div>}
        </>}
        {error && <p className="management-error" role="alert">{error}</p>}
        {!status && !pending && !secret && <button className="app-ui-button" onClick={() => { setPending(true); setError(''); load(lifetime.current.signal) }}>Thử lại</button>}
        {notice && <p className="management-success" role="status">{notice}</p>}
        <section aria-label="Mức sử dụng ESP32"><p className="management-note">Dùng các giá trị này trên bộ thu ESP32 thực tế.</p>
          <pre className="gateway-credential-example">{`POST /api/device/gateways/${gateway.id}/sync\n\nX-Gateway-Code: ${gateway.code}\nX-Api-Key: <API KEY>\nContent-Type: application/json`}</pre>
        </section>
      </>
    </div>
    <footer><button className="app-ui-button" onClick={close}>Đóng</button></footer>
  </ManagementDialog>
}
