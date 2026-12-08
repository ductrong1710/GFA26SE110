import { useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import SurveyPanel from './SurveyPanel'
import ProposalPanel from './ProposalPanel'
import { DataTable, EmptyState, SectionCard, TablePagination } from './ui'

export default function FarmSurveys({ farmId }) {
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const query = useApiQuery(`farm-survey-consultations:${farmId}:${page}`, signal => api.request(`/api/farms/${farmId}/survey-consultations`, { query: { page }, signal }))
  return <SectionCard title="Hồ sơ khảo sát và phương án" description="Tra cứu yêu cầu của khách hàng, các phiên bản khảo sát do AE ghi nhận và phương án thiết bị liên quan.">
    <ApiState {...query} />
    {!query.loading && !query.error && !query.data?.items.length && <EmptyState title="Chưa có hồ sơ khảo sát" description="Yêu cầu khảo sát và bản ghi của AE sẽ xuất hiện tại đây sau khi được liên kết với nông trại." />}
    <DataTable vietnamese caption="Yêu cầu tư vấn và khảo sát của nông trại" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: 'Mã yêu cầu', render: id => `#${id}` },
      { key: 'serviceNeed', header: 'Nhu cầu khách hàng', render: value => value || 'Chưa ghi nhận' },
      { key: 'action', header: 'Hồ sơ', render: (_, row) => <button type="button" className="app-ui-button" aria-expanded={selected === row.id}
        onClick={() => setSelected(selected === row.id ? null : row.id)}>{selected === row.id ? 'Đóng hồ sơ' : 'Mở hồ sơ khảo sát'}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize} totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang hồ sơ khảo sát" />} />
    {selected && <SurveyPanel key={selected} consultationId={selected} editable={false} />}
    {selected && <ProposalPanel key={`proposal:${selected}`} consultationId={selected} detailsInDialog />}
  </SectionCard>
}
