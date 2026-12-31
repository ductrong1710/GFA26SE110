import { useRequestBreadcrumbs } from '../../../shared/hooks/useRequestBreadcrumbs'
import { useSearchParams } from 'react-router-dom'
import { useState } from 'react'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import CropReportForm from '../components/CropReportForm'
import CropSupportDetail from '../components/CropSupportDetail'
import ApiState from '../../../shared/components/ApiState'
import { DataTable, PageHeader, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayTime } from '../../../shared/utils/display'

export default function CropSupportPage() {
  const { can } = useAuth()
  const [params] = useSearchParams()
  const reportId = Number(params.get('reportId')) || null
  const parents = useRequestBreadcrumbs()
  const owner = can(P.CROP_SUPPORT_CREATE)
  const [page, setPage] = useState(1)
  const [id, setId] = useState(reportId)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const query = useApiQuery(`crop-reports:${page}`, signal => api.request('/api/crop-condition-reports', { query: { page }, signal }))
  const detail = useApiQuery(`crop-report:${id}`, signal => api.request(`/api/crop-condition-reports/${id}`, { signal }), id !== null)
  function saved(row) { setId(row.id); if (row.id === id) detail.replaceData(row); query.reload(); setNotice('Đã lưu báo cáo cây trồng.') }
  async function reloadReport() {
    if (busy) return
    setBusy(true)
    try { detail.replaceData(await api.request(`/api/crop-condition-reports/${id}`)) }
    catch (error) { setNotice(error.message) }
    finally { setBusy(false) }
  }
  return <>
    {owner && <PageHeader title={reportId ? "Báo cáo cây trồng #" + id : "Hỗ trợ cây trồng"} breadcrumbs={parents} />}
    {owner && !reportId && <CropReportForm onSaved={saved} busy={busy} onBusyChange={setBusy} />}
    {notice && <p role="status">{notice}</p>}
    <ApiState loading={detail.loading} error={detail.error} reload={reloadReport} />
    {detail.data && <CropSupportDetail key={detail.data.id} report={detail.data} onSaved={saved} onReload={reloadReport} onBusyChange={setBusy} busy={busy} />}
    {!reportId && <><ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Báo cáo cây trồng" rows={query.data?.items ?? []} loading={query.loading} columns={[
      { key: 'id', header: 'Báo cáo' }, { key: 'farmId', header: 'Nông trại' }, { key: 'crop', header: 'Cây trồng' },
      { key: 'description', header: 'Triệu chứng' }, { key: 'reportedAt', header: 'Thời điểm báo cáo', render: displayTime },
      { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button disabled={busy} onClick={() => { setId(row.id); setNotice('') }}>Mở báo cáo cây trồng #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang báo cáo cây trồng" />} /></>}
  </>
}
