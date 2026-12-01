import { displayStatus } from '../../utils/vietnamese.js'
import { useRef, useState } from 'react'
import { formatVnd } from '../../utils/display'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import ServiceQuoteReview from './ServiceQuoteReview'
import ServiceQuoteDecision from './ServiceQuoteDecision'
import ServiceSupplyPanel from './ServiceSupplyPanel'
import ServiceExecutionForm from './ServiceExecutionForm'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { readPaper } from '../../utils/paperEvidence'
import EvidenceImages from './EvidenceImages'

const evidenceFields = [
  ['signedAgreement', "Thỏa thuận dịch vụ đã ký"],
  ['oldDeviceImages', "Ảnh số sê-ri thiết bị cũ"],
  ['newDeviceImages', "Ảnh số sê-ri thiết bị mới"],
]

export default function ServicePlan({ job, canWork, canReview, canConfirm, onUpdated, children }) {
  const path = '/api/operations/service-jobs/' + job.id + '/plans'
  const plans = useApiQuery(path + ':' + job.revision, signal => api.request(path, { signal }))
  const latest = plans.data?.[0]
  const open = ['IN_PROGRESS', 'REWORK'].includes(job.status)
  const propose = open && canWork && plans.data && (!latest || ['REJECTED', 'APPLIED', 'EXECUTED', 'APPROVED', 'AWAITING_OWNER', 'PROPOSED'].includes(latest.status))
  const prices = useApiQuery('service-prices', signal => api.request('/api/public-components', { signal }), Boolean(propose))
  const options = useApiQuery('service-targets:' + job.id + ':' + job.revision, signal => listAll('/api/service-jobs/' + job.id + '/replacement-options', {}, signal), Boolean(propose))
  const [note, setNote] = useState('')
  const [target, setTarget] = useState('')
  const [lines, setLines] = useState([])
  const [handlingType, setHandlingType] = useState(job.type ?? 'REPAIR')
  const writing = useRef(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [decisionEpoch, setDecisionEpoch] = useState(0)
  const [blocked, setBlocked] = useState(false)
  async function submit(endpoint, body) {
    if (writing.current || busy || blocked) return
    writing.current = true
    setBusy(true); setError('')
    try {
      const updatedPlans = await api.request(endpoint, { method: 'POST', body: { expectedRevision: job.revision, ...body } })
      plans.replaceData(updatedPlans)
      setBlocked(true)
      onUpdated(await api.request('/api/service-jobs/' + job.id))
    } catch (err) { setError(err.message); if ([403, 404, 409].includes(err.status)) setBlocked(true) } finally { writing.current = false; setBusy(false) }
  }
  async function reloadLatest() {
    setBusy(true)
    try { onUpdated(await api.request('/api/service-jobs/' + job.id)); plans.reload(); setDecisionEpoch(value => value + 1); setBlocked(false); setError('') }
    catch (err) { setError(err.message) } finally { writing.current = false; setBusy(false) }
  }
  function changeLine(i, patch) { setLines(lines.map((line, index) => index === i ? { ...line, ...patch } : line)) }
  function proposePlan(event) {
    event.preventDefault()
    if (options.loading || options.error || prices.loading || prices.error) return
    const device = options.data?.find(row => row.code === target)
    if (target && !device) { setError("Tải lại và chọn thiết bị thay thế còn khả dụng."); return }
    submit(path, { note, lines, handlingType: device ? 'REPLACEMENT' : handlingType, supersedesId: ['PROPOSED', 'AWAITING_OWNER', 'APPROVED'].includes(latest?.status) ? latest.id : null, ...(device && { sensorNodeId: device.sensorNodeId, uavId: device.uavId, gatewayId: device.gatewayId }) })
  }
  const decisionPath = '/api/operations/service-plans/' + latest?.id
  return <section aria-label="Phương án dịch vụ"><h3>Phương án dịch vụ</h3><ApiState {...plans} />
    {error && <p role="alert">{error}</p>}
    {blocked && <button disabled={busy} onClick={reloadLatest}>Tải lại công việc và phương án; bỏ bản nháp xét duyệt</button>}
    {plans.data?.map(plan => {
      const paper = readPaper(plan.evidenceJson)
      return <article key={plan.id}><h4>Phương án #{plan.id} · Phiên bản {plan.version ?? '—'} · {displayStatus(plan.status)}</h4><p>{plan.note}</p><p>{plan.reviewNote}</p><p>Tổng tiền chủ nông trại phải trả: {formatVnd(plan.totalVnd)}</p>
        {plan.status === 'AWAITING_OWNER' && <p>Đã duyệt phương án; đang chờ chủ nông trại đồng ý chi phí. Chưa được thực hiện.</p>}
        {plan.ownerApprovedAt && <p>Chủ nông trại #{plan.ownerApprovedById} đã đồng ý chi phí phiên bản này.</p>}
        {readPaper(plan.warrantyEvidenceJson)?.length > 0 && <div>Bằng chứng bảo hành<EvidenceImages images={readPaper(plan.warrantyEvidenceJson)} /></div>}
        {readPaper(plan.priceLinesJson)?.map((line, i) => <p key={i}>{line.name} × {line.quantity} · {line.totalVnd} VND · {line.reason}</p>)}
        {evidenceFields.map(([key, label]) => paper?.[key]?.length > 0 && <div key={key}>{label}<EvidenceImages images={paper[key]} /></div>)}
      </article>
    })}
    {propose && <form onSubmit={proposePlan}><fieldset disabled={busy || blocked}><legend>Đề xuất công việc dịch vụ</legend>
      <label>Phương án xử lý<select value={handlingType} onChange={e => setHandlingType(e.target.value)}><option value="REPAIR">Sửa chữa</option><option value="MAINTENANCE">Bảo trì</option></select></label>
      <p>Chọn thiết bị mới để đề xuất thay thế. Quản trị viên chốt giá và bảo hành; thay đổi công việc cần phiên bản mới được duyệt.</p>
      <label>Ghi chú phương án dịch vụ<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      <ApiState {...options} /><label>Thiết bị thay thế<select value={target} onChange={e => setTarget(e.target.value)}><option value="">Giữ thiết bị hiện tại</option>
        {options.data?.map(d => <option key={d.code} value={d.code}>{d.code} · {d.name}</option>)}</select></label>
      <ApiState {...prices} />
      {lines.map((line, i) => <fieldset key={i}><legend>Linh kiện {i+1}</legend>
        <label>Giá niêm yết<select value={line.publicContentId || ''} onChange={e => changeLine(i, { publicContentId: Number(e.target.value) })}>
          <option value="">Khoản mục để quản trị viên chốt giá</option>{prices.data?.filter(d => d.replacementPriceVnd != null).map(d => <option key={d.id} value={d.id}>{d.title} · {d.replacementPriceVnd} VND</option>)}</select></label>
        {!line.publicContentId && <><label>Loại khoản mục<select value={line.kind ?? 'COMPONENT'} onChange={e => changeLine(i, { kind: e.target.value })}>{['DEVICE', 'COMPONENT', 'LABOR', 'TRAVEL'].map(kind => <option key={kind} value={kind}>{displayStatus(kind)}</option>)}</select></label><label>Tên khoản mục<input required maxLength={200} value={line.name ?? ''} onChange={e => changeLine(i, { name: e.target.value })} /></label></>}
        <label>Số lượng<input type="number" required min="1" max="1000" value={line.quantity || ''} onChange={e => changeLine(i, { quantity: Number(e.target.value) })} /></label>
        <p>Quản trị viên xác định phạm vi bảo hành.</p>
        <label>Lý do tính phí hoặc bảo hành<input required maxLength={1000} value={line.reason} onChange={e => changeLine(i, { reason: e.target.value })} /></label>
        <button type="button" onClick={() => setLines(lines.filter((_, index) => index !== i))}>Xóa linh kiện</button></fieldset>)}
      <button type="button" disabled={lines.length >= 100} onClick={() => setLines([...lines, { publicContentId: 0, quantity: 1, warranty: false, reason: '' }])}>Thêm linh kiện có giá</button>
      <button type="button" disabled={lines.length >= 100} onClick={() => setLines([...lines, { publicContentId: 0, kind: 'LABOR', name: '', quantity: 1, warranty: false, reason: '' }])}>Thêm công sửa chữa hoặc đi lại</button>
      <button disabled={options.loading || !!options.error || prices.loading || !!prices.error}>Gửi phương án dịch vụ</button></fieldset></form>}
    {open && canReview && latest?.status === 'PROPOSED' && <ServiceQuoteReview key={latest.id} plan={latest} busy={busy || blocked} submit={body => submit(decisionPath + '/review', body)} />}
    {open && canConfirm && latest?.status === 'AWAITING_OWNER' && Number(latest.totalVnd) > 0 && !plans.loading && !plans.error && <ServiceQuoteDecision key={`${latest.id}:${latest.version}:${job.revision}:${decisionEpoch}`} plan={latest} busy={busy || blocked} submit={body => submit(decisionPath + '/owner-decision', body)} />}
    {latest && <ServiceSupplyPanel job={job} plan={latest} canWork={canWork} canReview={canReview} onUpdated={onUpdated}>
      {supplyState => open && canWork && !['EXECUTED', 'APPLIED', 'SUPERSEDED', 'REJECTED'].includes(latest.status) && <ServiceExecutionForm key={latest.id} job={job} plan={latest} supplies={supplyState} busy={busy || blocked || supplyState.blocked} submit={body => submit(decisionPath + '/execute', body)} />}
    </ServiceSupplyPanel>}
    {children?.(latest?.status === 'EXECUTED', latest)}
  </section>
}
