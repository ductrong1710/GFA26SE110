import ServiceJobAssignmentForm from '../../service-jobs/components/ServiceJobAssignmentForm'
import { useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { PageHeader, SectionCard, StatusBadge } from '../../../shared/ui'
import { displayTime, displayVietnameseTime } from '../../../shared/utils/display'
import { listPath, positiveId, unidentifiedDevice, symptoms } from '../utils/incidentIntake.js'

export function IncidentDetail({ id, parents }) {
  const { can, user, activeRole } = useAuth()
  const { state, search } = useLocation()
  const [notice, setNotice] = useState('')
  const query = useApiQuery(`incident:${user?.id}:${activeRole}:${id}`, signal => api.request('/api/device-incidents/' + id, { signal }), positiveId(id))
  const selected = query.data
  const error = !positiveId(id) ? { message: 'Mã hồ sơ sự cố không hợp lệ.' }
    : query.error?.status === 403 ? { message: 'Bạn không có quyền xem hồ sơ sự cố này.' }
    : query.error?.status === 404 ? { message: 'Không tìm thấy hồ sơ sự cố.' } : query.error
  return <><PageHeader title={'Sự cố #' + id} breadcrumbs={parents} />
    <ApiState vietnamese loading={query.loading} error={error} reload={positiveId(id) ? query.reload : undefined} />
    {selected && state?.savedId === selected.id && <p role="status" className="management-success">Đã gửi báo cáo sự cố #{selected.id}.</p>}
    {notice && <p role="status">{notice}</p>}
    {selected && <SectionCard title={`Sự cố thiết bị #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <dl><dt>Thiết bị khi báo sự cố</dt><dd>{selected.deviceCode || selected.installedDevice?.serial || unidentifiedDevice}</dd><dt>Nông trại</dt><dd>#{selected.farmId}</dd>
        <dt>Người báo cáo</dt><dd>Người dùng #{selected.reporterId}</dd><dt>Thời điểm báo cáo</dt><dd>{displayTime(selected.reportedAt)}</dd></dl>
      {selected.installedDevice && <p>{selected.installedDevice.name} · {selected.installedDevice.sku} · {selected.installedDevice.serial} · {selected.installedDevice.farmName}
        {' · '}{selected.installedDevice.zoneName || 'Cấp nông trại'} · Hợp đồng #{selected.installedDevice.rentalContractId}</p>}
      <p style={{ whiteSpace: 'pre-wrap' }}>{selected.description}</p>
      {(selected.reportedZoneId || selected.detectedAt || selected.symptomCode || selected.reportedImpact) && <dl className="management-detail-grid">
        {selected.reportedZoneId && <div><dt>Khu vực quan sát</dt><dd>#{selected.reportedZoneId}</dd></div>}
        {selected.symptomCode && <div><dt>Loại triệu chứng</dt><dd>{symptoms[selected.symptomCode] ?? selected.symptomCode}</dd></div>}
        {selected.detectedAt && <div><dt>Thời điểm phát hiện (giờ Việt Nam)</dt><dd>{displayVietnameseTime(selected.detectedAt)}</dd></div>}
        {selected.reportedImpact && <div><dt>Tác động ghi nhận</dt><dd style={{ whiteSpace: 'pre-wrap' }}>{selected.reportedImpact}</dd></div>}
      </dl>}
      {selected.missionId != null && <p><Link to={`/app/missions/${selected.missionId}`}>Nhiệm vụ liên kết #{selected.missionId}</Link></p>}
      <EvidenceImages images={selected.images} />
      {selected.serviceJobId && <Link to={`/app/service-jobs/${selected.serviceJobId}`}
        state={{ serviceJobParent: { to: listPath + '/' + selected.id + search, label: 'Sự cố #' + selected.id } }}>Xem công việc dịch vụ #{selected.serviceJobId}</Link>}
      {can(P.SERVICE_JOBS_MANAGE) && selected.status === 'OPEN' && !selected.serviceJobId && <ServiceJobAssignmentForm key={selected.id} incidentId={selected.id}
        needsDevice={selected.rentalDeviceAssignmentId == null && !selected.installedDevice}
        onSaved={job => {
          query.replaceData({ ...selected, serviceJobId: job.id })
          setNotice(`Công việc dịch vụ #${job.id} đã tạo.`)
        }} />}
    </SectionCard>}
  </>
}
