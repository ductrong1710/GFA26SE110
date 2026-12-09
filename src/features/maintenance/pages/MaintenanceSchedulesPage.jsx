import { useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import ApiState from '../../../shared/components/ApiState'
import MaintenanceScheduleForm from '../components/MaintenanceScheduleForm'
import MaintenanceHistory from '../components/MaintenanceHistory'
import { DataTable, FilterBar, PageHeader, SectionCard, TablePagination } from '../../../shared/ui'
import { displayTime } from '../../../shared/utils/display'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'

export default function MaintenanceSchedulesPage() {
  const { can } = useAuth()
  const allowed = can(P.MAINTENANCE_MANAGE)
  const [params, setParams] = useSearchParams()
  const page = positiveRouteNumber(params.get('page'), 1)
  const search = params.get('search') ?? ''
  const scheduleId = positiveRouteNumber(params.get('scheduleId'))
  const creating = !scheduleId && params.get('mode') === 'new'
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const query = useApiQuery(`maintenance:${page}:${search}`, signal => api.request('/api/maintenance-schedules', { query: { page, search }, signal }), allowed)
  const detail = useApiQuery('maintenance-schedule:' + scheduleId, signal => api.request('/api/maintenance-schedules/' + scheduleId, { signal }), allowed && !!scheduleId)
  const selected = detail.data
  function updateParams(changes, replace = false) {
    const next = new URLSearchParams(params)
    for (const [key, value] of Object.entries(changes)) {
      if (value) next.set(key, value)
      else next.delete(key)
    }
    setParams(next, { replace })
  }
  function open(id) {
    setError(''); setMessage('')
    if (id && id === scheduleId) detail.reload()
    else updateParams({ scheduleId: id, historyPage: null, mode: id ? null : 'new' })
  }
  function saved(row) {
    if (row.id === scheduleId) detail.replaceData(row)
    else updateParams({ scheduleId: row.id, historyPage: null, mode: null }, true)
    setMessage('Đã lưu lịch bảo trì.')
    query.reload()
  }
  async function disable() {
    if (pending) return
    setPending(true); setError(''); setMessage('')
    try { saved(await api.request(`/api/maintenance-schedules/${selected.id}/disable`, { method: 'POST', body: { expectedRevision: selected.revision } })) }
    catch (cause) { setError(cause.message) } finally { setPending(false) }
  }
  if (!allowed) return <p role="alert">Cần quyền quản trị viên.</p>
  return <><PageHeader title="Lịch bảo trì" description="Khi đến hạn, lịch thiết bị thuê tạo công việc cho kỹ thuật viên đã chọn. Lịch khu vực của hợp đồng điện tử gửi thông báo cho quản trị viên và chủ hợp đồng trước hạn 7 ngày."
      actions={<button className="app-ui-button app-ui-button--primary" disabled={pending} onClick={() => open(null)}>Lịch mới</button>} />
    <FilterBar label="Lọc lịch bảo trì">
      <label>Tìm chính sách<input value={search} onChange={event => updateParams({ search: event.target.value, page: null }, true)} /></label>
    </FilterBar>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <ApiState loading={detail.loading} error={detail.error} reload={detail.reload} />
    {pending && <p role="status">Đang tải lịch…</p>}{message && <p role="status">{message}</p>}{error && <p role="alert">{error}</p>}
    {selected && <SectionCard title={`Lịch #${selected.id}`}>
      <p>{selected.enabled ? 'Đang bật' : 'Đã tắt'} · Bảo trì tiếp theo: {displayTime(selected.nextDueAt)}</p>
      {selected.enabled && <button className="app-ui-button" disabled={pending} onClick={disable}>Tắt lịch</button>}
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
      totalItems={query.data.pagination.totalItems} onPageChange={next => updateParams({ page: next > 1 ? next : null })} disabled={query.loading} label="Phân trang lịch bảo trì" />} />
  </>
}
