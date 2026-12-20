import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { api } from '../../../shared/api/index.js'
import { UAV_GATEWAY } from '../../../shared/api/selectors'
import { displayTime } from '../../../shared/utils/display'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { getGatewayCredentialStatus } from '../api/gatewayCredentials'

const labels = {
  PREPARED: 'Chờ Pi kết nối',
  OFFLINE: 'Pi đã ngắt kết nối',
  PENDING: 'Chờ xác nhận',
  APPROVED: 'Đã duyệt, chờ Pi lưu khóa',
}

function Message({ tone = 'info', children, retry }) {
  return <div className={'pi-pairing-message pi-pairing-message--' + tone}
    role={tone === 'info' ? 'status' : 'alert'}>
    <div>{children}</div>
    {retry && <button type="button" className="app-ui-button" onClick={retry}>Thử lại</button>}
  </div>
}

function failureNotice(error, fallback) {
  if (error.status === 409) {
    const warning = /hết hạn|ngắt kết nối|mất kết nối|không còn hợp lệ/i.test(error.message)
    return { tone: warning ? 'warning' : 'error', text: error.message }
  }
  const offline = error.status === 0
  return { tone: offline ? 'warning' : 'error', retry: true,
    text: (offline ? 'Gián đoạn kết nối. ' : '') + fallback }
}

function remaining(until) {
  return Math.max(0, Math.ceil((Date.parse(until) - Date.now()) / 1000)) || 0
}

function useRemaining(until, countdown = false) {
  const [seconds, setSeconds] = useState(() => remaining(until))
  useEffect(() => {
    if (!until) return
    function tick() {
      const left = remaining(until)
      setSeconds(left)
      if (left) timer = setTimeout(tick, countdown ? 1000 : Date.parse(until) - Date.now())
    }
    let timer
    tick()
    return () => clearTimeout(timer)
  }, [until, countdown])
  return seconds
}

const expiredAct = 'Lượt nhận diện ACT đã hết hạn. Hãy nhận diện lại Pi.'
const expiredPairing = 'Phiên ghép nối đã hết hạn. Hãy kiểm tra trạng thái và bắt đầu lại.'

function downloadInvitation(gateway, invitation) {
  const payload = JSON.stringify({ schemaVersion: 1, pairingId: invitation.pairingId,
    gatewayId: gateway.id, gatewayCode: gateway.code, ticket: invitation.ticket })
  const url = URL.createObjectURL(new Blob([payload], { type: 'application/json' }))
  try {
    const link = document.createElement('a')
    link.href = url
    link.download = 'smartfarm-pairing.json'
    link.click()
  } finally {
    setTimeout(() => URL.revokeObjectURL(url), 1000)
  }
}

function DiscoveredPi({ board, gateway, current, available, busy, submit, retryIdentify }) {
  const [pattern, setPattern] = useState('')
  const [touched, setTouched] = useState(false)
  const hintId = useId()
  const seconds = Math.min(120, useRemaining(board.verifyUntil, true))
  const countdown = [Math.floor(seconds / 60), seconds % 60].map(n => String(n).padStart(2, '0')).join(':')
  const valid = /^[1-4]{4}$/.test(pattern)
  const invalid = !valid && (touched || pattern.length > 0)
  const rePair = Boolean(current?.hasCredential)
  const wrongGateway = board.boundGatewayId != null && gateway && board.boundGatewayId !== gateway.id
  const verifying = board.verificationId && board.targetId === gateway?.id && Boolean(board.rePair) === rePair
  const expired = verifying && !seconds
  return <section className="pi-discovery-board">
    <strong>{board.model}</strong>
    <p>Sê-ri bo mạch <strong>{board.boardSerial}</strong> · Mã nhận diện {board.fingerprint.slice(0, 12)}</p>
    {expired && available && <Message tone="warning">{expiredAct}</Message>}
    {wrongGateway ? <Message tone="error">Bo mạch này đã ghép với bộ thu khác. Hãy chọn đúng bộ thu trong kho.</Message> :
      !board.canBlink ? <Message tone="warning">Không điều khiển được đèn ACT. {rePair ? 'Kiểm tra quyền điều khiển đèn trên Pi để ghép lại.' : 'Dùng tệp nhận diện dự phòng.'}</Message> :
      available && (verifying && !expired ? <>
        <Message>{board.shown ? 'Pi đã nháy đủ 4 nhóm. Hãy nhập mã ACT.' : 'Đang chờ Pi nháy đủ 4 nhóm…'}</Message>
        <p>Đếm 4 nhóm nháy của đèn ACT, mỗi nhóm từ 1 đến 4 lần. Còn <strong role="timer" aria-label="Thời gian nhập mã ACT">{countdown}</strong>.</p>
        {rePair && <p>Ghép lại với <strong>{gateway.code}</strong>. {current.isActive
          ? 'Khóa hiện tại và quyền thu thập ngoại tuyến sẽ bị thu hồi khi Pi xác nhận đã lưu khóa mới.'
          : 'Pi sẽ nhận khóa mới. Khóa đã thu hồi vẫn vô hiệu.'}</p>}
        <label>Số lần nháy của 4 nhóm
          <input type="text" inputMode="numeric" autoComplete="off" maxLength={4}
            aria-invalid={invalid} aria-describedby={invalid ? hintId : undefined} onBlur={() => setTouched(true)}
            value={pattern} disabled={busy} onChange={event => setPattern(event.target.value)} />
        </label>
        {invalid && <span id={hintId} className="pi-act-error" role="alert">Nhập đủ 4 chữ số, mỗi chữ số từ 1 đến 4.</span>}
        <button type="button" className="app-ui-button app-ui-button--primary"
          disabled={busy || !board.shown || !valid}
          onClick={() => submit('confirm', board, pattern)}>{rePair ? 'Xác nhận ghép nối lại' : 'Xác nhận ghép nối'}</button>
      </> : <button type="button" className="app-ui-button app-ui-button--primary"
        disabled={busy} onClick={() => submit('identify', board)}>{expired || retryIdentify ? 'Nhận diện lại' : rePair ? 'Ghép nối lại Raspberry Pi' : 'Nhận diện bằng đèn ACT'}</button>)}
  </section>
}

function PairingSession({ session, gateway, busy, refresh, submit }) {
  const seconds = useRemaining(session.expiresAt)
  if (!seconds) return <Message tone="warning" retry={busy ? null : refresh}>{expiredPairing}</Message>
  const matches = session.serialNumber === gateway.serialNumber && session.gatewayCode === gateway.code
  return <>
    <Message tone={session.status === 'OFFLINE' ? 'warning' : 'info'}
      retry={session.status === 'OFFLINE' && !busy ? refresh : null}>
      <strong>{session.rePair && session.status === 'APPROVED' ? 'Đã duyệt ghép lại, chờ Pi lưu khóa mới' : labels[session.status]}</strong>
      {' · Hết hạn ' + displayTime(session.expiresAt)}
    </Message>
    {session.rePair && <p>Hủy trước khi Pi xác nhận sẽ giữ nguyên trạng thái khóa hiện tại.</p>}
    {session.status === 'PREPARED' && <p>Chép <strong>smartfarm-pairing.json</strong> vào thư mục gốc phân vùng boot của thẻ đã cài SmartFarm. Bật nguồn Pi và kết nối Internet. Nếu mất tệp, hủy phiên rồi tải tệp mới.</p>}
    {session.status === 'OFFLINE' && <p>Kiểm tra nguồn điện, mạng và kết nối HTTPS trên Pi.</p>}
    {session.boardSerial && <p>Sê-ri bo mạch do Pi báo <strong>{session.boardSerial}</strong></p>}
    {!matches && <Message tone="error">Thông tin bộ thu đã thay đổi. Hãy hủy phiên và kiểm tra lại.</Message>}
    {session.status === 'PENDING' && matches && <>
      <p>Kiểm tra đúng Pi đã nhận thẻ cho <strong>{gateway.serialNumber}</strong> trước khi cấp khóa.</p>
      <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy} onClick={() => submit('approve')}>Xác nhận ghép nối</button>
    </>}
    <button type="button" className="app-ui-button" disabled={busy} onClick={() => submit('cancel')}>Hủy phiên ghép nối</button>
  </>
}

export default function PiPairingDialog({ gateways, onClose }) {
  const choices = gateways.filter(item => item.gatewayType === UAV_GATEWAY && item.isActive && item.serialNumber)
  const [selected, setSelected] = useState('')
  const [boards, setBoards] = useState(undefined)
  const [sessions, setSessions] = useState([])
  const [metadata, setMetadata] = useState(null)
  const [error, setError] = useState(null)
  const [notice, setNotice] = useState(null)
  const attempt = useRef(null)
  const [busy, setBusy] = useState(false)
  const controller = useRef(null)
  const writing = useRef(false)
  const id = selected || (choices.length === 1 ? String(choices[0].id) : '')
  const gateway = choices.find(item => String(item.id) === id)
  const session = sessions.find(item => item.gatewayId === gateway?.id)
  const current = metadata?.id === id ? metadata.status : null
  const interruption = metadata?.id === id && metadata.interruption
  const feedback = error || notice || interruption
  const paired = gateway && !session && !feedback && current?.isActive && current.pairedAt &&
    current.gatewayId === gateway.id && !boards?.some(board =>
      board.targetId === gateway.id || board.boundGatewayId === gateway.id)

  const load = useCallback(async () => {
    if (writing.current) return
    controller.current?.abort()
    const request = new AbortController()
    controller.current = request
    const { signal } = request
    try {
      let discoveryError
      const [candidates, list, status] = await Promise.all([
        api.request('/api/gateways/discoveries', { signal, toast: false, retry: false }).catch(failure => {
          discoveryError = failureNotice(failure, 'Không tải được danh sách Pi. Hãy kiểm tra kết nối.')
          return null
        }),
        api.request('/api/gateways/pairings', { signal }), id && getGatewayCredentialStatus(id, signal),
      ])
      if (signal.aborted) return
      // Expired challenges and closed sessions disappear from the server lists.
      // Keep only the last deadline and ACK baseline, never the ACT input.
      const pending = list.find(row => String(row.gatewayId) === id)
      const challenge = candidates?.find(row => row.verificationId && String(row.targetId) === id)
      const previous = attempt.current?.id === id ? attempt.current : null
      let interruption = null
      if (pending || challenge) {
        attempt.current = { id, pairedAt: previous ? previous.pairedAt : status?.pairedAt,
          fingerprint: pending ? null : challenge.fingerprint, until: pending?.expiresAt ?? challenge.verifyUntil }
        setNotice(old => old?.cancelled || (pending && previous?.fingerprint && old?.retry) ? null : old)
      } else if (previous && candidates) {
        const fingerprint = previous.fingerprint
        if (status?.isActive && status.pairedAt && status.pairedAt !== previous.pairedAt) {
          attempt.current = null
          setNotice(null)
        } else if (!remaining(previous.until)) {
          interruption = { tone: 'warning', text: fingerprint ? expiredAct : expiredPairing, fingerprint }
        } else if (fingerprint && !candidates.some(row => row.fingerprint === fingerprint)) {
          interruption = { tone: 'warning', text: 'Không còn thấy Pi đang nhận diện. Kiểm tra nguồn điện và kết nối của Pi.', retry: true }
        } else {
          interruption = { tone: 'warning', fingerprint, text: fingerprint
            ? 'Lượt nhận diện không còn hiệu lực. Hãy nhận diện lại Pi.'
            : 'Phiên ghép nối đã đóng. Chưa có xác nhận lưu khóa mới từ Pi.' }
        }
      }
      setBoards(candidates)
      setSessions(list)
      setMetadata({ id, status, interruption })
      setError(discoveryError ?? null)
    } catch (failure) {
      if (!signal.aborted) {
        setMetadata(null)
        setBoards(null)
        setError(failureNotice(failure, 'Không tải được trạng thái ghép nối. Vui lòng thử lại.'))
      }
    }
  }, [id])

  useEffect(() => {
    let active = true
    let timer
    async function poll() {
      if (!document.hidden) await load()
      if (active) timer = setTimeout(poll, 5000)
    }
    poll()
    return () => {
      active = false
      clearTimeout(timer)
      controller.current?.abort()
    }
  }, [load])

  async function submit(action, board, pattern) {
    if (writing.current || !gateway) return
    if (action === 'confirm' && !remaining(board.verifyUntil)) return
    writing.current = true
    setBusy(true)
    setError(null)
    setNotice(null)
    controller.current?.abort()
    const task = new AbortController()
    controller.current = task
    const options = { signal: task.signal, retry: false, toast: false }
    const path = '/api/gateways/' + id + '/pairings'
    const device = { gatewayCode: gateway.code, serialNumber: gateway.serialNumber }
    try {
      if (action === 'identify' || action === 'confirm') {
        const target = current.hasCredential ? { ...device, rePair: true } : device
        const body = action === 'identify' ? target :
          { ...target, boardSerial: board.boardSerial, verificationId: board.verificationId, pattern }
        await api.request('/api/gateways/' + id + '/discoveries/' + board.fingerprint + '/' + action,
          { ...options, method: 'POST', body })
      } else if (action === 'prepare') {
        const invitation = await api.request(path, { ...options, method: 'POST', body: device })
        if (!task.signal.aborted) downloadInvitation(gateway, invitation)
      } else if (action === 'approve') {
        await api.request(path + '/' + session.id + '/approve', { ...options, method: 'POST',
          body: { ...device, boardSerial: session.boardSerial } })
      } else {
        await api.request(path + '/' + session.id, { ...options, method: 'DELETE' })
        if (!task.signal.aborted) {
          attempt.current = null
          setNotice({ tone: 'info', text: 'Đã hủy phiên ghép nối.', cancelled: true })
        }
      }
    } catch (failure) {
      if (!task.signal.aborted) {
        const result = failureNotice(failure, 'Chưa xác nhận được thao tác. Thử lại để kiểm tra trạng thái ghép nối.')
        setNotice({ ...result, fingerprint: failure.status === 409 ? board?.fingerprint : null })
      }
    } finally {
      writing.current = false
      if (!task.signal.aborted) {
        setBusy(false)
        setMetadata(null)
        await load()
      }
    }
  }

  function changeGateway(event) {
    attempt.current = null
    setSelected(event.target.value)
    setNotice(null)
    setError(null)
    setMetadata(null)
  }

  function refresh() {
    setNotice(old => old?.retry ? null : old)
    return load()
  }

  return <ManagementDialog title="Ghép nối Raspberry Pi" onClose={() => !busy && onClose()} closeDisabled={busy}>
    <div className="management-form">
      {!choices.length ? <p>Hãy đăng ký bộ thu trên thiết bị bay từ kho và kích hoạt bộ thu trước.</p> :
        <label>Bộ thu và số sê-ri trong kho
          <select value={id} disabled={busy} onChange={changeGateway}>
            <option value="">Chọn Raspberry Pi</option>
            {choices.map(item => {
              const pending = sessions.find(row => row.gatewayId === item.id)
              return <option key={item.id} value={item.id}>{item.code} · {item.serialNumber}{pending ? ' · ' + labels[pending.status] : ''}</option>
            })}
          </select>
        </label>}
      {gateway && <p style={{ overflowWrap: 'anywhere' }}>Sê-ri kho <strong>{gateway.serialNumber}</strong></p>}
      {feedback && <Message tone={feedback.tone} retry={feedback.retry && !busy ? refresh : null}>{feedback.text}</Message>}
      {busy && <Message>Đang gửi yêu cầu đến máy chủ…</Message>}
      {paired && <div className="management-success" role="status">
        <strong>Ghép nối Raspberry Pi thành công!</strong>
        <p>{gateway.code} đã xác nhận lưu khóa lúc {displayTime(current.pairedAt)}.</p>
      </div>}
      {!session && !(paired && boards?.length === 0) && <section className="pi-discovery-list">
        <h3><strong>Pi mới phát hiện</strong></h3>
        {boards === undefined ? <Message>Đang tìm Raspberry Pi…</Message> :
          boards === null ? null :
          !boards.length ? <p>Chưa thấy Pi mới. Bật nguồn và kiểm tra kết nối của Pi tới máy chủ SmartFarm.</p> : <>
            {current?.hasCredential ? <p>Chỉ ghép lại khi Pi vừa cài lại hoặc thay thẻ nhớ. Kiểm tra đúng sê-ri kho và quan sát đèn ACT trên Pi.</p> :
              <p>Chọn bộ thu trong kho. Chỉ xác nhận khi bạn trực tiếp quan sát đèn ACT của đúng Pi cần ghép.</p>}
            {boards.map(board => <DiscoveredPi key={[board.fingerprint, board.verificationId, id].join('-')}
              board={board} gateway={gateway} current={current} available={Boolean(gateway && current && window.isSecureContext !== false)}
              busy={busy} submit={submit} retryIdentify={feedback?.fingerprint === board.fingerprint} />)}
          </>}
      </section>}
      {gateway && current && <>
        {!session && current.hasCredential && window.isSecureContext === false &&
          <Message tone="error">Dùng HTTPS hoặc localhost để ghép nối lại.</Message>}
        {!session && current.hasCredential ? <p role="status">{!current.isActive ? 'Khóa cũ đã bị thu hồi.' :
          current.lastUsedAt ? 'Lần dùng khóa gần nhất của bộ thu ' + displayTime(current.lastUsedAt) :
          'Khóa hiện tại chưa được sử dụng.'}</p> :
          !session ? <>
            <h3><strong>Ghép bằng tệp dự phòng</strong></h3>
            <p>Nếu không dùng được đèn ACT, chép tệp vào thẻ của Pi đã chọn. Tệp dùng một lần, có hiệu lực trong 1 giờ.</p>
            {window.isSecureContext === false ? <Message tone="error">Dùng HTTPS hoặc localhost để ghép nối hoặc tải tệp nhận diện.</Message> :
              <button type="button" className="app-ui-button" disabled={busy} onClick={() => submit('prepare')}>Tải tệp nhận diện Pi</button>}
          </> : <PairingSession key={session.id} session={session} gateway={gateway}
            busy={busy} refresh={refresh} submit={submit} />}
      </>}
      <div className="management-row-actions">
        <button type="button" className="app-ui-button" disabled={busy} onClick={refresh}>Tải lại</button>
        <button type="button" className="app-ui-button" disabled={busy} onClick={onClose}>Đóng</button>
      </div>
    </div>
  </ManagementDialog>
}
