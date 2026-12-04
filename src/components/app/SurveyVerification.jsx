import { useState } from 'react'
import { DataTable, StatusBadge } from './ui'
import EvidenceImages from './EvidenceImages'
import { displayVietnameseTime as time } from '../../utils/display'

const labels = { VERIFIED: 'Đã xác minh', DIFFERENT: 'Có sai lệch', UNAVAILABLE: 'Không thể xác minh' }
const impacts = { NONE: 'Không ảnh hưởng', SCOPE: 'Phạm vi thuê', INSTALLATION: 'Khả năng lắp đặt', OPERATION: 'Khả năng vận hành' }

export function VerificationTable({ verification, edit }) {
  const checks = verification?.checks ?? []
  const results = new Map((verification?.results ?? []).map(result => [result.id, result]))
  const required = checks.filter(row => row.required)
  if (!checks.length) return null
  return <>
    {edit && <p role="status">{required.filter(row => results.has(row.id)).length}/{required.length} mục bắt buộc đã xử lý</p>}
    <DataTable vietnamese caption="Thông tin cần xác minh" rows={checks} columns={[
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
        return <StatusBadge status={result?.outcome ?? 'INFO'} label={result ? labels[result.outcome]
          : row.verifiedBySurvey ? 'AE đã xác minh' : row.required ? 'Chưa xác minh' : 'Tham khảo'} />
      } },
      ...(edit ? [{ key: 'edit', header: 'Thao tác', render: (_, row) => row.kind === 'boundary'
        ? (row.required ? 'Cập nhật trong phần ranh giới' : 'Ranh giới chính thức')
        : <button className="app-ui-button" type="button" onClick={() => edit(row, results.get(row.id))}>
          {row.verifiedBySurvey && !row.confirmOnSite ? 'Ghi nhận sai lệch' : 'Cập nhật kết quả'}
        </button> }] : []),
    ]} />
  </>
}

export function VerificationEditor({ row, result, save, pending, error }) {
  const [outcome, setOutcome] = useState(result?.outcome ?? (row.verifiedBySurvey && !row.confirmOnSite ? 'DIFFERENT' : 'VERIFIED'))
  const [actual, setActual] = useState(result?.actual ?? '')
  const [note, setNote] = useState(result?.note ?? '')
  const [impact, setImpact] = useState(result?.impact ?? 'NONE')
  const [images, setImages] = useState(result?.images ?? [])
  const [reading, setReading] = useState(false)
  return <form className="management-form" onSubmit={event => {
    event.preventDefault()
    save({ id: row.id, outcome, actual, note, impact: outcome === 'VERIFIED' ? null : impact, images })
  }}>
    <p>{row.scope} · {row.title}</p>
    <p>Khảo sát của AE: {row.surveyValue || 'Chưa ghi nhận'}</p>
    <label>Kết quả<select value={outcome} onChange={event => setOutcome(event.target.value)}>
      {Object.entries(labels).filter(([key]) => !row.verifiedBySurvey || row.confirmOnSite || key === 'DIFFERENT')
        .map(([key, label]) => <option key={key} value={key}>{label}</option>)}
    </select></label>
    {outcome === 'VERIFIED' && row.confirmOnSite && row.surveyValue ? <p>Xác nhận giữ nguyên: {row.surveyValue}</p> :
    <label>Thông tin thực tế<textarea required={outcome !== 'UNAVAILABLE'} maxLength={2000}
      value={actual} onChange={event => setActual(event.target.value)} /></label>}
    <label>{outcome === 'UNAVAILABLE' ? 'Lý do không thể xác minh' : outcome === 'DIFFERENT' && row.confirmOnSite ? 'Lý do thay đổi' : 'Ghi chú'}<textarea required={outcome === 'UNAVAILABLE' || outcome === 'DIFFERENT' && row.confirmOnSite}
      maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
    {outcome !== 'VERIFIED' && <label>Ảnh hưởng<select value={impact} onChange={event => setImpact(event.target.value)}>
      {Object.entries(impacts).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
    </select></label>}
    <EvidenceImages vietnamese images={images} onChange={setImages} onBusyChange={setReading} />
    {images.length > 3 && <p role="alert">Mỗi mục có tối đa 3 ảnh minh chứng.</p>}
    {error && <p role="alert">{error}</p>}
    <button className="app-ui-button app-ui-button--primary" disabled={pending || reading || images.length > 3}>Lưu kết quả</button>
  </form>
}
