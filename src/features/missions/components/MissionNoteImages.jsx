import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'

export default function MissionNoteImages({ missionId, noteId, count }) {
  const [open, setOpen] = useState(false)
  const query = useApiQuery(`mission-evidence:${missionId}:${noteId}`, signal =>
    api.get(`/api/missions/${missionId}/notes/${noteId}/images`, {}, signal), open)
  if (!count) return null
  return <div>
    {!open && <button type="button" className="app-ui-button" onClick={() => setOpen(true)}>Xem {count} ảnh minh chứng</button>}
    {open && <><ApiState loading={query.loading} error={query.error} reload={query.reload} /><EvidenceImages images={query.data ?? []} /></>}
  </div>
}
