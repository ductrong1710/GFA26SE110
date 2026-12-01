import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { PaperGroup } from './PaperEvidence'
import { readPaper } from '../../utils/paperEvidence'
import ApiState from './ApiState'

export default function ServiceExecutionForm({ job, plan, supplies, busy, submit }) {
  const visits = useApiQuery(`execution-visits:${job.id}:${job.revision}`, signal => api.request(`/api/service-jobs/${job.id}/reschedule-requests`, { signal }))
  const [evidence, setEvidence] = useState({})
  const [reading, setReading] = useState({})
  const prices = readPaper(plan.priceLinesJson) ?? []
  const replacement = plan.handlingType === 'REPLACEMENT' || !!(plan.uavId || plan.sensorNodeId || plan.gatewayId)
  const expected = prices.map((line, i) => ({ ...line, number: i + 1 })).filter(line => ['DEVICE', 'COMPONENT'].includes(line.kind ?? 'COMPONENT')).map(line => ({ number: line.number, quantity: line.quantity }))
  if (replacement) expected.push({ number: 0, quantity: 1 })
  const received = supplies.data?.find(row => row.planId === plan.id && row.technicianId === job.technicianId && row.status === 'RECEIVED')
  const materialReady = expected.length === 0 || (received?.receivedAt && received.reviewedAt && received.lines.length === expected.length && expected.every(e => received.lines.some(l => l.planLineNumber === e.number && l.requested === e.quantity && l.approved === e.quantity && l.received === e.quantity && l.used === 0)))
  const assignment = job.currentAssignment ?? job.assignments?.find(a => a.isCurrent)
  const accepted = assignment?.isCurrent && assignment.technicianId === job.technicianId && ['ACCEPTED', 'LEGACY'].includes(assignment.decision)
  let reason = ''
  if (!['IN_PROGRESS', 'REWORK'].includes(job.status) || !accepted) reason = "Nhận và bắt đầu công việc hiện tại trước khi ghi nhận thực hiện."
  else if (plan.status === 'AWAITING_OWNER') reason = "Chờ chủ nông trại duyệt chi phí."
  else if (plan.status !== 'APPROVED' || !plan.reviewerId || !plan.reviewedAt) reason = "Chờ quản trị viên duyệt phiên bản phương án này."
  else if (Number(plan.totalVnd) > 0 && (!plan.ownerApprovedAt || !plan.ownerApprovedById)) reason = "Chờ chủ nông trại duyệt chi phí."
  else if (supplies.loading || supplies.error || !supplies.data || visits.loading || visits.error || !visits.data) reason = "Tải thông tin vật tư và lịch quay lại trước khi thực hiện."
  else if (visits.data.some(row => row.status === 'PENDING')) reason = "Chờ quản trị viên duyệt lịch quay lại."
  else if (!materialReady) reason = "Yêu cầu vật tư, chờ quản trị viên duyệt, rồi xác nhận đã nhận đủ số lượng được duyệt."
  const fields = [['signedAgreement', "Thỏa thuận dịch vụ đã ký"], ...(replacement ? [['oldDeviceImages', "Ảnh số sê-ri thiết bị cũ"], ['newDeviceImages', "Ảnh số sê-ri thiết bị mới"]] : [])]
  const disabled = busy || !!reason || Object.values(reading).some(Boolean) || fields.some(([key]) => !evidence[key]?.length)
  return <section aria-label="Thực hiện dịch vụ"><h4>Ghi nhận công việc đã thống nhất — phiên bản phương án {plan.version}</h4>
    <ApiState loading={visits.loading} error={visits.error} reload={visits.reload} />
    {reason && <p role="status">{reason}</p>}
    {!reason && <p>Chỉ xác nhận công việc thực tế sau khi nhận vật tư. Ghi nhận thay thế sẽ cập nhật thiết bị ngay và giữ lịch sử thiết bị cũ.</p>}
    <fieldset disabled={busy || !!reason}><legend>Bằng chứng thực hiện</legend>
      {fields.map(([key, label]) => <PaperGroup key={key} label={label} images={evidence[key] ?? []} onBusyChange={value => setReading(previous => ({ ...previous, [key]: value }))} onChange={images => setEvidence(previous => ({ ...previous, [key]: images }))} />)}
      <button disabled={disabled} onClick={() => { if (!disabled) submit(evidence) }}>Ghi nhận thực hiện phương án</button>
    </fieldset>
  </section>
}
