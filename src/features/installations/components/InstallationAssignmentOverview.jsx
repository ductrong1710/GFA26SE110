import { useState } from 'react'
import { Button, Card, Space } from 'antd'
import { displayVietnameseTime } from '../../../shared/utils/display'
import InstallationSurveyModal from './InstallationSurveyModal'
import '../styles/installation-assignment-overview.css'

const appointmentDay = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short' })
const appointmentTime = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit' })

function AssignmentFacts({ items, className }) {
  return <dl className={className}>{items.map(({ key, label, children }) =>
    <div key={key}><dt>{label}</dt><dd>{children}</dd></div>)}</dl>
}

export default function InstallationAssignmentOverview({ job, farm, technician, status, response, children }) {
  const [surveyOpen, setSurveyOpen] = useState(false)
  const survey = job.survey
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

  return <div className="installation-assignment-overview">
    <header className="installation-overview-header">
      <div><p>Công việc lắp đặt #{job.id}</p><h1>{farm}</h1><p>Kỹ thuật viên: {technician}</p></div>
      {status}
    </header>
    <Card size="small" title="Thông tin yêu cầu lắp đặt">
    <div className="installation-overview-grid">
      <AssignmentFacts className="installation-overview-facts" items={[
        describe('name', 'Khách hàng', survey?.customerName || 'Chưa có thông tin khách hàng'),
        describe('duration', 'Thời gian dự kiến', installationDuration),
        ...(survey?.phone ? [describe('phone', 'Điện thoại', survey.phone)] : []),
      ]} />
      <AssignmentFacts className="installation-overview-facts" items={[
        describe('day', 'Ngày và giờ hẹn', Number.isFinite(start) ? appointmentDay.format(start) + ' · ' + appointmentTime.format(start) : 'Chưa có lịch'),
        ...(Number.isFinite(Date.parse(job.acceptanceDeadlineAt)) ? [describe('deadline', 'Hạn tiếp nhận', displayVietnameseTime(job.acceptanceDeadlineAt))] : []),
        ...(Number.isFinite(Date.parse(job.scheduledEndAt)) ? [describe('end', 'Kết thúc dự kiến', displayVietnameseTime(job.scheduledEndAt))] : []),
      ]} />
    </div>
    <section className="installation-overview-section">
      <h3>Địa điểm lắp đặt</h3><p>{farm} · {address || 'Chưa có địa chỉ'}</p>
      <Space wrap className="installation-overview-location-actions">
        {mapsUrl && <Button href={mapsUrl} target="_blank" rel="noreferrer">Google Maps</Button>}
        {survey ? <Button onClick={() => setSurveyOpen(true)}>Xem hồ sơ khảo sát AE</Button> : <span>Chưa có hồ sơ khảo sát.</span>}
      </Space>
    </section>
    <section className="installation-overview-section">
      <h3>Tóm tắt khối lượng</h3>
      <AssignmentFacts className="installation-overview-metrics" items={[
        describe('zones', 'Số khu vực', zones ? new Set(zones.map(zone => zone.surveyZoneId).filter(id => Number.isInteger(id) && id > 0)).size : 'Chưa có dữ liệu'),
        describe('quantity', 'Thiết bị cần lắp', quantity ?? 'Chưa có dữ liệu'),
        ...(types?.size ? [describe('types', 'Loại thiết bị', types.size)] : []),
        ...(job.status === 'PENDING_ACCEPTANCE' ? [describe('stage', 'Giai đoạn', 'Tiếp nhận')] : []),
      ]} />
    </section>
    <section className="installation-overview-section">
      <h3>Ghi chú của Admin</h3><p>{note || 'Không có ghi chú bổ sung.'}</p>
    </section>
    </Card>
    {response}
    {children}
    {survey && <InstallationSurveyModal key={job.id} survey={survey} lines={lines ?? []} open={surveyOpen}
      onClose={() => setSurveyOpen(false)} />}
  </div>
}
