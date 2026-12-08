import { displayStatus } from '../../utils/vietnamese.js'
import { useState } from 'react'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { PaperGroup, readPaper } from './PaperEvidence'
import EvidenceImages from './EvidenceImages'
import { formatVnd } from '../../utils/display'

const evidenceFields = [
  ['signedAgreement', 'Thỏa thuận dịch vụ đã ký'],
  ['oldDeviceImages', 'Ảnh số sê-ri thiết bị cũ'],
  ['newDeviceImages', 'Ảnh số sê-ri thiết bị mới'],
]

export default function ServicePlan({ job, canWork, canReview, onUpdated, children }) {
  const path = '/api/operations/service-jobs/' + job.id + '/plans'
  const plans = useApiQuery(path + ':' + job.revision, signal => api.request(path, { signal }))
  const latest = plans.data?.[0]
  const open = ['IN_PROGRESS', 'REWORK'].includes(job.status)
  const propose = open && canWork && plans.data && (!latest || ['REJECTED', 'APPLIED'].includes(latest.status))
  const prices = useApiQuery('service-prices', signal => api.request('/api/public-components', { signal }), Boolean(propose))
  const options = useApiQuery('service-targets:' + job.id + ':' + job.revision, signal => listAll('/api/service-jobs/' + job.id + '/replacement-options', {}, signal), Boolean(propose && !job.installedDevice))
  const [note, setNote] = useState('')
  const [target, setTarget] = useState('')
  const [lines, setLines] = useState([])
  const [planDrafts, setPlanDrafts] = useState({})
  const planDraft = planDrafts[latest?.id] ?? {}
  const evidence = planDraft.evidence ?? {}
  function editPlanDraft(patch) {
    setPlanDrafts(previous => ({ ...previous, [latest.id]: { ...previous[latest.id], ...patch } }))
  }
  const [busy, setBusy] = useState(false)
  const [needsRefresh, setNeedsRefresh] = useState(false)
  const [error, setError] = useState('')
  const replacement = latest?.uavId || latest?.sensorNodeId || latest?.gatewayId
  const fields = replacement ? evidenceFields : evidenceFields.slice(0, 1)
  const estimatedAmounts = lines.map(line => {
    const price = prices.data?.find(item => item.id === line.publicContentId)?.replacementPriceVnd
    if (price == null || !line.quantity) return null
    return line.warranty ? 0 : price * line.quantity
  })
  const estimatedTotal = estimatedAmounts.includes(null) ? null : estimatedAmounts.reduce((total, amount) => total + amount, 0)
  function conflict(err) {
    setError(err.message)
    setNeedsRefresh(true)
  }
  async function refresh() {
    setBusy(true)
    try {
      onUpdated(await api.request('/api/service-jobs/' + job.id))
      plans.reload()
      prices.reload()
      options.reload()
      setNeedsRefresh(false)
      setError('')
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  async function submit(endpoint, body) {
    if (busy || needsRefresh) return
    setBusy(true); setError('')
    let saved = false
    try {
      await api.request(endpoint, { method: 'POST', body: { expectedRevision: job.revision, ...body } })
      saved = true
      if (endpoint === path) { setNote(''); setLines([]); setTarget('') }
      onUpdated(await api.request('/api/service-jobs/' + job.id))
    } catch (err) {
      if (saved || err.status === 409) conflict(err)
      else setError(err.message)
    } finally { setBusy(false) }
  }
  function changeLine(i, patch) { setLines(lines.map((line, index) => index === i ? { ...line, ...patch } : line)) }
  function proposePlan(event) {
    event.preventDefault()
    const device = options.data?.find(row => row.code === target)
    if (target && !device) { setError('Chọn lại thiết bị thay thế còn khả dụng.'); return }
    submit(path, { note, lines, ...(device && { sensorNodeId: device.sensorNodeId, uavId: device.uavId, gatewayId: device.gatewayId }) })
  }
  const decisionPath = '/api/operations/service-plans/' + latest?.id
  return <section aria-label="Phương án dịch vụ"><h3>Phương án dịch vụ</h3><ApiState {...plans} />
    {error && <p role="alert">{error}</p>}
    {needsRefresh && <button className="app-ui-button" type="button" disabled={busy} onClick={refresh}>Đọc lại công việc và phương án hiện tại</button>}
    {plans.data?.map(plan => {
      const paper = readPaper(plan.evidenceJson)
      return <article key={plan.id}><h4>Phương án #{plan.id} · {displayStatus(plan.status)}</h4><p>{plan.note}</p><p>{plan.reviewNote}</p>
        {readPaper(plan.priceLinesJson)?.map((line, i) => <div key={i}>
          <strong>{line.name}</strong>
          <p>Đơn giá khi lập {formatVnd(line.unitPriceVnd)} × {line.quantity} · {line.warranty ? 'Bảo hành' : 'Tính phí'}</p>
          <p>Lý do: {line.reason} · Thành tiền {formatVnd(line.totalVnd)}</p>
        </div>)}
        <p><strong>Tổng phương án đã lưu: {formatVnd(plan.totalVnd)}</strong></p>
        {evidenceFields.map(([key, label]) => paper?.[key]?.length > 0 && <div key={key}>{label}<EvidenceImages images={paper[key]} /></div>)}
      </article>
    })}
    {propose && <form onSubmit={proposePlan}><fieldset disabled={busy || needsRefresh}><legend>Đề xuất công việc dịch vụ</legend>
      <label>Ghi chú phương án dịch vụ<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      {job.installedDevice ? <p>Thiết bị theo hợp đồng điện tử hiện hỗ trợ phương án sửa chữa.</p>
        : <><ApiState {...options} /><label>Thiết bị thay thế<select value={target} onChange={e => setTarget(e.target.value)}><option value="">Giữ thiết bị hiện tại</option>
          {options.data?.map(d => <option key={d.code} value={d.code}>{d.code} · {d.name}</option>)}</select></label></>}
      <ApiState {...prices} />
      {lines.map((line, i) => <fieldset key={i}><legend>Linh kiện {i+1}</legend>
        <label>Giá niêm yết dự kiến<select required value={line.publicContentId || ''} onChange={e => changeLine(i, { publicContentId: Number(e.target.value) })}>
          <option value="">Chọn linh kiện có giá</option>{prices.data?.filter(d => d.replacementPriceVnd != null).map(d => <option key={d.id} value={d.id}>{d.title} · {formatVnd(d.replacementPriceVnd)}</option>)}</select></label>
        <label>Số lượng<input type="number" required min="1" max="1000" value={line.quantity || ''} onChange={e => changeLine(i, { quantity: Number(e.target.value) })} /></label>
        <label><input type="checkbox" checked={line.warranty} onChange={e => changeLine(i, { warranty: e.target.checked })} />Thuộc phạm vi bảo hành</label>
        <label>Lý do tính phí hoặc bảo hành<input required maxLength={1000} value={line.reason} onChange={e => changeLine(i, { reason: e.target.value })} /></label>
        <button type="button" onClick={() => setLines(lines.filter((_, index) => index !== i))}>Xóa linh kiện</button></fieldset>)}
      <button type="button" disabled={lines.length >= 100} onClick={() => setLines([...lines, { publicContentId: 0, quantity: 1, warranty: false, reason: '' }])}>Thêm linh kiện có giá</button>
      <p>Tổng dự kiến: {formatVnd(estimatedTotal)}</p>
      <button>Gửi phương án dịch vụ</button></fieldset></form>}
    {open && canReview && latest?.status === 'PROPOSED' && <form onSubmit={e => { e.preventDefault(); submit(decisionPath + '/review', { approve: e.nativeEvent.submitter?.value === 'approve', note: planDraft.note }) }}>
      <fieldset disabled={busy || needsRefresh}><label>Ghi chú duyệt phương án<textarea required maxLength={2000} value={planDraft.note ?? ''} onChange={e => editPlanDraft({ note: e.target.value })} /></label>
      <button value="approve">Duyệt phương án dịch vụ</button><button value="return">Trả phương án dịch vụ</button></fieldset></form>}
    {open && canWork && latest?.status === 'APPROVED' && <fieldset disabled={busy || needsRefresh}><legend>Ghi nhận công việc đã thống nhất</legend>
      {fields.map(([key, label]) => <PaperGroup key={latest.id + key} label={label} images={evidence[key]} onChange={images => setPlanDrafts(previous => {
        const draft = previous[latest.id] ?? {}
        return { ...previous, [latest.id]: { ...draft, evidence: { ...draft.evidence, [key]: images } } }
      })} />)}
      <button disabled={fields.some(([key]) => !evidence[key]?.length)} onClick={() => submit(decisionPath + '/execute', evidence)}>Ghi nhận thực hiện phương án</button></fieldset>}
    {children?.(latest?.status === 'EXECUTED', needsRefresh, conflict)}
  </section>
}
