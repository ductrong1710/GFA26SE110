import { useRequestBreadcrumbs } from '../../../shared/hooks/useRequestBreadcrumbs'
import { Link, Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import ApiState from '../../../shared/components/ApiState'
import { DataTable, PageHeader, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayTime } from '../../../shared/utils/display'
import { listPath, positiveId, unidentifiedDevice } from '../utils/incidentIntake.js'
import { IncidentForm } from '../components/IncidentForm.jsx'
import { IncidentDetail } from '../components/IncidentDetail.jsx'

const contextFields = ['missionId', 'farmId', 'zoneId', 'contractId', 'assignmentId', 'electronicRentalId']

function incidentParents(params, listUrl) {
  const parents = [{ to: listUrl, label: 'Sự cố thiết bị' }]
  if (positiveId(params.get('missionId'))) parents.push({ to: '/app/missions/' + params.get('missionId'), label: 'Nhiệm vụ #' + params.get('missionId') })
  else if (positiveId(params.get('farmId'))) {
    const query = new URLSearchParams({ farmId: params.get('farmId') })
    const zone = params.get('zoneId')
    if (positiveId(zone)) query.set('zoneId', zone)
    parents.push({ to: '/app/farms?' + query, label: positiveId(zone) ? 'Khu vực #' + zone : 'Nông trại #' + params.get('farmId') })
  } else if (positiveId(params.get('electronicRentalId'))) parents.push({
    to: '/app/rental-contracts/electronic/' + params.get('electronicRentalId'), label: 'Hợp đồng HĐ-' + params.get('electronicRentalId'),
  })
  else if (positiveId(params.get('contractId'))) parents.push({ to: '/app/rental-contracts?contractId=' + params.get('contractId'), label: 'Hợp đồng #' + params.get('contractId') })
  return parents
}

export default function DeviceIncidentsPage({ create = false }) {
  const { user, activeRole, can } = useAuth()
  const { id } = useParams()
  const [params, setParams] = useSearchParams()
  const navigate = useNavigate()
  const page = positiveId(params.get('page')) ? Number(params.get('page')) : 1
  const listUrl = listPath + (page > 1 ? '?page=' + page : '')
  const requests = useRequestBreadcrumbs()
  const parents = requests.length > 1 ? requests : [
    ...(can(P.INCIDENTS_CREATE) ? requests : []), ...incidentParents(params, listUrl),
  ]
  const identity = JSON.stringify([user?.id, activeRole])
  if (id) return <IncidentDetail key={identity + id} id={id} parents={parents} />
  const search = params.size ? '?' + params : ''
  if (!create && params.has('missionId')) return <Navigate replace to={listPath + '/new' + search} />
  if (create) {
    const invalid = contextFields.some(field => params.has(field) && !positiveId(params.get(field))) ||
      (params.has('zoneId') && !params.has('farmId')) || (params.has('assignmentId') && !params.has('contractId')) ||
      ['missionId', 'farmId', 'contractId', 'electronicRentalId'].filter(field => params.has(field)).length > 1
    const draftKey = JSON.stringify([identity, ...contextFields.map(field => params.get(field))])
    return <><PageHeader title="Báo sự cố" breadcrumbs={parents} />
      {invalid ? <p role="alert">{params.has('missionId') ? 'Nhiệm vụ liên kết không hợp lệ.' : 'Ngữ cảnh báo sự cố không hợp lệ.'}</p>
        : can(P.INCIDENTS_CREATE) && <IncidentForm key={draftKey} draftKey={draftKey}
          onSaved={incident => navigate(listPath + '/' + incident.id + search, { replace: true, state: { savedId: incident.id } })} />}
    </>
  }
  return <IncidentList page={page} listUrl={listUrl} onPageChange={next => setParams(next > 1 ? { page: next } : {})} />
}

function IncidentList({ page, listUrl, onPageChange }) {
  const { can, user, activeRole } = useAuth()
  const query = useApiQuery(`device-incidents:${user?.id}:${activeRole}:${page}`, signal => api.request('/api/device-incidents', { query: { page }, signal }))
  const suffix = listUrl.slice(listPath.length)
  return <><PageHeader title="Sự cố thiết bị" description="Báo và theo dõi sự cố thiết bị tại nông trại."
    actions={can(P.INCIDENTS_CREATE) && <Link className="app-ui-button app-ui-button--primary" to={listPath + '/new' + suffix}>Báo sự cố</Link>} />
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Sự cố thiết bị" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: 'Sự cố' }, { key: 'farmId', header: 'Nông trại' }, { key: 'deviceCode', header: 'Thiết bị', render: value => value || unidentifiedDevice },
      { key: 'description', header: 'Mô tả' }, { key: 'reportedAt', header: 'Thời điểm báo cáo', render: displayTime },
      { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      { key: 'action', header: 'Thao tác', render: (_, row) => <Link to={listPath + '/' + row.id + suffix}>Mở sự cố #{row.id}</Link> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={onPageChange} disabled={query.loading} label="Phân trang sự cố" />} />
  </>
}
