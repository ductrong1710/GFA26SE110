import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import EvidenceImages from './EvidenceImages'
import { SectionCard } from './ui'
import { displayTime } from '../../utils/display'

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
        setNotice("Yêu cầu lắp đặt #" + decision.installationRequestId + " đã duyệt để xếp lịch.")
        await onApproved(decision.installationRequestId)
      } else setNotice("Đã trả hồ sơ để chỉnh sửa.")
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <SectionCard title="Hồ sơ lắp đặt chờ duyệt"><ApiState {...list} />
    {error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {list.data?.items.length === 0 && <p>Không có hồ sơ chờ duyệt.</p>}
    {list.data?.items.map(row => <p key={row.id}>{row.customerName} · {row.farmName} · {displayTime(row.submittedAt)} <button disabled={busy} onClick={() => {
      setSelected(row); setNote(''); setError(''); setNotice('')
    }}>Duyệt hồ sơ #{row.id}</button></p>)}
    {page > 1 && <button disabled={busy} onClick={() => setPage(page - 1)}>Hồ sơ trước</button>}
    {page * 20 < (list.data?.pagination.totalItems ?? 0) && <button disabled={busy} onClick={() => setPage(page + 1)}>Hồ sơ tiếp theo</button>}
    <ApiState {...detail} />
    {proposal && <form onSubmit={decide}><fieldset disabled={busy}><legend>Hồ sơ #{proposal.id}</legend>
      <p>{selected.customerName} · {selected.phone} · {selected.farmName} · {selected.farmLocation}</p>
      {proposal.dossierCustomerEmail && <p>Tài khoản chủ nông trại chờ duyệt: {proposal.dossierCustomerName} · {proposal.dossierCustomerEmail}</p>}
      <p>Lắp đặt {displayTime(proposal.requestedInstallationAt)} · Thuê {proposal.rentalMonths} tháng</p>
      <ul>{proposal.lines.map(line => <li key={line.id}>{line.quantity} × {line.productName || line.deviceType} · {line.installationLocation}</li>)}</ul>
      <p>Xác nhận phương án: {proposal.planConfirmationNote}</p><p>Xác nhận đặt cọc: {proposal.depositConfirmationNote}</p>
      <EvidenceImages images={proposal.depositBills} />
      <label>Ghi chú duyệt hồ sơ<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      <button value="approve">Duyệt hồ sơ</button><button value="return">Trả hồ sơ</button>
    </fieldset></form>}
  </SectionCard>
}
