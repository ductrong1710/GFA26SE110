import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import { SectionCard } from '../../../shared/ui'
import { parseVietnamDateTime } from '../../../shared/utils/display'

export function AdminActions({ row, run, busy }) {
  const offices = useApiQuery('rental-supplement-offices', signal => api.request('/api/site-visit-offices', { signal }))
  const [notes, setNotes] = useState('')
  function quote(event) {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    run('/quotes', { revision: row.revision, officeCode: values.get('office'),
      estimatedCompletion: parseVietnamDateTime(values.get('completion')).toISOString(),
      configurationRequired: values.has('configuration'),
      adjustedDistanceKm: values.get('km') ? Number(values.get('km')) : null, adjustmentReason: values.get('reason') || null })
  }
  return <SectionCard title="Lập báo phí dự kiến">
    <ApiState vietnamese {...offices} />
    <form className="management-form" onSubmit={quote}>
      <label>Cơ sở<select name="office" required defaultValue=""><option value="">Chọn cơ sở</option>
        {(offices.data ?? []).filter(x => x.coordinates).map(x => <option key={x.code} value={x.code}>{x.label}</option>)}
      </select></label>
      <label>Hoàn thành dự kiến (giờ Việt Nam)<input type="datetime-local" name="completion" required /></label>
      <label><input type="checkbox" name="configuration" /> Tính phí cấu hình và kiểm thử</label>
      <label>Khoảng cách một chiều điều chỉnh (km)<input name="km" type="number" min="0.001" step="0.001" /></label>
      <label>Lý do điều chỉnh khoảng cách<textarea name="reason" maxLength={1000} /></label>
      <button disabled={busy || offices.loading}>Gửi báo phí và giữ kho</button>
    </form>
    <div className="management-form">
      <label>Lý do trả lại hoặc từ chối<textarea value={notes} onChange={e => setNotes(e.target.value)} maxLength={1000} /></label>
      <button type="button" disabled={busy || !notes.trim()} onClick={() => run('/review', { revision: row.revision, reason: notes, reject: false })}>Yêu cầu điều chỉnh</button>
      <button type="button" disabled={busy || !notes.trim()} onClick={() => run('/review', { revision: row.revision, reason: notes, reject: true })}>Từ chối</button>
    </div>
  </SectionCard>
}
