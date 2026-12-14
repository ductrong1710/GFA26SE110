import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { actualDuration, arrivalTiming } from '../../consultations/utils/siteVisitTime'
import { routeDistance } from '../../consultations/components/SiteVisitRouteMap'
import JobChecklist from './JobChecklist'

export default function TripChecklist({ job, trip }) {
  const [selected, setSelected] = useState(null)
  const { plan, departedAt, arrivedAt, installationStartedAt, installationCompletedAt } = trip
  const rows = [
    { id: 'depart', name: 'Khởi hành', done: Boolean(departedAt), active: !departedAt,
      reason: !departedAt && (job.progress?.instruction || 'Kiểm tra lịch trước khi xuất phát.'),
      facts: [
        ['Trụ sở', plan.officeName],
        ['Tuyến đi', routeDistance(plan.outboundMeters)],
        ['Xuất phát sớm nhất', time(plan.earliestDepartureAt)],
        ['Xuất phát muộn nhất', time(plan.latestDepartureAt)],
        ['Khởi hành thực tế', departedAt ? time(departedAt) : 'Chưa khởi hành'],
      ] },
    { id: 'arrive', name: 'Xác nhận đến nông trại', done: Boolean(arrivedAt), active: departedAt && !arrivedAt,
      facts: [
        ['Lịch hẹn', time(plan.appointmentAt)],
        ['Giờ đến thực tế', arrivedAt ? time(arrivedAt) : 'Chưa xác nhận'],
        ['Thời gian di chuyển', arrivedAt && departedAt && actualDuration(Date.parse(departedAt), Date.parse(arrivedAt))],
        ['So với lịch hẹn', arrivedAt && arrivalTiming(Date.parse(arrivedAt), Date.parse(plan.appointmentAt))],
      ] },
    { id: 'install', name: 'Bắt đầu lắp đặt', done: Boolean(installationStartedAt), active: arrivedAt && !installationStartedAt,
      facts: [
        ['Bắt đầu thực tế', installationStartedAt ? time(installationStartedAt) : 'Chưa bắt đầu'],
        ['Thời lượng dự kiến', plan.installationMinutes != null && plan.installationMinutes + ' phút'],
        ['Hoàn thành dự kiến', time(plan.expectedCompletionAt)],
        ['Hoàn thành thực tế', installationCompletedAt && time(installationCompletedAt)],
      ] },
  ]
  const step = rows.find(row => row.id === selected)
  const showImages = selected === 'arrive' && arrivedAt
  const path = '/api/installation-jobs/' + job.id + '/field-work/trips/' + trip.id + '/arrival-images'
  const images = useApiQuery(path, signal => api.request(path, { signal }), Boolean(showImages))

  return <>
    <JobChecklist title="Công tác tại nông trại" rows={rows} selected={selected} onSelect={setSelected} />
    {step && <ManagementDialog title={step.name} description={['Chuyến ' + trip.number, job.farmName].filter(Boolean).join(' · ')}
      onClose={() => setSelected(null)}>
      <div className="management-drawer-body">
        <dl className="site-work-progress__facts">
          {step.facts.filter(([, value]) => value).map(([label, value]) =>
            <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
        </dl>
        {step.reason && <p>{step.reason}</p>}
        {showImages && <section onCancel={event => event.stopPropagation()}>
          <ApiState vietnamese {...images} />
          {images.data && (images.data.length
            ? <EvidenceImages vietnamese arrivalUpload images={images.data} />
            : <p>Chuyến này chưa có ảnh đến nơi.</p>)}
        </section>}
      </div>
    </ManagementDialog>}
  </>
}
