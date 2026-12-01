import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { PaperGroup } from './PaperEvidence'
import { parseVietnamDateTime } from '../../utils/display'
import EvidenceImages from './EvidenceImages'

export default function InstallationReportForm({ job, onSaved }) {
  const [draft, setDraft] = useState(null)
  const [pending, setPending] = useState(false)
  const [readingImages, setReadingImages] = useState(false)
  const [error, setError] = useState('')
  const [receipt, setReceipt] = useState(null)
  const query = useApiQuery(`report-devices:${job.id}:${job.revision}`, signal => api.request(`/api/installation-jobs/${job.id}/devices`, { signal }))
  const visits = useApiQuery(`installation-report-visits:${job.id}:${job.revision}`, signal => api.request(`/api/installation-jobs/${job.id}/reschedule-requests`, { signal }))
  const visitBlocked = visits.loading || !!visits.error || !visits.data || visits.data.some(row => row.status === 'PENDING')
  async function submit(event) {
    event.preventDefault(); if (pending || readingImages || visitBlocked) return
    setPending(true); setError('')
    try {
      const row = await api.request(`/api/installation-jobs/${job.id}/reports`, { method: 'POST', toastMessage: "Đã gửi báo cáo lắp đặt.", body: { expectedRevision: job.revision, notes: draft.notes, issues: draft.issues || null,
        images: draft.images, completedAt: draft.completedAt ? parseVietnamDateTime(draft.completedAt).toISOString() : undefined, paperwork: draft.paperwork,
        devices: draft.devices.map(d => ({ proposalLineId: d.proposalLineId, sensorNodeId: d.sensorNodeId, uavId: d.uavId, gatewayId: d.gatewayId,
          installationLocation: d.installationLocation, accessoriesChecked: d.accessoriesChecked === 'true', connectivityPassed: d.connectivityPassed === 'true',
          operationPassed: d.operationPassed === 'true', testResults: d.testResults })) } })
      setReceipt(row.id); setDraft(null); onSaved(row)
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const deviceField = (index, name) => ({ value: draft.devices[index][name], onChange: event => setDraft({ ...draft,
    devices: draft.devices.map((d, i) => i === index ? { ...d, [name]: event.target.value } : d) }) })
  return <section aria-label="Báo cáo lắp đặt của kỹ thuật viên"><ApiState loading={visits.loading} error={visits.error} reload={visits.reload} />{visits.data?.some(row => row.status === 'PENDING') && <p role="status">Xử lý yêu cầu quay lại trước khi báo hoàn tất.</p>}<ApiState loading={query.loading} error={query.error} />
    {error && <p role="alert">{error}</p>}{receipt && <p role="status">Báo cáo #{receipt} đã gửi. Đang chờ xác nhận bàn giao.</p>}
    {!draft && !receipt && query.data?.length > 0 && <button onClick={() => setDraft({ notes: '', issues: '', images: [], completedAt: '', paperwork: { contract: [], handover: [], bills: [], paperContractNumber: '' }, devices: query.data.map(d => ({ ...d,
      installationLocation: '', accessoriesChecked: '', connectivityPassed: '', operationPassed: '', testResults: '' })) })}>Lập báo cáo lắp đặt</button>}
    {!query.loading && !query.error && query.data?.length === 0 && <p>Quản trị viên cần cấp thiết bị trước khi bạn lập báo cáo.</p>}
    {draft && <form className="management-form" onSubmit={submit}><fieldset disabled={pending || readingImages || visitBlocked} className="management-form"><legend>Báo cáo lắp đặt</legend>
      {draft.devices.map((device, index) => <fieldset key={device.id} className="management-form"><legend>{device.code} · {device.name}</legend>
        <label>Vị trí lắp đặt cho {device.code}<textarea required maxLength={1000} {...deviceField(index, 'installationLocation')} /></label>
        {[['accessoriesChecked', "Phụ kiện"], ['connectivityPassed', "Kết nối"], ['operationPassed', "Vận hành"]].map(([key, label]) =>
          <label key={key}>{label} cho {device.code}<select required {...deviceField(index, key)}><option value="">Ghi kết quả</option><option value="true">Đạt</option><option value="false">Không đạt</option></select></label>)}
        <label>Bằng chứng kiểm tra cho {device.code}<textarea required maxLength={2000} {...deviceField(index, 'testResults')} /></label>
      </fieldset>)}
      <label>Ghi chú lắp đặt và bàn giao<textarea required maxLength={4000} value={draft.notes} onChange={event => setDraft({ ...draft, notes: event.target.value })} /></label>
      <label>Vấn đề phát sinh<textarea required={draft.devices.some(d => [d.accessoriesChecked, d.connectivityPassed, d.operationPassed].includes('false'))} maxLength={4000}
        value={draft.issues} onChange={event => setDraft({ ...draft, issues: event.target.value })} /></label>
      <EvidenceImages images={draft.images} onChange={images => setDraft(value => ({ ...value, images }))} onBusyChange={setReadingImages} />
      <label>Thời điểm bàn giao (giờ Việt Nam)<input type="datetime-local" value={draft.completedAt} onChange={e => setDraft({ ...draft, completedAt: e.target.value })} /></label>
      <label>Số hợp đồng giấy<input maxLength={100} value={draft.paperwork.paperContractNumber} onChange={e => setDraft({ ...draft, paperwork: { ...draft.paperwork, paperContractNumber: e.target.value } })} /></label>
      {Object.entries({ contract: "Hợp đồng đã ký", handover: "Biên bản bàn giao lắp đặt đã ký", bills: "Chứng từ thanh toán (không bắt buộc)" }).map(([key, label]) =>
        <PaperGroup key={key} label={label} images={draft.paperwork[key]} onBusyChange={setReadingImages} onChange={images => setDraft(old => ({ ...old, paperwork: { ...old.paperwork, [key]: images } }))} />)}
      <button type="submit" disabled={!draft.paperwork.contract.length || !draft.paperwork.handover.length}>Gửi báo cáo lắp đặt</button><button type="button" onClick={() => setDraft(null)}>Bỏ bản nháp báo cáo</button>
    </fieldset></form>}
  </section>
}
