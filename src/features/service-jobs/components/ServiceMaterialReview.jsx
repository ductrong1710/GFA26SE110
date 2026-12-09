import { useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import { readDraft, writeDraft } from '../utils/serviceMaterialDraft'

export default function ServiceMaterialReview({ request, path, userId, jobId, onSaved, reload }) {
  const issuing = request.status === 'IssuePending'
  const version = request.versions.at(-1).version
  const key = ['review', userId, jobId, request.id, version, request.status].join(':')
  const [reason, setReason] = useState(() => readDraft(key)?.reason ?? '')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [needsRefresh, setNeedsRefresh] = useState(false)
  const [denied, setDenied] = useState(false)
  const locked = useRef(false)
  const mounted = useRef(true)
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])

  async function decide(event) {
    event.preventDefault()
    const action = event.nativeEvent.submitter?.value
    if (!['approve', 'return'].includes(action) || locked.current || needsRefresh || denied) return
    const approve = action === 'approve'
    if (!approve && !reason.trim()) { setError('Nhập lý do trả phiếu.'); return }
    locked.current = true
    setBusy(true)
    setError('')
    try {
      const result = await api.request(path + (issuing ? '/issue-review' : '/quantity-review'), {
        method: 'POST', retry: false, toast: false, body: { expectedVersion: version, approve, reason: reason.trim() },
      })
      writeDraft(key, null)
      if (mounted.current) onSaved(result)
    } catch (cause) {
      if (!mounted.current) return
      setError(cause.message)
      if (cause.status === 403) setDenied(true)
      // A timeout or a conflict can follow a committed decision. Read the record before enabling another write.
      if (!cause.status || cause.status === 403 || cause.status === 409 || cause.status >= 500) {
        setNeedsRefresh(true)
        try {
          const current = await api.request(path)
          if (!mounted.current) return
          if (current.revision !== request.revision || current.status !== request.status) writeDraft(key, null)
          onSaved(current)
          setNeedsRefresh(false)
        } catch (readError) {
          if (!mounted.current) return
          if (readError.status === 403 || readError.status === 404) reload()
          else setError('Chưa đọc được kết quả. Tải lại phiếu để kiểm tra quyết định.')
        }
      }
    } finally {
      locked.current = false
      if (mounted.current) setBusy(false)
    }
  }
  return <form className="management-form service-material-form" onSubmit={decide}>
    <ConsultationDraftGuard isDirty={() => Boolean(reason.trim()) || locked.current} busy={busy} guardSearch
      title="Rời phiếu vật tư?" message="Ghi chú chưa gửi được giữ trong thẻ này." />
    <fieldset disabled={busy || needsRefresh || denied}>
      <legend>{issuing ? 'Duyệt xuất kho' : 'Duyệt số lượng'}</legend>
      <p>{issuing ? 'Duyệt để xuất toàn bộ serial đã khai và ghi sổ kho.' : 'Duyệt để giữ lượng theo từng SKU. KTV sẽ khai serial sau bước này.'}</p>
      <label>Ghi chú quyết định (bắt buộc khi trả)<textarea maxLength={2000} value={reason} onChange={e => {
        setReason(e.target.value); writeDraft(key, e.target.value ? { reason: e.target.value } : null); setError('')
      }} /></label>
      <div className="app-ui-actions">
        <button className="app-ui-button app-ui-button--primary" type="submit" value="approve">{issuing ? 'Duyệt xuất serial' : 'Duyệt giữ số lượng'}</button>
        <button className="app-ui-button" type="submit" value="return">{issuing ? 'Trả danh sách serial' : 'Trả đề nghị số lượng'}</button>
      </div>
    </fieldset>
    {busy && <p role="status">Đang kiểm tra quyết định…</p>}
    {error && <p className="management-error" role="alert">{error}</p>}
    {needsRefresh && !busy && <button className="app-ui-button" type="button" onClick={reload}>Tải lại phiếu</button>}
  </form>
}
