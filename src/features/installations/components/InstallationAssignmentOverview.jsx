import { isSupplementPending } from '../utils/supplementStatus'
import { useState } from 'react'
import { SectionCard } from '../../../shared/ui'
import Icon from '../../../shared/components/Icon'
import { displayVietnameseTime } from '../../../shared/utils/display'
import InstallationSurveyModal from './InstallationSurveyModal'
import '../styles/installation-assignment-overview.css'

function AssignmentFacts({ items, className }) {
  return <dl className={className}>{items.map(({ key, label, children }) =>
    <div key={key}><dt>{label}</dt><dd>{children}</dd></div>)}</dl>
}

export function InstallationResponse({ deadline, seconds, allowed, pending, onAccept, onDecline }) {
  const remaining = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60]
    .map(unit => String(unit).padStart(2, '0')).join(':')
  return <SectionCard className="installation-overview-response" title={<><Icon name="userCheck" size={16} /> Phản hồi công việc</>}>
    <div className="installation-response-row">
      {deadline ? <dl className="installation-response-timing">
        <div><dt>Hạn tiếp nhận</dt><dd><time dateTime={deadline}>{displayVietnameseTime(deadline)}</time></dd></div>
        <div><dt>Thời gian còn lại</dt><dd role="timer">{remaining}</dd></div>
      </dl> : <p>Chưa có thông tin hạn tiếp nhận.</p>}
      {allowed && <div className="app-ui-actions installation-response-actions">
        <button type="button" className="app-ui-button" disabled={pending} onClick={onDecline}>Từ chối</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending} onClick={onAccept}>Chấp nhận</button>
      </div>}
    </div>
    {deadline && !seconds && <p role="status">Đã hết hạn tiếp nhận. Chờ quản trị viên phân công lại.</p>}
  </SectionCard>
}

export default function InstallationAssignmentOverview({ job, farm, response, children }) {
  const [surveyOpen, setSurveyOpen] = useState(false)
  const survey = job.survey
  const email = survey?.email?.trim()
  const address = survey?.address?.trim() || job.farmLocation?.trim()
  const isMapsLink = /^https:\/\/(?:maps\.app\.goo\.gl\/[\w-]+\/?$|(?:www\.)?google\.com(?:\.vn)?\/maps(?:[/?]|$))/.test(address)
  const mapsUrl = address && (isMapsLink ? address : 'https://www.google.com/maps/search/?api=1&query=' + encodeURIComponent(address))
  const start = Date.parse(job.scheduledAt)
  const installationMinutes = job.trip?.installationMinutes
  const installationDuration = Number.isFinite(installationMinutes) ? installationMinutes + ' phút' : 'Chưa có dữ liệu'
  const note = (job.history ?? []).reduce((latest, item) =>
    ['ASSIGNED', 'REASSIGNED'].includes(item.action) && (!latest || Date.parse(item.createdAt) >= Date.parse(latest.createdAt))
      ? item : latest, null)?.note?.trim()
  const zones = survey?.zones
  const lines = Array.isArray(job.lines) ? job.lines.filter(line => Number.isSafeInteger(line.quantity) && line.quantity > 0) : null
  const quantity = lines?.reduce((total, line) => total + line.quantity, 0)
  const types = lines && new Set(lines.map(line => line.deviceType?.trim()).filter(Boolean))
  const describe = (key, label, value) => ({ key, label, children: value })

  return <div className="app-ui installation-assignment-overview">
    <div className="installation-overview-grid">
      <SectionCard className="installation-overview-contact" title="Thông tin khách hàng">
        <AssignmentFacts className="installation-overview-facts" items={[
          describe('name', 'Khách hàng', survey?.customerName || 'Chưa có thông tin khách hàng'),
          ...(survey?.phone ? [describe('phone', 'Điện thoại', <a href={'tel:' + survey.phone}>{survey.phone}</a>)] : []),
          describe('email', 'Email', email ? <a href={'mailto:' + email}>{email}</a> : 'Chưa cung cấp'),
          describe('address', 'Địa điểm lắp đặt', isMapsLink ? farm : address || 'Chưa có địa chỉ'),
        ]} />
        <div className="app-ui-actions installation-overview-location-actions">
          {mapsUrl && <a className="app-ui-button" href={mapsUrl} target="_blank" rel="noreferrer">Google Maps</a>}
          {survey ? <button type="button" className="app-ui-button" onClick={() => setSurveyOpen(true)}>Xem hồ sơ khảo sát AE</button> : <span>Chưa có hồ sơ khảo sát.</span>}
        </div>
      </SectionCard>
      <SectionCard title="Lịch lắp đặt">
        <AssignmentFacts className="installation-overview-facts" items={[
          describe('day', 'Ngày và giờ hẹn', isSupplementPending(job) ? 'Đang sắp xếp lịch mới' : Number.isFinite(start) ? displayVietnameseTime(job.scheduledAt) : 'Chưa có lịch'),
          ...(!isSupplementPending(job) ? [describe('duration', 'Thời gian dự kiến', installationDuration)] : []),
          ...(!isSupplementPending(job) && Number.isFinite(Date.parse(job.scheduledEndAt)) ? [describe('end', 'Kết thúc dự kiến', displayVietnameseTime(job.scheduledEndAt))] : []),
          ...(!response && Number.isFinite(Date.parse(job.acceptanceDeadlineAt)) ? [describe('deadline', 'Hạn tiếp nhận', displayVietnameseTime(job.acceptanceDeadlineAt))] : []),
        ]} />
        {job.visits?.length > 1 || isSupplementPending(job) ? <ol>{job.visits?.map(visit => <li key={visit.number}>
          <strong>Lắp đặt lần {visit.number}</strong> · {displayVietnameseTime(visit.appointmentAt)} · {visit.completed ? 'Đã thực hiện' : 'Đã xác nhận lịch'}
        </li>)}</ol> : null}
        <div className="installation-overview-section">
          <h3>Tóm tắt khối lượng</h3>
          <AssignmentFacts className="installation-overview-metrics" items={[
            describe('zones', 'Số khu vực', zones ? new Set(zones.map(zone => zone.surveyZoneId).filter(id => Number.isInteger(id) && id > 0)).size : 'Chưa có dữ liệu'),
            describe('quantity', 'Thiết bị cần lắp', quantity ?? 'Chưa có dữ liệu'),
            ...(types?.size ? [describe('types', 'Loại thiết bị', types.size)] : []),
            ...(job.status === 'PENDING_ACCEPTANCE' ? [describe('stage', 'Giai đoạn', 'Tiếp nhận')] : []),
          ]} />
        </div>
      </SectionCard>
    </div>
    <SectionCard title="Ghi chú của Admin">
      <p className="installation-overview-note">{note || 'Không có ghi chú bổ sung.'}</p>
    </SectionCard>
    {response}
    {children}
    {survey && <InstallationSurveyModal key={job.id} survey={survey} lines={lines ?? []} open={surveyOpen}
      onClose={() => setSurveyOpen(false)} />}
  </div>
}
