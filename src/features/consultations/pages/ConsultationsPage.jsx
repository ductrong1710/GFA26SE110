import DetailAction from '../../../shared/ui/DetailAction'
import { ScheduleBadge, ScheduleQueue, Reassign } from '../../mf01/Schedule'
import { useEffect, useState } from 'react'
import { useLocation, useSearchParams } from 'react-router-dom'
import { Button, ConfigProvider, Input, Tabs } from 'antd'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import Icon from '../../../shared/components/Icon'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { DataTable, EmptyState, PageHeader, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime as displayTime } from '../../../shared/utils/display'
import '../../../shared/styles/management.css'
import '../styles/consultation-detail.css'
import '../styles/consultation-list.css'
import { assignmentRefreshInterval, consultationFilters, siteVisitWorkLabels, statusLabels } from '../constants/consultationStatus.js'

export { ConsultationDetailPage } from './ConsultationDetailPage.jsx'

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
    }), true, assignmentRefreshInterval, { keepDataOnReload: true })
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
          rows={query.data?.items ?? []} columns={consultationWorkColumns} loading={query.loading}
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
        </div>
      </ConfigProvider>
      <DataTable className="consultation-list-table" vietnamese caption="Yêu cầu tư vấn" loading={query.loading}
        rows={rows} columns={consultationListColumns(query.reload)}
        error={query.error?.message} errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        emptyState={<EmptyState title="Không có yêu cầu tư vấn phù hợp." />}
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
  { key: 'serviceNeed', header: 'Dịch vụ quan tâm', render: (value, job) => {
    const service = job.rentalAdjustmentStatus ? 'Điều chỉnh phương án thuê' : value
    return <span className="consultation-service" title={service}>{service || '—'}</span>
  } },
  { key: 'createdAt', header: 'Ngày yêu cầu', render: displayTime },
  { key: 'displayStatus', header: 'Trạng thái', render: (code, row) => {
    const appointment = row.schedule?.scheduledAt ?? row.siteVisitAppointmentAt
    const status = code ?? row.schedule?.scheduleCondition ?? row.status
    return <div className="consultation-visit">
      {status && status === row.schedule?.scheduleCondition ? <ScheduleBadge schedule={row.schedule} />
        : <ConsultationListStatus status={status} label={workLabels[status]} />}
      {appointment ? <small>{displayTime(appointment)}</small> : row.channel === 'ONLINE' && <small>Trực tuyến</small>}
    </div>
  } },
  { key: 'action', header: 'Thao tác', render: (_, row) => <ConsultationListDetailLink id={row.id} /> },
]

function consultationListColumns(reload) {
  return [
    { key: 'id', header: 'Mã yêu cầu', render: value => <span className="consultation-list-id">#{value}</span> },
    { key: 'customerName', header: 'Khách hàng', render: (name, row) =>
      <><strong className="consultation-list-customer">{name}</strong><small className="consultation-customer-type">{row.farmLocation}</small></> },
    { key: 'engineerName', header: 'Kỹ sư phụ trách', render: value => value || <span className="consultation-list-unassigned">Chưa phân công</span> },
    { key: 'schedule', header: 'Lịch khảo sát', render: (schedule, row) => {
      const appointment = schedule?.scheduledAt ?? row.siteVisitAppointmentAt
      return appointment ? displayTime(appointment) : row.channel === 'ONLINE' ? 'Trực tuyến' : '—'
    } },
    { key: 'scheduleCondition', header: 'Trạng thái', render: (_, row) => <SurveyStatus row={row} /> },
    { key: 'action', header: 'Thao tác', align: 'end', render: (_, row) => <div className="mf-actions">
      <ConsultationListDetailLink id={row.id} /><Reassign schedule={row.schedule} reload={reload} />
    </div> },
  ]
}

const reportLabels = { Pending: 'Báo cáo chờ duyệt', Approved: 'Báo cáo đã duyệt', Returned: 'Báo cáo cần chỉnh sửa' }

const workLabels = { ...siteVisitWorkLabels, ...reportLabels, NEW: 'Chưa xử lý', Approved: 'Đã hoàn thành',
  SURVEY_COMPLETED: 'Đã hoàn thành khảo sát', SCHEDULED: 'Đã có lịch', COMPLETED: 'Đã hoàn thành' }

function SurveyStatus({ row }) {
  if (row.status === 'COMPLETED' || row.status === 'CANCELLED') return <ConsultationListStatus status={row.status} />
  if (row.schedule?.scheduleCondition) return <ScheduleBadge schedule={row.schedule} />
  const work = row.siteVisitWorkStatus
  const report = reportLabels[row.onlineReportStatus]
  if (report && (!work || work === 'COMPLETED')) return <ConsultationListStatus status={row.onlineReportStatus} label={report} />
  const label = work === 'COMPLETED' ? 'Đã hoàn thành khảo sát' : siteVisitWorkLabels[work]
  if (label) return <ConsultationListStatus status={work} label={label} />
  if (row.schedule?.scheduledAt || row.siteVisitAppointmentAt) return <ConsultationListStatus status="SCHEDULED" label="Đã có lịch" />
  if (row.status === 'IN_PROGRESS' && row.channel === 'ON_SITE') return <span>Chưa có lịch</span>
  return <ConsultationListStatus status={row.status} label={row.status === 'IN_PROGRESS' ? 'Đang tư vấn' : undefined} />
}

function ConsultationListDetailLink({ id }) {
  const { search } = useLocation()
  return <DetailAction to={`/app/consultations/${id}`} state={{ consultationListSearch: search }} />
}

function ConsultationListStatus({ status, label = statusLabels[status] ?? 'Không xác định' }) {
  const tone = ['COMPLETED', 'SURVEY_COMPLETED', 'Approved'].includes(status) ? 'success'
    : ['CANCELLED', 'Returned', 'NEEDS_REASSIGNMENT'].includes(status) ? 'danger'
    : ['NEW', 'PENDING_ACCEPTANCE', 'Pending', 'WAITING_DEPARTURE', 'WAITING_RETURN', 'UNINITIALIZED'].includes(status) ? 'warning'
    : 'info'
  return <StatusBadge status={status} label={label} tone={tone} />
}
