import { useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { SectionCard } from '../../../shared/ui'
import { button, primary, setupStatusTimeout, setupWriteTimeout } from '../constants/fieldWork'
import { groundError, groundReason, isOpen, selectedIds, sessionLabels } from '../constants/groundTests'
import { Connections, GroundTestEvidence } from './GroundTestEvidence'
import '../styles/installation-ground-tests.css'

function newExecutionId() {
  if (crypto.randomUUID) return crypto.randomUUID()
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  bytes[6] = (bytes[6] & 15) | 64
  bytes[8] = (bytes[8] & 63) | 128
  return Array.from(bytes, (byte, i) =>
    ([4, 6, 8, 10].includes(i) ? '-' : '') + byte.toString(16).padStart(2, '0')).join('')
}

function QueryState({ query, step }) {
  if (query.loading) return <p role="status">Đang kiểm tra dữ liệu…</p>
  if (query.error) return <div role="alert" className="ground-summary">
    <strong>{step}</strong> <span>{groundError(query.error)}</span>
    <button type="button" className={button} onClick={query.reload}>Tải lại</button>
  </div>
}

function NextRun({ previous, ...props }) {
  const [expanded, setExpanded] = useState(!previous)
  return <>
    {previous && <div className="app-ui-actions">
      <button type="button" className={button} aria-expanded={expanded} disabled={props.pending}
        onClick={() => setExpanded(!expanded)}>{expanded ? 'Thu gọn phần chuẩn bị' : 'Chuẩn bị lượt tiếp theo'}</button>
    </div>}
    {expanded && <Prepare previous={previous} {...props} />}
  </>
}

function Prepare({ path, view, previous, submit, pending, reload, onDevices, chosen, setChosen }) {
  const boards = view.devices.filter(d => d.deploymentRole === 'SENSOR_GATEWAY' && d.positionConfirmed &&
    d.lineId != null && !view.faults?.some(f => f.serialId === d.serialId))
  const available = boards.map(d => d.serialId).sort((a, b) => a - b)
  const prior = previous ? selectedIds(previous.scope) : []
  const ids = available.filter(id => chosen ? chosen.includes(id) : !prior.length || prior.includes(id))
  const valid = ids.length > 0 && ids.length <= 20
  const endpoint = path + '/readiness?' + ids.map(id => 'sensorGatewaySerialIds=' + id).join('&')
  const readiness = useApiQuery(endpoint + ':' + view.revision,
    signal => api.request(endpoint, { signal, timeout: setupStatusTimeout }), valid, 10000)
  const ready = readiness.error ? null : readiness.data
  const allowed = ready?.canPrepare && ready.scope && selectedIds(ready.scope).join() === ids.join()
  const retry = previous && ids.join() === prior.join()
  return <>
    {boards.length > 0 && <fieldset disabled={pending}>
      <legend>{previous ? 'Bộ thu cho lượt tiếp theo' : 'Chọn bộ thu cần kiểm thử'}</legend>
      {boards.map(d => <label key={d.serialId}>
        <input type="checkbox" checked={ids.includes(d.serialId)}
          onChange={event => setChosen(event.target.checked ? [...ids, d.serialId] : ids.filter(id => id !== d.serialId))} />
        {view.zones.find(z => z.id === d.zoneId)?.name ?? 'Khu vực #' + d.zoneId} · {d.serial}
      </label>)}
    </fieldset>}
    {!valid && <p role="status">{boards.length ? 'Chọn từ 1 đến 20 bộ thu.' : 'Xác nhận vị trí bộ thu cảm biến trong mục Thiết bị.'}</p>}
    <QueryState query={readiness} step="Không kiểm tra được điều kiện thiết bị." />
    {allowed && <Connections scope={ready.scope} blockers={ready.blockers} view={view} />}
    {ready?.blockers.map(code => <p key={code}>{groundReason(code)}</p>)}
    {ready?.canPrepare && !allowed && <p role="alert">Danh sách thiết bị đã thay đổi. Hãy tải lại.</p>}
    {allowed && !ready.canStart && <p>Tạo phiên ngay sẽ tính thời hạn chờ. Pi chỉ thu mẫu khi đủ điều kiện.</p>}
    <div className="app-ui-actions">
      <button type="button" className={primary} disabled={!allowed || pending}
        onClick={() => submit(retry ? 'retry' : 'prepare', previous, ids)}>
        {retry ? 'Kiểm thử lại' : 'Bắt đầu kiểm thử mặt đất'}
      </button>
      {!ready?.canStart && <button className={button} type="button" onClick={onDevices}>Xem thiết bị</button>}
      {ready?.blockers.includes('SESSION_ACTIVE') && <button type="button" className={button} onClick={reload}>Tải lại phiên</button>}
    </div>
  </>
}

export default function InstallationGroundTests({ path, view, canPrepare, onDevices }) {
  const [selected, setSelected] = useState('')
  const [chosen, setChosen] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [confirm, setConfirm] = useState('')
  const operation = useRef(null)
  // Navigation metadata only. Actions and evidence always come from the selected detail.
  const indexUrl = path + '/history'
  const history = useApiQuery(indexUrl, signal => api.request(indexUrl, { signal, timeout: setupWriteTimeout }))
  const sessions = history.data ?? []
  const active = sessions.find(isOpen)
  const current = sessions.find(row => row.sessionId === selected) ?? active ?? sessions[0]
  const url = current && path + '/' + current.sessionId
  const detail = useApiQuery(url, signal => api.request(url, { signal, timeout: setupWriteTimeout }), Boolean(current),
    isOpen(current) ? 4000 : 0, { keepDataOnReload: true })
  const stale = detail.error?.status === 0 && current
  const session = detail.error && !stale ? null : detail.data
  const refresh = history.reload
  useEffect(() => {
    if (isOpen(current) && session && !isOpen(session)) refresh()
  }, [current, session, refresh])

  async function submit(action, row, sensorGatewaySerialIds) {
    if (operation.current?.pending || !canPrepare) return
    const endpoint = action === 'prepare' ? path : path + '/' + row.sessionId + '/' + action
    const expectedRevision = view.revision
    const key = JSON.stringify([endpoint, expectedRevision, sensorGatewaySerialIds])
    // A lost response must not create a second execution.
    const executionId = action === 'cancel' ? row.executionId :
      operation.current?.key === key ? operation.current.executionId : newExecutionId()
    operation.current = { key, executionId, pending: true }
    setPending(true)
    setError('')
    try {
      const result = await api.request(endpoint, { method: 'POST', retry: false, toast: false, timeout: setupWriteTimeout,
        body: { expectedRevision, executionId, ...(sensorGatewaySerialIds && { sensorGatewaySerialIds }) } })
      operation.current = null
      setChosen(null)
      setSelected(result.sessionId)
    } catch (failure) {
      operation.current.pending = false
      setError(groundError(failure))
    } finally {
      setPending(false)
      setConfirm('')
      refresh()
    }
  }

  return <SectionCard title="Kiểm thử IoT mặt đất" className="ground-tests"
    description="Kiểm tra cảm biến trước khi ghép Raspberry Pi với UAV. Kết quả này không thay thế kiểm thử bay.">
    {error && <p role="alert">{error}</p>}
    <QueryState query={history} step="Không tải được lịch sử kiểm thử." />
    {sessions.length > 1 && <label>Lịch sử kiểm thử mặt đất
      <select value={current.sessionId} disabled={pending} onChange={event => {
        setChosen(null)
        setSelected(event.target.value)
        setError('')
        setConfirm('')
      }}>
        {sessions.map((s, index) => <option key={s.sessionId} value={s.sessionId}>
          Lần {sessions.length - index} · {time(s.createdAt)} · {s.sessionId === session?.sessionId
            ? sessionLabels[session.state] : s.state === 'VERIFIED' ? 'Đã từng đạt' : sessionLabels[s.state]}
        </option>)}
      </select>
    </label>}
    {active && active !== current && <button type="button" className={button} onClick={() => setSelected(active.sessionId)}>Về phiên đang mở</button>}
    <QueryState query={detail} step="Không tải được chi tiết lượt kiểm thử." />
    {stale && <p role="status">Đang chờ cập nhật. Trạng thái gần nhất của phiên này là {sessionLabels[session?.state ?? current.state]}.</p>}
    {session && <>
      <GroundTestEvidence session={session} view={view} />
      {canPrepare && !detail.error && !detail.loading && isOpen(session) && <div className="app-ui-actions">
        {confirm === session.sessionId ? <>
          <span>Dừng thu mẫu và hủy phiên này?</span>
          <button type="button" className={button} disabled={pending} onClick={() => submit('cancel', session)}>Xác nhận hủy</button>
          <button type="button" className={button} disabled={pending} onClick={() => setConfirm('')}>Giữ phiên</button>
        </> : <button type="button" className={button} onClick={() => setConfirm(session.sessionId)}>Hủy phiên</button>}
      </div>}
    </>}
    {history.data && !history.error && !active && canPrepare && (!current || session && !detail.error) &&
      <NextRun key={current?.sessionId ?? 'new'} previous={session} reload={refresh}
        {...{ path, view, pending, submit, onDevices, chosen, setChosen }} />}
    {history.data && !canPrepare && !current && <p>Chưa có phiên kiểm thử mặt đất.</p>}
  </SectionCard>
}
