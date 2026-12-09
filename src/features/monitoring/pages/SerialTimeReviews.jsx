import { useState } from 'react'
import '../../../shared/styles/admin-workspace.css'
import { Link, useLocation, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import { DataTable, EmptyState, PageHeader, SectionCard, TablePagination } from '../../../shared/ui'

const endpoint = '/api/sensor-readings/time-reviews'
const route = '/app/sensor-data/time-reviews'
const parent = { to: '/app/sensor-data', label: 'Dữ liệu cảm biến' }
const title = 'Đối soát thời điểm thu'

// Preserve the six fractional digits used by PostgreSQL when checking a removal boundary.
function microseconds(text) {
  const match = /^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,6}))?(Z|[+-]\d\d:\d\d)$/.exec(text ?? '')
  if (!match) return null
  const seconds = Date.parse(match[1] + match[3])
  return Number.isFinite(seconds) ? BigInt(seconds) * 1000n + BigInt((match[2] ?? '').padEnd(6, '0')) : null
}

function ReviewQueue() {
  const [params, setParams] = useSearchParams()
  const requested = Number(params.get('page') || '1')
  const page = Number.isSafeInteger(requested) && requested > 0 && requested <= 2147483647 ? requested : 1
  const query = useApiQuery(endpoint + ':' + page, signal => api.get(endpoint, { page, pageSize: 20 }, signal))
  const pagination = query.data?.pagination
  return <section className="app-ui"><PageHeader title={title} breadcrumbs={[parent]} description="Mẫu chờ xác minh tại các nông trại." />
    <DataTable rowKey="readingId" caption="Mẫu chờ đối soát" rows={query.data?.items ?? []} loading={query.loading}
      error={query.error?.message} errorAction={<button className="app-ui-button" onClick={query.reload}>Thử lại</button>}
      emptyState={<EmptyState title="Chưa có mẫu chờ đối soát." />} columns={[
        { key: 'serial', header: 'Sê-ri', render: (value, row) => <Link to={route + '/' + row.readingId + '?page=' + page}>{value ?? 'Mẫu #' + row.readingId}</Link> },
        { key: 'channelCode', header: 'Kênh' }, { key: 'farmId', header: 'Nông trại', render: (id, row) => '#' + id + ' · Khu vực #' + row.zoneId },
        { key: 'removedAt', header: 'Thời điểm tháo', render: value => <time dateTime={value}>{value}</time> },
      ]} footer={pagination && <TablePagination {...pagination} page={page} onPageChange={p => setParams({ page: String(p) })} />} />
  </section>
}

function ReviewDetail({ id }) {
  const { search } = useLocation()
  const query = useApiQuery(endpoint + '/' + id, signal => api.request(endpoint + '/' + id, { signal }))
  const [decision, setDecision] = useState('')
  const [evidence, setEvidence] = useState('')
  const [time, setTime] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const row = query.data
  const at = microseconds(time.trim())
  const validTime = row && at !== null && at >= microseconds(row.earliestCollectedAt) && at <= microseconds(row.latestCollectedAt) &&
    at >= microseconds(row.measuredAt) && at < microseconds(row.removedAt)
  const pending = row?.approved === null
  const canSave = pending && evidence.trim().length > 0 && (decision === 'reject' || decision === 'approve' && validTime)
  async function save(event) {
    event.preventDefault()
    if (!canSave || busy) return
    setBusy(true)
    setError('')
    try {
      const saved = await api.request(endpoint + '/' + id + '/decision', { method: 'PUT', retry: false,
        body: { approved: decision === 'approve', evidence: evidence.trim(), verifiedCollectedAt: decision === 'approve' ? time.trim() : null } })
      query.replaceData(saved)
      setDecision(''); setEvidence(''); setTime('')
    } catch (failure) {
      setError(failure.message)
      if (failure.status === 409) query.reload()
    } finally { setBusy(false) }
  }
  return <section className="app-ui"><PageHeader title={'Hồ sơ đối soát #' + id} breadcrumbs={[parent, { to: route + search, label: title }]} />
    <ApiState {...query} /><ConsultationDraftGuard title="Quyết định đối soát chưa lưu" busy={busy} isDirty={() => row?.approved == null && Boolean(decision || evidence || time)} />
    {error && <p role="alert">{error}</p>}
    {row && <><SectionCard title={row.serial ?? 'Số đo #' + id} description={'Nông trại #' + row.farmId + ' · Khu vực #' + row.zoneId + ' · Kênh ' + row.channelCode}>
      <dl className="farm-detail-grid">{[['Mã bản ghi nguồn', row.sourceRecordKey], ['Giá trị đo', row.value], ['Thời điểm đo', row.measuredAt],
        ['Thời điểm thu ước tính', row.originalCollectedAt], ['Thu sớm nhất', row.earliestCollectedAt],
        ['Thu muộn nhất', row.latestCollectedAt], ['Thời điểm tháo', row.removedAt]].map(([label, value]) =>
        <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
    </SectionCard>{pending ? <form className="management-form" onSubmit={save}><fieldset disabled={busy}><legend>Quyết định của quản trị viên</legend>
      <label>Kết quả<select value={decision} onChange={e => setDecision(e.target.value)}><option value="">Chọn kết quả</option>
        <option value="approve">Duyệt trên sê-ri gốc</option><option value="reject">Loại khỏi dữ liệu vận hành</option></select></label>
      {decision === 'approve' && <label>Thời điểm thu đã xác minh<input required value={time} onChange={e => setTime(e.target.value)}
        aria-invalid={Boolean(time && !validTime)} placeholder="2026-12-09T07:59:59.999999+07:00" /></label>}
      {decision === 'approve' && time && !validTime && <p role="alert">Nhập giờ có múi giờ, trong khoảng sai số, từ lúc đo và trước lúc tháo.</p>}
      <label>{decision === 'reject' ? 'Lý do loại mẫu' : 'Bằng chứng MF02/KTV'}<textarea required maxLength={2000} value={evidence} onChange={e => setEvidence(e.target.value)} /></label>
      <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!canSave || busy}>Lưu quyết định</button>
    </fieldset></form> : <SectionCard title={row.approved ? 'Đã duyệt trên sê-ri gốc' : 'Đã loại khỏi dữ liệu vận hành'}>
      {row.approved && <p>Giờ thu đã xác minh {row.verifiedCollectedAt}</p>}<p>{row.evidence}</p><p>Quản trị viên #{row.reviewedById} · {row.reviewedAt}</p>
    </SectionCard>}</>}
  </section>
}

export default function SerialTimeReviews() {
  const { readingId } = useParams()
  return readingId ? <ReviewDetail key={readingId} id={readingId} /> : <ReviewQueue />
}
