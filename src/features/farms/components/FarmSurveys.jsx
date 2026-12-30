import { positiveRouteNumber } from '../../../shared/utils/routeParams'
import { farmSurveyPath } from '../utils/farmNavigation'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { Link, useSearchParams } from 'react-router-dom'
import ApiState from '../../../shared/components/ApiState'
import { DataTable, EmptyState, SectionCard, TablePagination } from '../../../shared/ui'

export default function FarmSurveys({ farmId }) {
  const [params, setParams] = useSearchParams()
  const page = positiveRouteNumber(params.get('surveyPage'), 1)
  function setPage(number) {
    const next = new URLSearchParams(params)
    next.set('farmId', farmId)
    if (number > 1) next.set('surveyPage', number)
    else next.delete('surveyPage')
    setParams(next, { replace: true, state: { preserveScroll: true } })
  }
  const query = useApiQuery(`farm-survey-consultations:${farmId}:${page}`, signal => api.request(`/api/farms/${farmId}/survey-consultations`, { query: { page }, signal }))
  return <SectionCard title="Hồ sơ khảo sát và phương án" description="Tra cứu yêu cầu của khách hàng, các phiên bản khảo sát do AE ghi nhận và phương án thiết bị liên quan.">
    <ApiState {...query} />
    {!query.loading && !query.error && !query.data?.items.length && <EmptyState title="Chưa có hồ sơ khảo sát" description="Yêu cầu khảo sát và bản ghi của AE sẽ xuất hiện tại đây sau khi được liên kết với nông trại." />}
    <DataTable vietnamese caption="Yêu cầu tư vấn và khảo sát của nông trại" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: 'Mã yêu cầu', render: id => `#${id}` },
      { key: 'serviceNeed', header: 'Nhu cầu khách hàng', render: value => value || 'Chưa ghi nhận' },
      { key: 'action', header: 'Hồ sơ', render: (_, row) => <Link className="app-ui-button" to={farmSurveyPath(farmId, row.id, params)}>Mở hồ sơ khảo sát</Link> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize} totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang hồ sơ khảo sát" />} />
  </SectionCard>
}
