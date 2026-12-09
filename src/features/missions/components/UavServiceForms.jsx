import { useId, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { formatVnd, parseVietnamDateTime, vietnamDateTimeInput } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'

export function UavActionForm({ row, action, title, build, onSaved, children, busy = false }) {
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const heading = useId()
  const errorRef = useRef(null)
  const uploadRevision = useRef(row.revision)
  async function submit(event) {
    event.preventDefault()
    if (pending || busy || !event.currentTarget.reportValidity()) return
    const data = new FormData(event.currentTarget)
    setPending(true); setError('')
    try {
      const body = build(data)
      if (body instanceof FormData) body.set('expectedRevision', uploadRevision.current)
      else body.expectedRevision = row.revision
      const result = await api.request(`/api/uav-services/${row.id}/${action}`, { method: 'POST', body, ...(body instanceof FormData && { timeout: 180000 }) })
      onSaved(result)
    } catch (cause) {
      if (action === 'videos') {
        try {
          const latest = await api.request(`/api/uav-services/${row.id}`, { toast: false })
          uploadRevision.current = latest.revision
        } catch { /* Keep the file so a temporary connection failure does not discard it. */ }
      }
      setError(cause.message); requestAnimationFrame(() => errorRef.current?.focus())
    }
    finally { setPending(false) }
  }
  return <form aria-labelledby={heading} onSubmit={submit}><fieldset disabled={pending || busy} className="management-form">
    <legend id={heading}>{title}</legend>{children}
    {error && <p ref={errorRef} tabIndex={-1} role="alert">{error}</p>}
    {pending && <p role="status">Đang lưu…</p>}<button type="submit">{title}</button>
  </fieldset></form>
}

const quoteKinds = [['SCOPE', 'Phạm vi công việc'], ['FLIGHT', 'Thời lượng bay'], ['TRAVEL', 'Di chuyển'], ['EXTRA', 'Phụ phí']]
export function UavQuoteForm({ row, onSaved }) {
  const operators = useApiQuery('uav-service-operators', signal => api.request('/api/uav-services/operators', { signal }))
  const [covered, setCovered] = useState(Boolean(row.coveredContractId))
  const [lines, setLines] = useState(() => quoteKinds.map(([kind, description]) => row.currentQuote?.lines.find(line => line.kind === kind) ?? { kind, description, amountVnd: 0 }))
  const build = data => ({ scope: data.get('scope').trim(), flightMinutes: Number(data.get('flightMinutes')), operatorId: Number(data.get('operatorId')),
    lines: lines.map(line => ({ ...line, amountVnd: covered ? 0 : Number(line.amountVnd) })),
    coveredContractId: covered ? Number(data.get('coveredContractId')) : null, coverageReason: covered ? data.get('coverageReason').trim() : null })
  return <UavActionForm row={row} action="quotes" title="Phát hành báo giá" build={build} onSaved={onSaved}>
    <p>Đổi báo giá yêu cầu khách chấp nhận phiên bản mới. Các số tiền là VND nguyên.</p>
    <label>Phạm vi công việc (bắt buộc)<textarea name="scope" required maxLength={2000} defaultValue={row.currentQuote?.scope ?? ''} /></label>
    <label>Thời lượng bay dự kiến (phút, bắt buộc)<input name="flightMinutes" type="number" min="1" max="1440" required defaultValue={row.currentQuote?.flightMinutes ?? 20} /></label>
    <ApiState loading={operators.loading} error={operators.error} reload={operators.reload} />
    <label>Người vận hành (bắt buộc)<select name="operatorId" required defaultValue={row.operatorId ?? ''}><option value="">Chọn người vận hành</option>{operators.data?.map(person => <option key={person.id} value={person.id}>{person.name}</option>)}</select></label>
    <label><input type="checkbox" checked={covered} onChange={event => setCovered(event.target.checked)} /> Dịch vụ đã bao gồm trong hợp đồng</label>
    {covered && <><label>Mã hợp đồng bao gồm dịch vụ (bắt buộc)<input type="number" min="1" name="coveredContractId" required defaultValue={row.coveredContractId ?? ''} /></label>
      <label>Căn cứ dịch vụ trong gói (bắt buộc)<textarea name="coverageReason" required maxLength={1000} defaultValue={row.coverageReason ?? ''} /></label></>}
    {lines.map((line, index) => <fieldset key={line.kind}><legend>{quoteKinds[index][1]}</legend>
      <label>Diễn giải {quoteKinds[index][1].toLowerCase()}<input name={`description-${line.kind}`} required maxLength={300} value={line.description} onChange={event => setLines(lines.map((item, i) => i === index ? { ...item, description: event.target.value } : item))} /></label>
      <label>Số tiền {quoteKinds[index][1].toLowerCase()}  (VNĐ)<input name={`amount-${line.kind}`} type="number" min="0" max="1000000000" step="1" required disabled={covered} value={covered ? 0 : line.amountVnd} onChange={event => setLines(lines.map((item, i) => i === index ? { ...item, amountVnd: event.target.value } : item))} /></label>
    </fieldset>)}
    <p>Tổng dự kiến: {formatVnd(covered ? 0 : lines.reduce((sum, line) => sum + Number(line.amountVnd), 0))}. Server kiểm tra và tính tổng khi phát hành.</p>
  </UavActionForm>
}

export function UavPaymentForm({ row, onSaved }) {
  const [evidence, setEvidence] = useState([])
  const [reading, setReading] = useState(false)
  return <UavActionForm row={row} action="payments/confirm" title="Xác nhận đã thu phí" onSaved={onSaved} busy={reading} build={data => ({
    quoteVersion: row.currentQuote.version, amountVnd: Number(data.get('amountVnd')), paidAt: parseVietnamDateTime(data.get('paidAt')).toISOString(), reference: data.get('reference').trim() || null, evidence,
  })}>
    <p>Kiểm tra khoản thu ngoài hệ thống cho báo giá v{row.currentQuote.version}: {formatVnd(row.currentQuote.totalVnd)}.</p>
    <label>Số tiền thực nhận (VND, bắt buộc)<input name="amountVnd" type="number" min="1" step="1" required defaultValue={row.currentQuote.totalVnd} /></label>
    <label>Thời điểm thanh toán (giờ Việt Nam, bắt buộc)<input name="paidAt" type="datetime-local" required /></label>
    <label>Mã tham chiếu (hoặc đính kèm chứng từ)<input name="reference" maxLength={200} autoCorrect="off" autoCapitalize="none" spellCheck={false} /></label>
    <EvidenceImages images={evidence} onChange={setEvidence} onBusyChange={setReading} vietnamese />
  </UavActionForm>
}

export function UavScheduleForm({ row, onSaved }) {
  const catalogs = useApiQuery(`uav-service-schedule:${row.id}`, async signal => {
    const [uavs, gateways, missions] = await Promise.all([listAll('/api/uavs', {}, signal), listAll('/api/gateways', {}, signal), row.type === 'VIDEO' ? [] : listAll('/api/missions', { farmId: row.farmId }, signal)])
    return { uavs, gateways, missions: missions.filter(mission => mission.farmId === row.farmId && mission.createdByUserId === row.requestedById && (mission.zoneId ?? null) === (row.zoneId ?? null) && mission.status === 'PENDING') }
  })
  return <UavActionForm row={row} action="schedule" title="Xếp lịch dịch vụ" onSaved={onSaved} build={data => {
    const start = parseVietnamDateTime(data.get('startAt')), end = parseVietnamDateTime(data.get('endAt'))
    if (!(end > start)) throw new Error('Thời gian kết thúc phải sau thời gian bắt đầu.')
    return { quoteVersion: row.currentQuote.version, uavId: Number(data.get('uavId')), gatewayId: Number(data.get('gatewayId')) || null, missionId: Number(data.get('missionId')) || null, startAt: start.toISOString(), endAt: end.toISOString() }
  }}>
    <ApiState loading={catalogs.loading} error={catalogs.error} reload={catalogs.reload} />
    <label>UAV (bắt buộc)<select name="uavId" required><option value="">Chọn UAV</option>{catalogs.data?.uavs.filter(item => item.isActive).map(item => <option key={item.id} value={item.id}>{item.name} · {item.code}</option>)}</select></label>
    <label>Bộ thu dữ liệu {row.type !== 'VIDEO' && '(bắt buộc)'}<select name="gatewayId" required={row.type !== 'VIDEO'}><option value="">Chọn bộ thu dữ liệu</option>{catalogs.data?.gateways.filter(item => item.isActive).map(item => <option key={item.id} value={item.id}>{item.name} · {item.code}</option>)}</select></label>
    {row.type !== 'VIDEO' && <label>Nhiệm vụ cảm biến (bắt buộc)<select name="missionId" required><option value="">Chọn nhiệm vụ đang chờ của khách</option>{catalogs.data?.missions.map(item => <option key={item.id} value={item.id}>#{item.id} · {item.name}</option>)}</select></label>}
    <p>Thiết bị phải thuộc hợp đồng hợp lệ của nông trại. Nhiệm vụ cảm biến phải do khách tạo, cùng nông trại và khu vực. Server kiểm tra trùng lịch và phạm vi trước khi lưu.</p>
    <label>Bắt đầu (giờ Việt Nam, bắt buộc)<input name="startAt" type="datetime-local" required defaultValue={vietnamDateTimeInput(row.desiredStartAt)} /></label>
    <label>Kết thúc (giờ Việt Nam, bắt buộc)<input name="endAt" type="datetime-local" required defaultValue={vietnamDateTimeInput(row.desiredEndAt)} /></label>
  </UavActionForm>
}

export function UavFlightForm({ row, onSaved }) {
  return <UavActionForm row={row} action="flight" title="Ghi nhận chuyến bay" onSaved={onSaved} build={data => ({ status: data.get('status'), note: data.get('note').trim() })}>
    <p>Chỉ ghi nhận hoạt động thực tế; nút này không điều khiển UAV hoặc thay thế kiểm tra cất cánh tại thiết bị.</p>
    <label>Kết quả (bắt buộc)<select name="status" required>{row.flightStatus === 'SCHEDULED' ? <option value="RUNNING">Đang thực hiện</option> : <option value="COMPLETED">Đã hoàn tất</option>}<option value="FAILED">Thất bại / không thể thực hiện</option></select></label>
    <label>Ghi chú chuyến bay (bắt buộc)<textarea name="note" required maxLength={2000} /></label>
  </UavActionForm>
}

export function UavUploadForm({ row, onSaved }) {
  return <UavActionForm row={row} action="videos" title="Tải video MP4 lên" onSaved={onSaved} build={data => {
    const file = data.get('file')
    if (!file?.size || !file.name.toLowerCase().endsWith('.mp4')) throw new Error('Chọn file MP4 có nội dung.')
    return data
  }}><label>Video MP4 (bắt buộc)<input name="file" type="file" accept="video/mp4,.mp4" required /></label>
    <p>Server kiểm tra nội dung và giới hạn dung lượng. Nếu tải lên lỗi, chọn lại file và thử lại; video chỉ phát sau khi lưu thành công.</p>
  </UavActionForm>
}

export function UavAcceptanceForm({ row, onSaved }) {
  const [decision, setDecision] = useState('ACCEPTED')
  return <UavActionForm row={row} action="acceptance" title="Gửi nghiệm thu" onSaved={onSaved} build={data => ({ decision, reason: data.get('reason').trim() || null })}>
    <label><input name="decision" type="radio" value="ACCEPTED" checked={decision === 'ACCEPTED'} onChange={event => setDecision(event.target.value)} /> Đạt yêu cầu</label>
    <label><input name="decision" type="radio" value="REJECTED" checked={decision === 'REJECTED'} onChange={event => setDecision(event.target.value)} /> Báo sai lệch</label>
    <label>Lý do / ghi chú {decision === 'REJECTED' && '(bắt buộc)'}<textarea name="reason" required={decision === 'REJECTED'} maxLength={2000} /></label>
  </UavActionForm>
}
