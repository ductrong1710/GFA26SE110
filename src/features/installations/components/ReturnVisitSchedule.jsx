import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import JobAssignmentForm from './JobAssignmentForm'
import { SectionCard } from '../../../shared/ui'

export function ReturnVisitSchedule({ path, visible, job, view, report, canSchedule, onSaved }) {
  const [panel, setPanel] = useState('unopened')
  const endpoint = path + '/return-visit-suggestion'
  const query = useApiQuery(endpoint + ':' + view.revision,
    signal => api.request(endpoint, { signal, toast: false }), visible && panel === 'open')
  const { data } = query
  const suggestedAt = data?.status === 'suggested' && Number.isFinite(Date.parse(data.proposedReturnVisitAt))
    ? data.proposedReturnVisitAt : null
  function toggle(event) {
    const expanded = event.currentTarget.open
    if (expanded) query.reload()
    setPanel(expanded ? 'open' : 'closed')
  }
  return <div hidden={!visible}><SectionCard><details onToggle={toggle}>
    <summary>{canSchedule ? 'Gợi ý và lập lịch chuyến lắp đặt bổ sung' : 'Xem gợi ý giờ quay lại'}</summary>
    <ApiState {...query} />
    {!query.loading && !query.error && <p role="status">{suggestedAt
      ? 'Giờ đã thống nhất còn khả thi: ' + time(suggestedAt) + '.'
      : data?.status === 'needsScheduling'
        ? (data.reason || 'Chưa thể gợi ý giờ quay lại.') + ' Quản trị viên phụ trách kiểm tra lại lịch chuyến.'
        : 'Chưa có dữ liệu gợi ý giờ quay lại.'}</p>}
    {panel !== 'unopened' && canSchedule && <JobAssignmentForm key={view.revision}
      job={{ ...job, revision: view.revision }} requiresAcceptance vietnamese supplement
      lockAppointment={Boolean(view.supplementScope)} requestedInstallationAt={report?.proposedReturnVisitAt ?? null}
      suggestedReturnAt={suggestedAt} onSaved={onSaved} />}
  </details></SectionCard></div>
}
