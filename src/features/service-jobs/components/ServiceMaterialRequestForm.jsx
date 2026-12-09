import { useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import { parseSerials, readDraft, validateDraft, writeDraft } from '../utils/serviceMaterialDraft'
import '../../../shared/styles/management.css'

function newKey() {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), n => n.toString(16).padStart(2, '0')).join('')
}
function blankLine() { return { key: newKey(), productId: '', quantity: '1', codes: '' } }

export default function ServiceMaterialRequestForm({ userId, jobId, request, path, onSaved, reload }) {
  const latest = request?.versions.at(-1)
  const serialMode = ['QuantityApproved', 'IssueReturned'].includes(request?.status)
  const key = [userId, jobId, request?.id ?? 'new', latest?.version ?? 0, request?.status ?? 'new'].join(':')
  const [draft, setDraft] = useState(() => readDraft(key) ?? {
    requestId: newKey(), reason: latest?.reason ?? '',
    lines: latest?.lines.map(line => ({ key: newKey(), productId: line.productId, quantity: line.quantity,
      codes: line.serials.map(s => s.serial).join('\n') })) ?? [blankLine()],
  })
  const dirty = useRef(Boolean(draft.dirty))
  const sending = useRef(false)
  const [busy, setBusy] = useState(false)
  const [attempted, setAttempted] = useState(false)
  const [problem, setProblem] = useState('')
  const [conflict, setConflict] = useState(false)
  const [existing, setExisting] = useState(null)
  const catalog = useApiQuery(path + '/products', signal => api.request(path + '/products', { signal }), !serialMode)
  const products = catalog.data ?? []
  const errors = attempted ? validateDraft(draft, products, serialMode) : {}
  const unavailable = !serialMode && !products.length
  function update(fields) {
    const next = { ...draft, ...fields, dirty: true }
    dirty.current = true
    setDraft(next)
    writeDraft(key, next)
    setProblem('')
  }
  function updateLine(index, fields) {
    update({ lines: draft.lines.map((line, i) => i === index ? { ...line, ...fields } : line) })
  }
  async function submit(event) {
    event.preventDefault()
    if (sending.current || unavailable || conflict) return
    setAttempted(true)
    if (Object.keys(validateDraft(draft, products, serialMode)).length) return
    sending.current = true
    setBusy(true)
    setProblem('')
    let target = path
    let body
    if (serialMode) {
      target += '/' + request.id + '/serials'
      body = { expectedVersion: latest.version + (request.status === 'IssueReturned' ? 1 : 0),
        serials: draft.lines.flatMap(line => parseSerials(line.codes).map(serial => ({ productId: line.productId, serial }))) }
    } else {
      body = { reason: draft.reason.trim(), lines: draft.lines.map(line => ({ productId: Number(line.productId), quantity: Number(line.quantity) })) }
      if (request) {
        target += '/' + request.id + '/versions'
        body.expectedVersion = latest.version
      } else body.requestId = draft.requestId
    }
    try {
      const result = await api.request(target, { method: 'POST', body, toastMessage: 'Đã gửi phiếu vật tư.' })
      writeDraft(key, null)
      dirty.current = false
      sending.current = false
      onSaved(result)
    } catch (error) {
      setProblem(error.message)
      if (request && [403, 409].includes(error.status)) setConflict(true)
      if (!request && error.status === 409) {
        // A lost creation response followed by edits can conflict with an already committed request.
        try {
          let page = 1
          let result
          do {
            result = await api.request(path, { query: { page, pageSize: 100 } })
            const original = result.items.find(item => item.requestId === draft.requestId)
            if (original) {
              setExisting(original)
              setProblem('Phiếu này đã được ghi. Mở phiếu để kiểm tra nội dung đã gửi.')
              break
            }
            page++
          } while (page <= result.pagination.totalPages)
        } catch (lookupError) { setProblem(lookupError.message) }
      }
      if (error.status === 422) catalog.reload()
    } finally { sending.current = false; setBusy(false) }
  }
  return <form className="management-form service-material-form" noValidate onSubmit={submit}>
    <ConsultationDraftGuard isDirty={() => dirty.current || sending.current} guardSearch busy={busy}
      title="Rời phiếu vật tư?" message="Phiếu chưa gửi. Bản nháp được giữ trong thẻ này." />
    <ApiState {...catalog} />
    {!serialMode && catalog.data?.length === 0 && <p>Chưa có SKU đang hoạt động để đề nghị.</p>}
    <fieldset disabled={busy || unavailable || conflict || Boolean(existing)}>
      <legend>{serialMode ? 'Khai serial theo lượng đã giữ' : request ? 'Sửa đề nghị bị trả' : 'Vật tư cần cấp'}</legend>
      {!serialMode && <label>Lý do đề nghị<textarea maxLength={2000} required value={draft.reason}
        onChange={e => update({ reason: e.target.value })} aria-invalid={Boolean(errors.reason)} /></label>}
      {errors.reason && <p role="alert" className="management-error">{errors.reason}</p>}
      {draft.lines.map((line, i) => <div key={line.key} className="service-material-row">
        {serialMode ? <label>{latest.lines[i].title} · {line.quantity} serial
          <textarea value={line.codes} rows={3} placeholder="Mỗi dòng một serial" onChange={e => updateLine(i, { codes: e.target.value })}
            aria-invalid={Boolean(errors[i])} aria-describedby={errors[i] ? 'material-error-' + i : undefined} /></label>
          : <><label>SKU {i + 1}<select value={line.productId} onChange={e => updateLine(i, { productId: e.target.value })}
            aria-describedby={errors[i] ? 'material-error-' + i : undefined}>
            <option value="">Chọn vật tư</option>
            {line.productId && !products.some(p => p.productId === Number(line.productId)) &&
              <option value={line.productId} disabled>SKU #{line.productId} hiện không khả dụng</option>}
            {products.map(p => <option key={p.productId} value={p.productId}>{p.title}{p.sku ? ' · ' + p.sku : ''}</option>)}
          </select></label>
          <label>Số lượng {i + 1}<input type="number" min="1" step="1" value={line.quantity}
            aria-describedby={errors[i] ? 'material-error-' + i : undefined} onChange={e => updateLine(i, { quantity: e.target.value })} /></label>
          {draft.lines.length > 1 && <button type="button" className="app-ui-button" aria-label={'Xóa dòng ' + (i + 1)}
            onClick={() => update({ lines: draft.lines.filter((_, index) => i !== index) })}>Xóa dòng</button>}</>}
        {errors[i] && <p id={'material-error-' + i} role="alert" className="management-error">{errors[i]}</p>}
      </div>)}
      {!serialMode && <button type="button" className="app-ui-button" onClick={() => update({ lines: [...draft.lines, blankLine()] })}>Thêm vật tư</button>}
    </fieldset>
    {problem && <p role="alert" className="management-error">{problem}</p>}
    {conflict && <button type="button" className="app-ui-button" onClick={reload}>Đọc lại phiếu</button>}
    {existing && <button type="button" className="app-ui-button" onClick={() => {
      dirty.current = false
      writeDraft(key, null)
      onSaved(existing)
    }}>Mở phiếu đã ghi #{existing.id}</button>}
    <button className="app-ui-button app-ui-button--primary" disabled={busy || unavailable || conflict || Boolean(existing)}>
      {busy ? 'Đang gửi…' : serialMode ? 'Gửi danh sách serial' : request ? 'Gửi lại đề nghị' : 'Gửi đề nghị'}</button>
  </form>
}
