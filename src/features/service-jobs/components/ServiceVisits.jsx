import { useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayTime, parseVietnamDateTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import ConsultationDraftGuard, { DraftGuardGroup } from '../../consultations/components/ConsultationDraftGuard'
import ServiceJobAssignmentForm from './ServiceJobAssignmentForm'
import { readDraft, writeDraft } from '../utils/serviceMaterialDraft'
import { PageHeader, SectionCard } from '../../../shared/ui'
import '../styles/service-visits.css'

const conditions = { installed: 'Đang lắp tại Farm', unused: 'Spare chưa dùng', damaged: 'Hư hỏng', missing: 'Chưa bàn giao' }
const progressFields = [
  ['completedWork', 'Việc đã làm và kết quả kiểm'], ['remainingWork', 'Hạng mục còn lỗi'],
  ['stopReason', 'Lý do dừng lượt'], ['materialsNeeded', 'Vật tư cần bổ sung (nếu có)'],
]

function useVisitDraft(key) {
  const [values, setValues] = useState(() => readDraft(key) ?? {})
  return [values, next => { setValues(next); writeDraft(key, Object.keys(next).length ? next : null) }]
}

function ProgressForm({ draftKey, jobId, submit, busy }) {
  const [draft, setDraft] = useVisitDraft(draftKey)
  const needs = draft.needs ?? []
  const catalogPath = '/api/service-jobs/' + jobId + '/material-requests/products'
  const catalog = useApiQuery(catalogPath, signal => api.request(catalogPath, { signal }), needs.length > 0)
  const products = catalog.data ?? []
  function updateNeed(index, fields) {
    setDraft({ ...draft, needs: needs.map((n, i) => i === index ? { ...n, ...fields } : n) })
  }
  const validNeeds = needs.every(n => products.some(p => p.productId === Number(n.productId)) &&
    Number.isInteger(Number(n.quantity)) && Number(n.quantity) > 0 && Number(n.quantity) <= 1000) &&
    new Set(needs.map(n => n.productId)).size === needs.length
  const proposed = draft.proposedAt ? parseVietnamDateTime(draft.proposedAt) : null
  const invalidDate = proposed && !(+proposed > Date.now())
  const valid = progressFields.slice(0, 3).every(([key]) => draft[key]?.trim()) && !invalidDate && validNeeds
  return <form className="management-form" onSubmit={async event => {
    event.preventDefault()
    if (valid && await submit('progress', { ...draft, proposedAt: proposed?.toISOString() ?? null,
      needs: needs.map(n => ({ productId: Number(n.productId), quantity: Number(n.quantity) })) })) setDraft({})
  }}>
    <ConsultationDraftGuard isDirty={() => Object.keys(draft).length > 0} busy={busy} guardSearch title="Tiến độ chuyến chưa lưu" />
    <fieldset className="management-form" disabled={busy}><legend>Kết thúc lượt còn việc</legend>
      {progressFields.map(([key, label]) => <label key={key}>{label}<textarea required={key !== 'materialsNeeded'} maxLength={2000}
        value={draft[key] ?? ''} onChange={e => setDraft({ ...draft, [key]: e.target.value })} /></label>)}
      {needs.map((n, index) => <div className="service-visit-need" key={index}>
        <label>SKU cần cấp<select required value={n.productId} onChange={e => updateNeed(index, { productId: e.target.value })}>
          <option value="">Chọn loại thiết bị</option>
          {products.map(p => <option key={p.productId} value={p.productId}
            disabled={needs.some((other, i) => i !== index && Number(other.productId) === p.productId)}>{p.title} · {p.sku}</option>)}
        </select></label>
        <label>Số lượng cần cấp<input type="number" required min="1" max="1000" value={n.quantity}
          onChange={e => updateNeed(index, { quantity: e.target.value })} /></label>
        <button type="button" className="app-ui-button" onClick={() => setDraft({ ...draft, needs: needs.filter((_, i) => i !== index) })}>Bỏ dòng</button>
      </div>)}
      {needs.length > 0 && <ApiState {...catalog} />}
      {needs.length > 0 && catalog.data && !products.length && <p>Danh mục chưa có SKU để cấp.</p>}
      <button type="button" className="app-ui-button" disabled={needs.length >= 100}
        onClick={() => setDraft({ ...draft, needs: [...needs, { productId: '', quantity: '1' }] })}>Thêm SKU cho chuyến sau</button>
      <label>Đề xuất quay lại (giờ Việt Nam)<input type="datetime-local" value={draft.proposedAt ?? ''}
        onChange={e => setDraft({ ...draft, proposedAt: e.target.value })} /></label>
      {invalidDate && <p role="alert">Chọn giờ quay lại trong tương lai.</p>}
      <button type="submit" className="app-ui-button" disabled={!valid}>Gửi tiến độ và bắt đầu về HQ</button>
    </fieldset>
  </form>
}

function ManifestForm({ visit, draftKey, submit, busy }) {
  const [draft, setDraft] = useVisitDraft(draftKey)
  const lines = visit.items.map(item => ({ deviceId: item.deviceId, note: draft[item.deviceId]?.note ?? '',
    disposition: item.disposition === 'installed' ? 'installed' : draft[item.deviceId]?.disposition ?? '' }))
  function update(line, change) { setDraft({ ...draft, [line.deviceId]: { ...line, ...change } }) }
  const needsNote = (line, index) => ['missing', 'damaged'].includes(line.disposition) ||
    line.disposition === 'installed' && visit.items[index].disposition !== 'installed'
  const valid = lines.every((line, index) => line.disposition && (!needsNote(line, index) || line.note.trim()))
  return <form className="management-form" onSubmit={async event => {
    event.preventDefault()
    if (valid && await submit('return', { items: lines })) setDraft({})
  }}>
    <ConsultationDraftGuard isDirty={() => Object.keys(draft).length > 0} busy={busy} guardSearch title="Bảng kê chưa lưu" />
    <fieldset className="management-form" disabled={busy}><legend>Bảng kê khi về HQ</legend>
      {!lines.length && <p>Lượt này chưa có serial đã xuất hoặc đã tháo.</p>}
      {visit.items.map((item, index) => <div key={item.deviceId} className="app-ui-stack">
        <label>{item.serial} · tình trạng<select required disabled={item.disposition === 'installed'}
          value={lines[index].disposition} onChange={e => update(lines[index], { disposition: e.target.value })}>
          <option value="">Chọn tình trạng</option>
          {Object.entries(conditions).filter(([value]) => item.disposition === 'installed' ? value === 'installed'
            : item.issueMovementId || ['damaged', 'missing'].includes(value)).map(([value, label]) =>
            <option key={value} value={value}>{label}</option>)}
        </select></label>
        {item.disposition !== 'installed' && <label>Hiện trạng {item.serial}<input maxLength={1000} value={lines[index].note}
          required={needsNote(lines[index], index)} onChange={e => update(lines[index], { note: e.target.value })} /></label>}
      </div>)}
      <button type="submit" className="app-ui-button" disabled={!valid}>Xác nhận đã về HQ</button>
    </fieldset>
  </form>
}

function ReceiveForm({ item, draftKey, submit, busy }) {
  const [draft, setDraft] = useVisitDraft(draftKey)
  const goodAllowed = item.issueMovementId && item.disposition !== 'damaged'
  const condition = draft.condition || (goodAllowed ? '' : 'damaged')
  return <form className="management-form" onSubmit={async event => {
    event.preventDefault()
    if (await submit('items/' + item.deviceId + '/receive', { condition, evidence: draft.evidence.trim() })) setDraft({})
  }}>
    <ConsultationDraftGuard isDirty={() => Object.keys(draft).length > 0} busy={busy} guardSearch title="Chứng từ kho chưa lưu" />
    <fieldset className="management-form" disabled={busy}><legend>Thực nhận {item.serial}</legend>
      <label>Tình trạng thực nhận<select required value={condition} onChange={e => setDraft({ ...draft, condition: e.target.value })}>
        <option value="">Chọn kết quả đối chiếu</option>
        {goodAllowed && <option value="good">Spare chưa dùng, đã kiểm tốt</option>}
        <option value="damaged">Hàng hỏng, chờ kiểm hoặc sửa</option>
      </select></label>
      <label>Chứng từ và kết quả đối chiếu<input required maxLength={900} value={draft.evidence ?? ''}
        onChange={e => setDraft({ ...draft, evidence: e.target.value })} /></label>
      <button className="app-ui-button" disabled={!condition || !draft.evidence?.trim()}>Xác nhận thực nhận</button>
    </fieldset>
  </form>
}

export default function ServiceVisits({ job, number, parent, jobUrl, userId, admin, technician, onUpdated, reloadJob }) {
  const { state } = useLocation()
  const path = '/api/service-jobs/' + job.id + '/visits'
  const query = useApiQuery(path + ':' + job.revision, signal => api.request(path, { signal }), Boolean(number))
  const visit = query.data?.find(v => v.number === number)
  const draftKey = ['visit', userId, job.id, number].join(':')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [conflict, setConflict] = useState(false)
  async function submit(action, fields) {
    if (busy || conflict) return false
    setBusy(true); setError('')
    try {
      const result = await api.request(path + '/' + number + '/' + action, {
        method: 'POST', body: { ...fields, expectedRevision: job.revision },
      })
      onUpdated(result)
      return true
    } catch (cause) {
      setError(cause.message)
      if (cause.status === 409 || cause.status === 403) setConflict(true)
      return false
    } finally { setBusy(false) }
  }
  function url(n) {
    const target = new URL(jobUrl, window.location.origin)
    target.searchParams.set('visit', String(n))
    return target.pathname + target.search
  }
  const current = number === job.visitNumber
  const staff = admin || technician
  return <DraftGuardGroup><PageHeader title="Chuyến dịch vụ"
    breadcrumbs={[parent, { to: jobUrl, label: 'Công việc #' + job.id, state }]} />
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    {(!number || query.data && !visit) && <p role="alert">Không tìm thấy lượt dịch vụ trong công việc này.</p>}
    {busy && <p role="status">Đang lưu…</p>}
    {error && <p role="alert">{error} {conflict && <button type="button" onClick={reloadJob}>Tải lại hồ sơ</button>}</p>}
    {visit && <SectionCard className="service-visit" title={'Chuyến dịch vụ · Lượt ' + visit.number}>
      <p>Công việc #{job.id} · Nông trại #{job.farmId} · {job.installationLocation} · Kỹ thuật viên #{visit.technicianId}</p>
      <p>{visit.departureAt && <>Rời trụ sở {displayTime(visit.departureAt)} · </>}Hẹn tại Farm {displayTime(visit.scheduledAt)} · Dự kiến về {displayTime(visit.scheduledEndAt)}</p>
      {query.data.length > 1 && <nav className="app-ui-actions" aria-label="Các lượt dịch vụ">{query.data.map(v =>
        v.number === number ? <strong aria-current="page" key={v.number}>Lượt {v.number}</strong>
          : <Link key={v.number} to={url(v.number)} state={state}>Lượt {v.number}</Link>)}</nav>}
      {visit.stoppedAt && <section aria-label="Tiến độ đã ghi"><h3>Tiến độ ngày {displayTime(visit.stoppedAt)}</h3>
        <dl>{progressFields.filter(([field]) => visit[field]).map(([field, label]) => <div key={field}><dt>{label}</dt><dd>{visit[field]}</dd></div>)}</dl>
        {visit.needs?.length > 0 && <ul aria-label="Vật tư cho chuyến sau">{visit.needs.map(n =>
          <li key={n.productId}>{n.title} · {n.sku} × {n.quantity}</li>)}</ul>}
        {visit.proposedAt && <p>Đề xuất quay lại {displayTime(visit.proposedAt)}</p>}</section>}
      {current && technician && !visit.returnedAt && ['IN_PROGRESS', 'REWORK'].includes(job.status) &&
        <ProgressForm jobId={job.id} key={draftKey} {...{ submit, busy: busy || conflict }} draftKey={draftKey + ':progress'} />}
      {current && technician && !visit.returnedAt && ['RETURNING_TO_HQ', 'REPORT_SUBMITTED', 'REPORT_DISPUTED', 'OWNER_CONFIRMED', 'CLOSED'].includes(job.status) &&
        <ManifestForm key={draftKey} visit={visit} submit={submit} busy={busy || conflict} draftKey={draftKey + ':manifest'} />}
      {visit.returnedAt && <section aria-label="Đã về HQ"><h3>Đã về HQ · {displayTime(visit.returnedAt)}</h3>
        {staff && !visit.items.length && <p>Bảng kê trống.</p>}
        {staff && visit.items.map(item => <section key={item.deviceId} aria-label={item.serial}>
          <h4>{item.serial} · {conditions[item.disposition]}</h4>
          <p>{item.issueMovementId ? 'Chứng từ xuất #' + item.issueMovementId : 'Serial lỗi đã tháo'}{item.note && ' · ' + item.note}</p>
          {item.receiptMovementId ? <p>Đã thực nhận · {displayTime(item.receivedAt)} · Quản trị viên #{item.receivedById} · Chứng từ #{item.receiptMovementId}
            {' · '}{item.receivedCondition === 'good' ? 'Spare tốt' : 'Hàng hỏng'} · {item.receiptEvidence}</p>
            : item.disposition !== 'installed' && (admin ? <ReceiveForm item={item} submit={submit} busy={busy || conflict} draftKey={draftKey + ':receive:' + item.deviceId} />
              : <p>Chờ Admin xác nhận thực nhận.</p>)}
        </section>)}</section>}
      {current && admin && visit.returnedAt && job.status === 'WAITING_FOLLOW_UP' &&
        <ServiceJobAssignmentForm job={job} followUp suggestedAt={visit.proposedAt} draftKey={draftKey + ':schedule'}
          onConflict={reloadJob} onSaved={onUpdated} />}
      <Link to={jobUrl} state={state}>Quay lại công việc #{job.id}</Link>
    </SectionCard>}
  </DraftGuardGroup>
}
