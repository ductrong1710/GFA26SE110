import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { SectionCard } from '../../../shared/ui'
import { displayVietnameseTime as displayTime } from '../../../shared/utils/display'

export default function InstallationDossiers({ onApproved }) {
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const list = useApiQuery('pending-dossiers:' + page, signal => api.request('/api/installation-dossiers', { signal, query: { page } }))
  const detail = useApiQuery('review-dossier:' + selected?.id, signal => api.request(
    '/api/consultations/' + selected.consultationId + '/proposals/' + selected.id, { signal }), Boolean(selected))
  const proposal = detail.data
  async function decide(event) {
    event.preventDefault()
    const action = event.nativeEvent.submitter?.value
    if (!action || busy || !proposal) return
    setBusy(true); setError(''); setNotice('')
    try {
      const decision = await api.request('/api/installation-dossiers/' + selected.id + '/review', { method: 'POST',
        body: { approve: action === 'approve', expectedRevision: proposal.revision, note } })
      setSelected(null); setNote(''); list.reload()
      if (decision.installationRequestId) {
        await onApproved(decision.installationRequestId)
      } else setNotice('Đã trả hồ sơ để chỉnh sửa.')
    } catch { setError('Không thể xử lý hồ sơ. Hãy kiểm tra lại thông tin và chứng từ đặt cọc.') } finally { setBusy(false) }
  }
  return <SectionCard title="Hồ sơ lắp đặt chờ duyệt"><ApiState vietnamese {...list}
    error={list.error && { message: 'Không thể tải hồ sơ chờ duyệt.' }} />
    {error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {list.data?.items.length === 0 && <p>Chưa có hồ sơ chờ duyệt.</p>}
    {list.data?.items.map(row => <p key={row.id}>{row.customerName} · {row.farmName} · {displayTime(row.submittedAt)} <button disabled={busy} onClick={() => {
      setSelected(row); setNote(''); setError(''); setNotice('')
    }}>Duyệt hồ sơ #{row.id}</button></p>)}
    {page > 1 && <button disabled={busy} onClick={() => setPage(page - 1)}>Trang trước</button>}
    {page * 20 < (list.data?.pagination.totalItems ?? 0) && <button disabled={busy} onClick={() => setPage(page + 1)}>Trang sau</button>}
    <ApiState vietnamese {...detail} error={detail.error && { message: 'Không thể tải thông tin hồ sơ.' }} />
    {proposal && <form onSubmit={decide}><fieldset disabled={busy}><legend>Hồ sơ #{proposal.id}</legend>
      <p>{selected.customerName} · {selected.phone} · {selected.farmName} · {selected.farmLocation}</p>
      {proposal.dossierCustomerEmail && <p>Tài khoản khách hàng: {proposal.dossierCustomerName} · {proposal.dossierCustomerEmail}</p>}
      <p>Lịch lắp đặt {displayTime(proposal.requestedInstallationAt)} · Thời hạn thuê {proposal.rentalMonths} tháng</p>
      <ul>{proposal.lines.map(line => <li key={line.id}>{line.quantity} × {line.productName || line.deviceType} · {line.installationLocation}</li>)}</ul>
      <p>Xác nhận phương án: {proposal.planConfirmationNote}</p><p>Xác nhận đặt cọc: {proposal.depositConfirmationNote}</p>
      <EvidenceImages vietnamese images={proposal.depositBills} />
      <label>Ghi chú duyệt hồ sơ<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      <button type="submit" value="approve">Duyệt hồ sơ</button><button type="submit" value="return">Trả lại hồ sơ</button>
    </fieldset></form>}
  </SectionCard>
}
