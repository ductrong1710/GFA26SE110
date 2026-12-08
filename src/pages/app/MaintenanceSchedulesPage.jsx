import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import MaintenanceScheduleForm from '../../components/app/MaintenanceScheduleForm'
import MaintenanceHistory from '../../components/app/MaintenanceHistory'
import { DataTable, PageHeader, SectionCard, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'

export default function MaintenanceSchedulesPage() {
  const { can } = useAuth()
  const allowed = can(P.MAINTENANCE_MANAGE)
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState(null)
  const [creating, setCreating] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const query = useApiQuery(`maintenance:${page}:${search}`, signal => api.request('/api/maintenance-schedules', { query: { page, search }, signal }), allowed)
  async function open(id) {
    setPending(true); setError(''); setMessage(''); setSelected(null); setCreating(false)
    try { setSelected(await api.request(`/api/maintenance-schedules/${id}`)) }
    catch (cause) { setError(cause.message) } finally { setPending(false) }
  }
  function saved(row) { setSelected(row); setCreating(false); setMessage('Đã lưu lịch bảo trì.'); query.reload() }
  async function disable() {
    if (pending) return
    setPending(true); setError(''); setMessage('')
    try { saved(await api.request(`/api/maintenance-schedules/${selected.id}/disable`, { method: 'POST', body: { expectedRevision: selected.revision } })) }
    catch (cause) { setError(cause.message) } finally { setPending(false) }
  }
  if (!allowed) return <p role="alert">Bạn cần quyền quản trị viên để truy cập.</p>
  return <><PageHeader title="Lịch bảo trì" description="Lập lịch kiểm tra thiết bị định kỳ và phân công kỹ thuật viên." />
    <button className="app-ui-button" disabled={pending} onClick={() => { setSelected(null); setCreating(true); setMessage(''); setError('') }}>Tạo lịch</button>
    <label>Tìm chính sách bảo trì<input value={search} onChange={event => { setSearch(event.target.value); setPage(1) }} /></label>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    {pending && <p role="status">Đang tải lịch…</p>}{message && <p role="status">{message}</p>}{error && <p role="alert">{error}</p>}
    {selected && <SectionCard title={`Lịch #${selected.id}`}>
      <p>{selected.enabled ? 'Đã bật' : 'Đã tắt'} · Lần bảo trì tới: {displayTime(selected.nextDueAt)}</p>
      {selected.enabled && <button disabled={pending} onClick={disable}>Tắt lịch</button>}
      {error && <button disabled={pending} onClick={() => open(selected.id)}>Tải lại lịch và bỏ bản nháp</button>}
      <MaintenanceHistory key={`${selected.id}:${selected.revision}`} scheduleId={selected.id} />
    </SectionCard>}
    {(selected || creating) && <MaintenanceScheduleForm key={selected ? `${selected.id}:${selected.revision}` : 'new'} schedule={selected} onSaved={saved} onReload={() => open(selected.id)} onBusyChange={setPending} busy={pending} />}
    <DataTable caption="Lịch bảo trì" rows={query.data?.items ?? []} loading={query.loading} columns={[
      { key: 'policy', header: 'Chính sách bảo trì' }, { key: 'deviceType', header: 'Phạm vi', render: (value, row) => value ?? `Thiết bị thuê #${row.rentalDeviceAssignmentId}` },
      { key: 'intervalDays', header: 'Chu kỳ (ngày)' }, { key: 'nextDueAt', header: 'Lần bảo trì tới', render: displayTime },
      { key: 'enabled', header: 'Trạng thái', render: value => value ? 'Đã bật' : 'Đã tắt' },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Mở lịch #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang lịch bảo trì" />} />
  </>
}
