import { ScheduleBadge, ScheduleQueue, Reassign } from '../../mf01/Schedule'
import { useEffect, useState } from 'react'
import { Link, useLocation, useSearchParams } from 'react-router-dom'
import { Button, ConfigProvider, Input, Select, Tabs } from 'antd'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import Icon from '../../../shared/components/Icon'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { DataTable, EmptyState, PageHeader, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime as displayTime } from '../../../shared/utils/display'
import '../../../shared/styles/management.css'
import '../styles/consultation-detail.css'
import '../styles/consultation-list.css'
import { assignmentRefreshInterval, consultationFilters, statusLabels } from '../constants/consultationStatus.js'

export { ConsultationDetailPage } from './ConsultationDetailPage.jsx'

const consultationStatusFilters = {
  all: { label: 'Tất cả trạng thái' },
  unassigned: { label: consultationFilters.inbox.label, statuses: ['NEW', 'NEEDS_REASSIGNMENT'] },
  PENDING_ACCEPTANCE: { label: consultationFilters.pending.label, statuses: ['PENDING_ACCEPTANCE'] },
  IN_PROGRESS: { label: 'Đang tư vấn', statuses: ['IN_PROGRESS'] },
  ONLINE_REPORT_PENDING: { label: consultationFilters['online-review'].label, statuses: ['ONLINE_REPORT_PENDING'] },
}

const consultationStatusOptions = Object.entries(consultationStatusFilters).map(([value, { label }]) => ({ value, label }))

const consultationToolbarTheme = {
  token: { controlHeight: 40, colorPrimary: '#146449', colorPrimaryHover: '#10583e', colorPrimaryActive: '#0d4734' },
}

function useConsultationCount(filter, enabled) {
  const summary = useApiQuery(`consultations:summary:${filter}`, signal =>
    api.request('/api/consultations', {
      query: { ...consultationFilters[filter].query, page: 1, pageSize: 1 },
      signal,
    }), enabled, assignmentRefreshInterval)
  return summary.data?.pagination?.totalItems
}

export default function ConsultationsPage() {
  const { can } = useAuth()
  const admin = can(P.USERS_MANAGE)
  const [params, setParams] = useSearchParams()
  const filter = Object.hasOwn(consultationFilters, params.get('queue')) ? params.get('queue') : 'all'
  const page = Math.max(1, Number.parseInt(params.get('page'), 10) || 1)
  const term = params.get('search') ?? ''
  const [search, setSearch] = useState(term)
  useEffect(() => setSearch(term), [term])
  function updateList(values) {
    setParams(previous => {
      const next = new URLSearchParams(previous)
      for (const [key, value] of Object.entries(values)) {
        if (value) next.set(key, value)
        else next.delete(key)
      }
      return next
    }, { replace: true })
  }
  const setPage = page => updateList({ page })
  const activeFilter = admin ? filter : 'all'
  const requestedStatus = params.get('status')
  const status = admin && Object.hasOwn(consultationStatusFilters, requestedStatus) ? requestedStatus : 'all'
  function selectFilter(value) {
    updateList({ needsAction: '', condition: '', schedulePage: '', queue: value === 'all' ? '' : value, payment: '', page: 1 })
  }
  const counts = {
    all: useConsultationCount('all', admin),
    inbox: useConsultationCount('inbox', admin),
    pending: useConsultationCount('pending', admin),
    'online-review': useConsultationCount('online-review', admin),
  }
  const query = useApiQuery(`consultations:${activeFilter}:${page}:${term}`, signal =>
    api.request('/api/consultations', {
      query: { ...consultationFilters[activeFilter].query, page, ...(admin && term && { search: term }) },
      signal,
    }), true, assignmentRefreshInterval)
  const pagination = query.data?.pagination
  const footer = pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages}
    pageSize={pagination.pageSize} totalItems={pagination.totalItems} onPageChange={setPage}
    disabled={query.loading} label="Phân trang yêu cầu tư vấn" />
  if (!admin) {
    return <div className="consultation-list-layout">
      <PageHeader title="Công việc tư vấn được giao" description="Xem yêu cầu quản trị viên giao và phản hồi các công việc đang chờ bạn." />
      <section className="consultation-list-page consultation-list-page--engineer" aria-labelledby="consultation-work-list-title">
        <header className="consultation-list-card-heading">
          <h2 id="consultation-work-list-title">Danh sách công việc</h2>
          <span>{pagination?.totalItems ?? '—'} hồ sơ</span>
        </header>
        <ScheduleQueue kind="survey" rows={query.data?.items} reload={query.reload}>
        <DataTable className="consultation-list-table" vietnamese caption="Công việc tư vấn được giao"
          rows={query.data?.items ?? []} columns={query.data?.items?.some(row => row.schedule) ? [
            ...consultationWorkColumns.slice(0, -1),
            { key: 'schedule', header: 'Lịch khảo sát', render: s => s && <>{displayTime(s.scheduledAt)} <ScheduleBadge schedule={s} /></> },
            consultationWorkColumns.at(-1),
          ] : consultationWorkColumns} loading={query.loading}
          error={query.error?.message} errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
          emptyState={<EmptyState title="Chưa có công việc được giao" />} footer={footer} />
        </ScheduleQueue>
      </section>
    </div>
  }
  function applySearch(value) {
    updateList({ search: value.trim(), page: 1 })
  }
  function changeSearch(event) {
    const value = event.target.value
    setSearch(value)
    if (!value && term) applySearch('')
  }
  const rows = query.data?.items ?? []
  const matchingStatuses = consultationStatusFilters[status].statuses
  const visibleRows = matchingStatuses ? rows.filter(row => matchingStatuses.includes(consultationListStatus(row))) : rows
  return <div className="consultation-list-layout">
    <PageHeader title="Quản lý yêu cầu tư vấn"
      description="Tiếp nhận, phân công kỹ sư và theo dõi tiến độ tư vấn khách hàng." />
    <section className="consultation-list-page" aria-labelledby="consultation-list-title">
      <header className="consultation-list-card-heading">
        <h2 id="consultation-list-title">Danh sách yêu cầu</h2>
        <span>{counts.all ?? '—'} hồ sơ</span>
      </header>
      <ScheduleQueue kind="survey" rows={rows} reload={query.reload} tabs={(action, count, show) =>
      <Tabs className="consultation-list-tabs" type="line" animated={false} activeKey={action ? 'schedule' : activeFilter}
        onChange={key => key === 'schedule' ? show() : selectFilter(key)}
        items={Object.entries(consultationFilters).map(([key, { label }]) => ({
          key,
          label: <span className="consultation-list-tab-label">{label}
            <span className="consultation-list-tab-count">{counts[key] ?? '—'}</span>
          </span>,
        })).concat({ key: 'schedule', label: <span className="consultation-list-tab-label">Cần xử lý lịch
          <span className="consultation-list-tab-count">{count ?? '—'}</span></span> })} />}>
      <ConfigProvider theme={consultationToolbarTheme}>
        <div className="consultation-list-toolbar" role="search">
          <Input.Search className="consultation-list-search"
            aria-label="Tìm kiếm mã yêu cầu, tên khách hàng, địa chỉ hoặc nhu cầu"
            placeholder="Tìm kiếm mã yêu cầu, tên khách hàng, địa chỉ hoặc nhu cầu..."
            allowClear maxLength={100}
            enterButton={<Button type="primary" aria-label="Tìm kiếm" icon={<Icon name="search" size={16} />} />}
            value={search} onChange={changeSearch} onSearch={applySearch} />
          <Select className="consultation-list-status-filter" aria-label="Lọc trạng thái"
            value={status} options={consultationStatusOptions}
            onChange={value => updateList({ status: value === 'all' ? '' : value })} />
        </div>
      </ConfigProvider>
      <DataTable className="consultation-list-table" vietnamese caption="Yêu cầu tư vấn" loading={query.loading}
        rows={visibleRows} columns={rows.some(row => row.schedule) ? scheduledColumns(query.reload) : consultationListColumns}
        error={query.error?.message} errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        emptyState={<EmptyState title="Không có hồ sơ phù hợp với trạng thái đã chọn." />}
        footer={<TablePagination page={page} totalPages={pagination?.totalPages ?? page}
          pageSize={pagination?.pageSize} totalItems={pagination?.totalItems} onPageChange={setPage}
          disabled={!pagination || query.loading} label="Phân trang yêu cầu tư vấn" />} />
      </ScheduleQueue>
    </section>
  </div>
}

const consultationWorkColumns = [
  { key: 'id', header: 'Mã hồ sơ', render: value => <span className="consultation-list-id">#{value}</span> },
  { key: 'customerName', header: 'Khách hàng', render: value => <span className="consultation-list-customer">{value ?? '—'}</span> },
  { key: 'serviceNeed', header: 'Dịch vụ quan tâm', render: (value, job) => job.rentalAdjustmentStatus ? 'Điều chỉnh phương án thuê' : value },
  { key: 'createdAt', header: 'Ngày yêu cầu', render: displayTime },
  { key: 'status', header: 'Trạng thái', render: value => <ConsultationListStatus status={value} /> },
  { key: 'action', header: 'Thao tác', align: 'end', render: (_, row) => <ConsultationListDetailLink id={row.id} /> },
]

const consultationListColumns = [
  { key: 'id', header: 'Mã yêu cầu', render: value => <span className="consultation-list-id">#{value}</span> },
  { key: 'customerName', header: 'Khách hàng', render: (value, row) =>
    <><strong className="consultation-list-customer">{value}</strong><small className="consultation-customer-type">{row.ownerId != null ? 'Khách hàng hiện hữu' : 'Khách hàng mới'}</small></> },
  { key: 'farmLocation', header: 'Địa chỉ', render: value => <span className="consultation-list-address">{value || '—'}</span> },
  { key: 'engineerName', header: 'Kỹ sư phụ trách', render: value => value || <span className="consultation-list-unassigned">Chưa phân công</span> },
  { key: 'status', header: 'Trạng thái', render: (_, row) => <ConsultationListStatus status={consultationListStatus(row)} /> },
  { key: 'action', header: 'Thao tác', align: 'end', render: (_, row) => <ConsultationListDetailLink id={row.id} /> },
]

function scheduledColumns(reload) {
  return [
    consultationListColumns[0],
    { key: 'customerName', header: 'Khách hàng', render: (name, row) =>
      <><strong>{name}</strong><small className="consultation-customer-type">{row.farmLocation}</small></> },
    consultationListColumns[3],
    { key: 'schedule', header: 'Lịch khảo sát', render: s => s ? displayTime(s.scheduledAt) : '—' },
    consultationListColumns[4],
    { key: 'scheduleCondition', header: 'Tình trạng lịch', render: (_, row) => <ScheduleBadge schedule={row.schedule} /> },
    { key: 'action', header: 'Thao tác', render: (_, row) => <div className="mf-actions">
      <ConsultationListDetailLink id={row.id} /><Reassign schedule={row.schedule} reload={reload} />
    </div> },
  ]
}

function ConsultationListDetailLink({ id }) {
  const { search } = useLocation()
  return <Link className="consultation-list-action" to={`/app/consultations/${id}`} state={{ consultationListSearch: search }}>
    Chi tiết <Icon name="chevron" size={14} />
  </Link>
}

function consultationListStatus(row) {
  return String(row.onlineReportStatus ?? '').toUpperCase() === 'PENDING' ? 'ONLINE_REPORT_PENDING' : row.status
}

function ConsultationListStatus({ status }) {
  const reportPending = status === 'ONLINE_REPORT_PENDING'
  const label = reportPending ? consultationFilters['online-review'].label : statusLabels[status] ?? 'Không xác định'
  const tone = reportPending || ['NEW', 'NEEDS_REASSIGNMENT', 'PENDING_ACCEPTANCE'].includes(status) ? 'warning'
    : ['IN_PROGRESS', 'COMPLETED'].includes(status) ? 'success' : 'neutral'
  return <span className="consultation-list-status" data-status={status} data-tone={tone}><span>{label}</span></span>
}
