import { useState } from 'react'
import { cultivationActivityLabels } from '../../../shared/constants/operationLabels'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { DataTable, TablePagination } from '../../../shared/ui'

export function CultivationActivityForm({ season, onSaved, onCancel }) {
  const [images, setImages] = useState([])
  const [reading, setReading] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  async function submit(event) {
    event.preventDefault()
    if (pending || reading) return
    const data = new FormData(event.currentTarget)
    const body = { expectedRevision: season.revision, date: data.get('date'), type: data.get('type'),
      description: data.get('description').trim(), costVnd: data.get('cost') === '' ? null : Number(data.get('cost')),
      notes: data.get('notes').trim() || null, images }
    setError('')
    setPending(true)
    try {
      onSaved(await api.request(`/api/crop-seasons/${season.id}/activities`, { method: 'POST', toastMessage: 'Đã lưu hoạt động canh tác.', body }))
    } catch (cause) { setError(cause.message) }
    finally { setPending(false) }
  }
  return <form onSubmit={submit}><fieldset className="management-form" disabled={pending || reading}>
    <legend>Ghi hoạt động canh tác</legend>
    <label>Ngày thực hiện<input required name="date" type="date" /></label>
    <label>Loại hoạt động<select name="type" required defaultValue=""><option value="">Chọn hoạt động</option>
      {Object.entries(cultivationActivityLabels).map(([code, label]) => <option key={code} value={code}>{label}</option>)}</select></label>
    <label>Mô tả<textarea name="description" required maxLength={4000} /></label>
    <label>Chi phí hoạt động (VNĐ)<input name="cost" type="number" min="0" step="0.01" /></label>
    <label>Ghi chú<textarea name="notes" maxLength={4000} /></label>
    <EvidenceImages images={images} onChange={setImages} onBusyChange={setReading} />
    {error && <p role="alert">{error}</p>}
    <button type="submit">Lưu hoạt động</button><button type="button" onClick={onCancel}>Hủy</button>
  </fieldset></form>
}

export default function CultivationLog({ season }) {
  const [page, setPage] = useState(1)
  const [activityId, setActivityId] = useState(null)
  const path = `/api/crop-seasons/${season.id}/activities`
  const log = useApiQuery(`${path}:${season.revision}:${page}`, signal => api.request(path, { query: { page }, signal }))
  const evidence = useApiQuery(`${path}:${activityId}:images`, signal => api.request(`${path}/${activityId}/images`, { signal }), activityId !== null)
  function changePage(next) { setActivityId(null); setPage(next) }
  return <section><h3>Nhật ký canh tác</h3>
    <ApiState loading={log.loading} error={log.error} reload={log.reload} />
    <DataTable caption="Hoạt động canh tác" rows={log.data?.items ?? []} loading={log.loading} columns={[
      { key: 'date', header: 'Ngày' }, { key: 'type', header: 'Hoạt động', render: type => cultivationActivityLabels[type] ?? 'Không xác định' }, { key: 'description', header: 'Mô tả' },
      { key: 'costVnd', header: 'Chi phí (VNĐ)' }, { key: 'notes', header: 'Ghi chú' }, { key: 'userId', header: 'Người ghi nhận' },
      { key: 'imageCount', header: 'Minh chứng', render: (count, row) => count > 0
        ? <button onClick={() => setActivityId(row.id)} aria-label={`Xem ảnh của hoạt động #${row.id}`}>Xem ảnh ({count})</button> : '—' },
    ]} footer={(log.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={log.data?.pagination?.totalPages} pageSize={log.data?.pagination?.pageSize} totalItems={log.data?.pagination?.totalItems} onPageChange={changePage} disabled={log.loading} label="Phân trang hoạt động canh tác" />} />
    {activityId !== null && <section><h4>Minh chứng của hoạt động #{activityId}</h4><ApiState loading={evidence.loading} error={evidence.error} reload={evidence.reload} />
      <EvidenceImages images={evidence.data ?? []} /><button onClick={() => setActivityId(null)}>Đóng ảnh</button></section>}
  </section>
}
