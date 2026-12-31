import '../styles/survey-verifications.css'
import { useLocation, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, FilterBar, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import DetailAction from '../../../shared/ui/DetailAction'
import ApiState from '../../../shared/components/ApiState'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import { displayVietnameseTime } from '../../../shared/utils/display'
import { VerificationTable } from '../../consultations/components/SurveyVerification'

const route = '/app/survey-verifications'
const endpoint = '/api/installation-jobs/survey-verifications'

export default function SurveyVerificationsPage() {
  const { jobId } = useParams()
  const { state } = useLocation()
  const summary = state?.verificationRow
  const row = String(summary?.id) === jobId ? summary : null
  const [params, setParams] = useSearchParams()
  const requestedPage = Number(params.get('page'))
  const page = requestedPage > 0 && requestedPage <= 21474836 && Number.isInteger(requestedPage) ? requestedPage : 1
  const search = (params.get('search') ?? '').trim().slice(0, 255)
  const list = route + (params.size ? '?' + params : '')
  const query = useApiQuery('survey-verifications:' + JSON.stringify([jobId, page, search]), signal =>
    jobId ? api.request(endpoint + '/' + encodeURIComponent(jobId), { signal })
      : api.request(endpoint, { query: { page, search: search || undefined }, signal }))
  const { data, loading, error, reload } = query
  if (jobId) return <div className="app-ui app-ui-page app-ui-stack survey-comparisons">
    <Breadcrumb parents={[{ to: list, label: 'Kết quả xác minh' }]} current={row ? 'Chi tiết xác minh hồ sơ #' + row.consultationId : data?.farmName || 'Chi tiết xác minh'} />
    <ApiState loading={loading} error={error} reload={reload} vietnamese />
    {data && !error && <SectionCard title="Kết quả xác minh của kỹ thuật viên">
      <dl className="survey-comparisons__facts">
        {row && <div><dt>Khách hàng</dt><dd>{row.customerName}</dd></div>}
        <div><dt>Trang trại</dt><dd>{data.farmName}</dd></div>
        {data.surveyVerification?.reportId && <div><dt>Báo cáo lắp đặt</dt><dd>#{data.surveyVerification.reportId}</dd></div>}
        {row?.submittedAt && <div><dt>Ngày gửi báo cáo</dt><dd>{displayVietnameseTime(row.submittedAt)}</dd></div>}
      </dl>
      {data.surveyVerification?.checks?.length ? <>
        <VerificationTable verification={data.surveyVerification} installationTable clientPageSize={10} />
      </> : row && !row.submittedAt && !data.surveyVerification
        ? <p>Kỹ thuật viên chưa gửi báo cáo lắp đặt. Kết quả xác minh sẽ hiển thị tại đây sau khi gửi.</p>
        : <p>Chưa có kết quả xác minh cho khảo sát này.</p>}
    </SectionCard>}
  </div>
  const pagination = data?.pagination
  return <div className="app-ui app-ui-page app-ui-stack survey-comparisons">
    <FilterBar onSubmit={event => setParams({ search: new FormData(event.currentTarget).get('search').trim() })}
      actions={<button type="submit" className="app-ui-button">Tìm kiếm</button>}>
      <label>Tìm kiếm<input key={search} name="search" type="search" maxLength={255} defaultValue={search} placeholder="Khách hàng hoặc trang trại" /></label>
    </FilterBar>
    <DataTable vietnamese caption="Kết quả xác minh" rows={data?.items ?? []} loading={loading}
      error={error?.message} errorAction={<button type="button" className="app-ui-button" onClick={reload}>Thử lại</button>}
      columns={[
        { key: 'consultationId', header: 'Mã hồ sơ', render: value => '#' + value },
        { key: 'customerName', header: 'Khách hàng' },
        { key: 'farmName', header: 'Trang trại' },
        { key: 'submittedAt', header: 'Ngày gửi báo cáo', render: value => value ? displayVietnameseTime(value) : 'Chưa gửi' },
        { key: 'status', header: 'Trạng thái', render: (_, row) => row.submittedAt
          ? <StatusBadge status="SUCCESS" label="Đã gửi báo cáo" /> : <StatusBadge status="WARNING" label="Chờ báo cáo" /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <DetailAction
          to={route + '/' + row.id + (params.size ? '?' + params : '')} state={{ verificationRow: row }} /> },
      ]} footer={pagination?.totalItems > 0 && <TablePagination page={page} totalPages={pagination.totalPages}
        pageSize={pagination.pageSize} totalItems={pagination.totalItems} onPageChange={next => setParams({ search, page: next })} />} />
  </div>
}
