import { useState } from 'react'
import { displayStatus } from '../../../shared/utils/vietnamese'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import { PaperGroup, readPaper } from '../../../shared/components/PaperEvidence'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import { displayTime, formatVnd } from '../../../shared/utils/display'

const evidenceFields = [
  ['signedAgreement', 'Biên bản thỏa thuận dịch vụ đã ký'],
  ['oldDeviceImages', 'Minh chứng số sê-ri thiết bị cũ'],
  ['newDeviceImages', 'Minh chứng số sê-ri thiết bị mới'],
]

export default function ServicePlan({ job, canWork, canReview, ownerView = false, onUpdated, children }) {
  const path = '/api/operations/service-jobs/' + job.id + (ownerView ? '/quotes' : '/plans')
  const plans = useApiQuery(path + ':' + job.revision, signal => api.request(path, { signal }))
  const latest = plans.data?.[0]
  const open = ['IN_PROGRESS', 'REWORK'].includes(job.status)
  const propose = open && canWork && plans.data && (!latest || ['REJECTED', 'APPLIED', 'SUPERSEDED'].includes(latest.status))
  const prices = useApiQuery('service-prices', signal => api.request('/api/public-components', { signal }), Boolean(propose))
  const options = useApiQuery('service-targets:' + job.id + ':' + job.revision, signal => listAll('/api/service-jobs/' + job.id + '/replacement-options', {}, signal), Boolean(propose && (!job.installedDevice || job.electronicAcceptance)))
  const [note, setNote] = useState('')
  const [target, setTarget] = useState('')
  const [lines, setLines] = useState([])
  const [planDrafts, setPlanDrafts] = useState({})
  const planDraft = planDrafts[latest?.id] ?? {}
  const evidence = planDraft.evidence ?? {}
  const needsHardwareCode = job.installedDevice?.kind !== 'SENSOR'
  function editPlanDraft(patch) {
    setPlanDrafts(previous => ({ ...previous, [latest.id]: { ...previous[latest.id], ...patch } }))
  }
  const [busy, setBusy] = useState(false)
  const [needsRefresh, setNeedsRefresh] = useState(false)
  const [error, setError] = useState('')
  const replacement = latest?.uavId || latest?.sensorNodeId || latest?.gatewayId
  const fields = job.electronicAcceptance ? [] : replacement ? evidenceFields : evidenceFields.slice(0, 1)
  const approvedPlan = open && latest?.status === 'APPROVED'
  const awaitsOwner = job.electronicAcceptance && approvedPlan && latest.totalVnd > 0 && latest.ownerApproved == null
  const withdraw = job.electronicAcceptance && approvedPlan && !latest?.removedAt && canReview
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
      if (latest) setPlanDrafts(previous => ({ ...previous, [latest.id]: {} }))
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
    submit(path, { note, lines, ...(device && { materialSerialId: device.materialSerialId, sensorNodeId: device.sensorNodeId, uavId: device.uavId, gatewayId: device.gatewayId }) })
  }
  const decisionPath = '/api/operations/service-plans/' + latest?.id
  const title = ownerView ? 'Báo giá sửa chữa' : 'Phương án dịch vụ'
  return <section aria-label={title}><h3>{title}</h3><ApiState {...plans} reload={plans.reload} />
    {ownerView && plans.data?.length === 0 && <p>Chưa có báo giá cần xác nhận.</p>}
    <ConsultationDraftGuard busy={busy} title="Phương án có thay đổi chưa gửi" isDirty={() =>
      Boolean(note.trim() || target || lines.length || Object.values(planDrafts).some(draft =>
        draft.note?.trim() || draft.hardware?.trim() || draft.latitude || draft.longitude || Object.values(draft.evidence ?? {}).some(images => images.length)))} />
    {error && <p role="alert">{error}</p>}
    {needsRefresh && <button className="app-ui-button" type="button" disabled={busy} onClick={refresh}>Đọc lại công việc và phương án hiện tại</button>}
    {plans.data?.map(plan => {
      const paper = readPaper(plan.evidenceJson)
      const article = <article key={plan.id}><h4>{ownerView ? 'Báo giá' : 'Phương án'} #{plan.id} · {plan.status === 'SUPERSEDED' ? 'Đã thu hồi' : ownerView && plan.status === 'APPROVED' ? 'Quản trị viên đã duyệt' : displayStatus(plan.status)}</h4><p>{plan.note}</p><p>{plan.reviewNote}</p>
        {readPaper(plan.priceLinesJson)?.map((line, i) => <div key={i}>
          <strong>{line.name}</strong>
          <p>Đơn giá khi lập {formatVnd(line.unitPriceVnd)} × {line.quantity} · {line.warranty ? 'Bảo hành' : 'Tính phí'}</p>
          <p>Lý do: {line.reason} · Thành tiền {formatVnd(line.totalVnd)}</p>
        </div>)}
        <p><strong>Tổng phương án đã lưu: {formatVnd(plan.totalVnd)}</strong></p>
        {planDrafts[plan.id]?.note && (plan.id !== latest?.id || !open || !['PROPOSED', 'APPROVED'].includes(plan.status)) &&
          <p>Ghi chú nháp của bản này: {planDrafts[plan.id].note} <button type="button" onClick={() =>
            setPlanDrafts(previous => ({ ...previous, [plan.id]: {} }))}>Bỏ ghi chú nháp</button></p>}
        {plan.ownerDecisionAt && <p>{plan.ownerApproved ? 'Chủ hợp đồng đã đồng ý' : 'Chủ hợp đồng đã từ chối'} · {displayTime(plan.ownerDecisionAt)} · Người dùng #{plan.ownerDecisionById}{plan.ownerDecisionNote && ' · ' + plan.ownerDecisionNote}</p>}
        {plan.materialSerialId && <><p>Thay {job.installedDevice?.serial ?? job.deviceCode} bằng <strong>{plan.spareCode}</strong>.</p>
          {plan.removedAt && <p>Đã tháo {displayTime(plan.removedAt)} · {plan.removalNote}</p>}
          {plan.installedAt && <p>Đã lắp {displayTime(plan.installedAt)} · {plan.status === 'APPLIED' ? 'Đã mở quyền vận hành' : 'Chờ nghiệm thu cuối'}</p>}
          {plan.checkedAt && <p>Đã kiểm {displayTime(plan.checkedAt)} · {plan.fieldVerification}</p>}</>}
        {evidenceFields.map(([key, label]) => paper?.[key]?.length > 0 && <div key={key}>{label}<EvidenceImages images={paper[key]} /></div>)}
      </article>
      if (plan.id === latest.id) return article
      return <details key={plan.id}><summary>{ownerView ? 'Báo giá trước' : 'Phương án trước'} #{plan.id} · {formatVnd(plan.totalVnd)}</summary>{article}</details>
    })}
    {propose && <form className="management-form" onSubmit={proposePlan}><fieldset disabled={busy || needsRefresh}><legend>Đề xuất công việc dịch vụ</legend>
      <label>Ghi chú phương án dịch vụ<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      {job.installedDevice && !job.electronicAcceptance ? <p>Ghi nhận sửa chữa theo hồ sơ ban đầu.</p>
        : <><ApiState {...options} /><label>Thiết bị thay thế<select value={target} onChange={e => setTarget(e.target.value)}><option value="">Giữ thiết bị hiện tại</option>
          {options.data?.map(d => <option key={d.code} value={d.code}>{d.code} · {d.name}</option>)}</select></label></>}
      {job.installedDevice && job.electronicAcceptance && options.data?.length === 0 && <p>Chưa có thiết bị thay thế cùng SKU đã duyệt xuất cho công việc này.</p>}
      <ApiState {...prices} />
      {lines.map((line, i) => <fieldset key={i}><legend>Linh kiện {i+1}</legend>
        <label>Giá niêm yết dự kiến<select required value={line.publicContentId || ''} onChange={e => changeLine(i, { publicContentId: Number(e.target.value) })}>
          <option value="">Chọn linh kiện có giá</option>{prices.data?.filter(d => d.replacementPriceVnd != null).map(d => <option key={d.id} value={d.id}>{d.title} · {formatVnd(d.replacementPriceVnd)}</option>)}</select></label>
        <label>Số lượng<input type="number" required min="1" max="1000" value={line.quantity || ''} onChange={e => changeLine(i, { quantity: Number(e.target.value) })} /></label>
        <label><input type="checkbox" checked={line.warranty} onChange={e => changeLine(i, { warranty: e.target.checked })} />Thuộc diện bảo hành</label>
        <label>Lý do tính phí hoặc bảo hành<input required maxLength={1000} value={line.reason} onChange={e => changeLine(i, { reason: e.target.value })} /></label>
        <button type="button" onClick={() => setLines(lines.filter((_, index) => index !== i))}>Xóa linh kiện</button></fieldset>)}
      <button type="button" disabled={lines.length >= 100} onClick={() => setLines([...lines, { publicContentId: 0, quantity: 1, warranty: false, reason: '' }])}>Thêm linh kiện có giá</button>
      <p>Tổng dự kiến: {formatVnd(estimatedTotal)}</p>
      <button className="app-ui-button app-ui-button--primary">Gửi phương án dịch vụ</button></fieldset></form>}
    {open && canReview && latest?.status === 'PROPOSED' && <form className="management-form" onSubmit={e => { e.preventDefault(); submit(decisionPath + '/review', { approve: e.nativeEvent.submitter?.value === 'approve', note: planDraft.note }) }}>
      <fieldset disabled={busy || needsRefresh}><label>Ghi chú duyệt phương án<textarea required maxLength={2000} value={planDraft.note ?? ''} onChange={e => editPlanDraft({ note: e.target.value })} /></label>
      <button className="app-ui-button app-ui-button--primary" value="approve">Duyệt phương án dịch vụ</button><button className="app-ui-button" value="return">Trả phương án dịch vụ</button></fieldset></form>}
    {!ownerView && awaitsOwner && <p>Chờ chủ hợp đồng đồng ý báo giá #{latest.id} trước khi thực hiện.</p>}
    {ownerView && awaitsOwner && <fieldset className="management-form" disabled={busy || needsRefresh}><legend>Phản hồi báo giá #{latest.id} · {formatVnd(latest.totalVnd)}</legend>
      <label>Ghi chú phản hồi báo giá<textarea maxLength={2000} value={planDraft.note ?? ''} onChange={e => editPlanDraft({ note: e.target.value })} /></label>
      <button className="app-ui-button app-ui-button--primary" type="button" onClick={() => submit(decisionPath + '/quote-response', { approve: true, note: planDraft.note })}>Đồng ý báo giá</button>
      <button className="app-ui-button" type="button" disabled={!planDraft.note?.trim()} onClick={() => submit(decisionPath + '/quote-response', { approve: false, note: planDraft.note })}>Từ chối báo giá</button>
    </fieldset>}
    {withdraw && <details><summary>Yêu cầu sửa phương án</summary><fieldset className="management-form" disabled={busy || needsRefresh}>
      <label>Lý do thu hồi<textarea maxLength={2000} value={planDraft.note ?? ''} onChange={e => editPlanDraft({ note: e.target.value })} /></label>
      <button className="app-ui-button" type="button" disabled={!planDraft.note?.trim()} onClick={() => submit(decisionPath + '/review', { approve: false, note: planDraft.note })}>Thu hồi để lập lại</button>
    </fieldset></details>}
    {canWork && approvedPlan && !awaitsOwner && latest.materialSerialId && <fieldset className="management-form" disabled={busy || needsRefresh}>
      <legend>{!latest.removedAt ? 'Tháo thiết bị cũ' : !latest.installedAt ? 'Lắp thiết bị thay thế' : 'Kiểm tra thiết bị đã lắp'}</legend>
      {!latest.removedAt ? <><label>Tình trạng, vị trí và người giữ thiết bị tháo<textarea required maxLength={2000} value={planDraft.note ?? ''}
        onChange={e => editPlanDraft({ note: e.target.value })} /></label>
        <button type="button" className="app-ui-button" disabled={!planDraft.note?.trim()} onClick={() => submit(decisionPath + '/execute',
          { replacementStep: 'remove', fieldNote: planDraft.note })}>Xác nhận đã tháo {job.installedDevice?.serial}</button></>
        : !latest.installedAt ? <form onSubmit={event => {
          event.preventDefault()
          submit(decisionPath + '/execute', { replacementStep: 'install',
            ...(needsHardwareCode && { hardwareCode: planDraft.hardware.trim() }),
            ...(planDraft.latitude && planDraft.longitude && { latitude: Number(planDraft.latitude), longitude: Number(planDraft.longitude) }) })
        }}>
          {needsHardwareCode ? <label>Mã phần cứng đã đăng ký<input required maxLength={100} value={planDraft.hardware ?? ''}
            onChange={e => editPlanDraft({ hardware: e.target.value })} /></label> : <p>Cảm biến dùng lại node và kênh của điểm lắp.</p>}
          <details><summary>Điều chỉnh tọa độ nếu điểm lắp thay đổi</summary>
            <label>Vĩ độ<input type="number" min="-90" max="90" step="any" required={Boolean(planDraft.longitude)} value={planDraft.latitude ?? ''}
              onChange={event => editPlanDraft({ latitude: event.target.value })} /></label>
            <label>Kinh độ<input type="number" min="-180" max="180" step="any" required={Boolean(planDraft.latitude)} value={planDraft.longitude ?? ''}
              onChange={event => editPlanDraft({ longitude: event.target.value })} /></label>
          </details>
          <button type="submit" className="app-ui-button" disabled={needsHardwareCode && !planDraft.hardware?.trim()}>Xác nhận đã lắp {latest.spareCode}</button></form>
        : <>{latest.awaitingAck && <div><p role="status">Đang chờ cả hai gateway xác nhận phiên bản cấu hình mới.</p>
            <button type="button" className="app-ui-button" onClick={plans.reload}>Kiểm tra lại xác nhận gateway</button></div>}
          {latest.sensorTest && <button type="button" className="app-ui-button" disabled={latest.awaitingAck} onClick={() => submit(decisionPath + '/execute',
            { replacementStep: 'test' })}>Chuẩn bị lần kiểm MF02</button>}
          <label>{latest.sensorTest ? 'Bằng chứng kiểm đạt MF02' : 'Biên bản kiểm thực địa MF02/KTV'}<textarea required maxLength={2000}
            value={planDraft.note ?? ''} onChange={e => editPlanDraft({ note: e.target.value })} /></label>
          <button type="button" className="app-ui-button" disabled={latest.awaitingAck || !planDraft.note?.trim()} onClick={() => submit(decisionPath + '/execute',
            { replacementStep: 'verify', fieldNote: planDraft.note })}>Xác minh kết quả kiểm</button></>}
    </fieldset>}
    {canWork && approvedPlan && !awaitsOwner && !latest.materialSerialId && <fieldset disabled={busy || needsRefresh}><legend>Ghi nhận công việc đã thống nhất</legend>
      {fields.map(([key, label]) => <PaperGroup key={latest.id + key} label={label} images={evidence[key]} onChange={images => setPlanDrafts(previous => {
        const draft = previous[latest.id] ?? {}
        return { ...previous, [latest.id]: { ...draft, evidence: { ...draft.evidence, [key]: images } } }
      })} />)}
      <button className="app-ui-button app-ui-button--primary" disabled={fields.some(([key]) => !evidence[key]?.length)} onClick={() => submit(decisionPath + '/execute', evidence)}>Ghi nhận thực hiện phương án</button></fieldset>}
    {children?.(latest?.status === 'EXECUTED', needsRefresh, conflict)}
  </section>
}
