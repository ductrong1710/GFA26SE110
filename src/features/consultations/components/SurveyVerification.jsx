import { useState } from 'react'
import { DataTable, StatusBadge } from '../../../shared/ui'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { displayVietnameseTime as time } from '../../../shared/utils/display'

const labels = { VERIFIED: 'Đã xác minh', DIFFERENT: 'Có sai lệch', UNAVAILABLE: 'Không thể xác minh' }
const impacts = { NONE: 'Không ảnh hưởng', SCOPE: 'Phạm vi thuê', INSTALLATION: 'Khả năng lắp đặt', OPERATION: 'Khả năng vận hành' }

export function VerificationTable({ verification, edit, clientPageSize, installationTable = false, technicianStatus = false }) {
  const checks = verification?.checks ?? []
  const results = new Map((verification?.results ?? []).map(result => [result.id, result]))
  const required = checks.filter(row => row.required)
  if (!checks.length) return null
  const completed = required.filter(row => results.has(row.id)).length
  return <>
    {edit && <p role="status" className={installationTable ? 'installation-verification-count' : undefined}>
      {completed}/{required.length} mục bắt buộc đã xử lý
      {installationTable && required.length > 0 &&
        <progress aria-label="Tiến độ xác minh" value={completed} max={required.length} />}
    </p>}
    <DataTable vietnamese caption="Thông tin cần xác minh" rows={checks}
      className={installationTable ? 'installation-verification-table' : ''}
      clientPageSize={installationTable && checks.length <= clientPageSize ? 0 : clientPageSize} columns={[
      { key: 'scope', header: 'Phạm vi' }, { key: 'title', header: 'Nội dung cần xác minh' },
      { key: 'surveyValue', header: 'Khảo sát của AE', render: value => value || 'Chưa ghi nhận' },
      { key: 'actual', header: 'Kết quả thực tế', render: (_, row) => {
        const result = results.get(row.id)
        return result ? <>
          <p>{result.actual || '—'}</p>{result.note && <p>{result.note}</p>}
          {result.impact && <p>{impacts[result.impact]}</p>}
          <small>KTV #{result.verifiedBy} · {time(result.verifiedAt)}</small>
          {!!result.images?.length && <EvidenceImages vietnamese images={result.images} />}
        </> : '—'
      } },
      { key: 'status', header: 'Trạng thái', render: (_, row) => {
        const result = results.get(row.id)
        const label = result ? (technicianStatus && result.outcome === 'VERIFIED' ? 'Đúng theo AE' : labels[result.outcome])
          : technicianStatus && row.required ? 'Chưa xác minh'
          : row.verifiedBySurvey ? 'AE đã xác minh' : row.required ? 'Chưa xác minh' : 'Tham khảo'
        if (!installationTable && edit && row.kind !== 'boundary') {
          return <button className="app-ui-button" type="button" onClick={() => edit(row, result)}
            aria-label={label + ' · ' + row.scope + ' · ' + row.title}>{label}</button>
        }
        const status = installationTable && result ? (result.outcome === 'VERIFIED' ? 'SUCCESS' : 'WARNING')
          : result?.outcome ?? (row.verifiedBySurvey ? 'SUCCESS' : row.required ? 'WARNING' : 'INFO')
        return <StatusBadge status={status}
          label={label} />
      } },
      ...(installationTable && edit ? [{ key: 'action', header: 'Thao tác', render: (_, row) => {
        if (row.kind === 'boundary') return '—'
        const result = results.get(row.id)
        const action = result ? 'Chỉnh sửa' : 'Xác minh'
        return <button type="button" className="app-ui-button" onClick={() => edit(row, result)}
          aria-label={action + ' · ' + row.scope + ' · ' + row.title}>{action}</button>
      } }] : []),
    ]} />
  </>
}

export function VerificationEditor({ row, result, save, pending, error }) {
  const [outcome, setOutcome] = useState(row.verifiedBySurvey && !row.confirmOnSite || result?.outcome === 'DIFFERENT' ? 'DIFFERENT' : 'VERIFIED')
  const [actual, setActual] = useState(result?.actual ?? '')
  const [impact, setImpact] = useState(result?.impact ?? 'NONE')
  const [images, setImages] = useState(result?.images ?? [])
  const [reading, setReading] = useState(false)
  const different = outcome === 'DIFFERENT'
  const cannotSave = pending || reading || images.length > 3 || (different && !actual.trim())
  return <form className="management-form" onSubmit={event => {
    event.preventDefault()
    if (cannotSave) return
    save({ id: row.id, outcome, actual: different ? actual.trim() : row.surveyValue?.trim() || null,
      note: result?.note, impact: different ? impact : null, images })
  }}>
    <p>{row.scope} · {row.title}</p>
    <p>Khảo sát của AE: {row.surveyValue || 'Chưa ghi nhận'}</p>
    <label>Kết quả<select value={outcome} onChange={event => setOutcome(event.target.value)}>
      {(!row.verifiedBySurvey || row.confirmOnSite) && <option value="VERIFIED">Xác minh</option>}
      <option value="DIFFERENT">Có sai lệch</option>
    </select></label>
    {different && <label>Thông tin thực tế<textarea required maxLength={2000}
      value={actual} onChange={event => setActual(event.target.value)} /></label>}
    {different && <label>Ảnh hưởng<select value={impact} onChange={event => setImpact(event.target.value)}>
      {Object.entries(impacts).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
    </select></label>}
    <EvidenceImages vietnamese images={images} onChange={setImages} onBusyChange={setReading} />
    {images.length > 3 && <p role="alert">Mỗi mục có tối đa 3 ảnh minh chứng.</p>}
    {error && <p role="alert">{error}</p>}
    <button className="app-ui-button app-ui-button--primary" disabled={cannotSave}>Lưu kết quả</button>
  </form>
}
