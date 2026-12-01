import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import InstallationDossiers from '../../components/app/InstallationDossiers'
import EvidenceImages from '../../components/app/EvidenceImages'
import JobAssignmentForm from '../../components/app/JobAssignmentForm'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'

export default function InstallationRequestsPage() {
  const { can } = useAuth()
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [note, setNote] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const query = useApiQuery(`installation-requests:${page}`, signal => api.request('/api/installation-requests', { query: { page }, signal }))
  async function open(id) {
    setPending(true); setError(''); setNotice(''); setNote(''); setSelected(null)
    try { setSelected(await api.request(`/api/installation-requests/${id}`)) }
    catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function review(event) {
    event.preventDefault(); if (pending) return
    const action = event.nativeEvent.submitter?.value
    if (!action) return
    setPending(true); setError(''); setNotice('')
    try {
      setSelected(await api.request(`/api/installation-requests/${selected.id}/${action}`, { method: 'POST', body: { note } }))
      setNote(''); query.reload(); setNotice(action === 'approve' ? "Đã duyệt yêu cầu để xếp lịch." : "Đã trả yêu cầu để chỉnh sửa.")
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  return <><PageHeader title="Yêu cầu lắp đặt" description="Duyệt phương án đã xác nhận trước khi xếp lịch lắp đặt." />
    {can(P.INSTALLATIONS_REVIEW) && <InstallationDossiers onApproved={async id => { query.reload(); await open(id) }} />}
    <ApiState loading={query.loading} error={query.error} />{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {selected && <SectionCard title={`Yêu cầu lắp đặt #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <dl><dt>Nông trại</dt><dd>#{selected.farmId}</dd><dt>Khách hàng</dt><dd>#{selected.ownerId}</dd><dt>Tư vấn / phương án</dt><dd>#{selected.consultationId} / #{selected.proposalId}</dd>
        <dt>Thời hạn thuê</dt><dd>{selected.rentalMonths} tháng</dd><dt>Lắp đặt được yêu cầu</dt><dd>{displayTime(selected.requestedInstallationAt)}</dd>
        <dt>Khách hàng xác nhận phương án</dt><dd>{selected.planConfirmationNote}</dd><dt>Xác nhận đặt cọc</dt><dd>{selected.depositConfirmationNote}</dd></dl>
      <ul>{selected.lines.map(line => <li key={line.id}>{line.quantity} × {line.deviceType} · {line.installationLocation}</li>)}</ul>
      <EvidenceImages images={selected.depositBills} />
      {selected.reviewedAt && <p>Đã duyệt {displayTime(selected.reviewedAt)} bởi người dùng #{selected.reviewedByUserId}: {selected.reviewNote}</p>}
      {selected.status === 'RETURNED' && <p>Kỹ sư được giao: lập phương án chỉnh sửa trong tư vấn #{selected.consultationId}, xác nhận với khách hàng rồi gửi lại.</p>}
      {can(P.INSTALLATIONS_REVIEW) && selected.status === 'APPROVED' && <JobAssignmentForm key={selected.id} requestId={selected.id}
        onSaved={row => { setSelected(null); setNotice(`Công việc lắp đặt #${row.id} đã tạo. Mở Công việc lắp đặt để quản lý lịch hẹn.`) }} />}
      {can(P.INSTALLATIONS_REVIEW) && selected.status === 'SUBMITTED' && <form className="management-form" onSubmit={review}><fieldset disabled={pending}>
        <label>Ghi chú xét duyệt hoặc lý do chỉnh sửa<textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
        <button type="submit" value="approve">Duyệt để xếp lịch</button><button type="submit" value="return">Trả để chỉnh sửa</button>
      </fieldset></form>}
    </SectionCard>}
    <DataTable caption="Yêu cầu lắp đặt" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: "Yêu cầu" }, { key: 'farmId', header: "Nông trại" }, { key: 'status', header: "Trạng thái", render: value => <StatusBadge status={value} /> },
      { key: 'submittedAt', header: "Đã gửi", render: displayTime },
      { key: 'action', header: "Thao tác", render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Mở yêu cầu #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang yêu cầu lắp đặt" />} />
  </>
}
