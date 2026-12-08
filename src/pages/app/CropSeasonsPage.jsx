import { useState } from 'react'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from '../../components/app/ApiState'
import CultivationLog, { CultivationActivityForm } from '../../components/app/CultivationLog'
import CropSeasonComparison from '../../components/app/CropSeasonComparison'
import CropSeasonCompletion from '../../components/app/CropSeasonCompletion'
import CropSeasonForm from '../../components/app/CropSeasonForm'
import CropReportForm from '../../components/app/CropReportForm'
import CropSupportDetail from '../../components/app/CropSupportDetail'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { getStatusLabel } from '../../components/app/ui/uiState'

export default function CropSeasonsPage() {
  const { can, user } = useAuth()
  const [selected, setSelected] = useState([])
  const [page, setPage] = useState(1)
  const [id, setId] = useState(null)
  const [form, setForm] = useState(null)
  const [notice, setNotice] = useState('')
  const [support, setSupport] = useState(null)
  const [supportBusy, setSupportBusy] = useState(false)
  const list = useApiQuery(`seasons:${page}`, signal => api.request('/api/crop-seasons', { query: { page }, signal }))
  const detail = useApiQuery(`season:${id}`, signal => api.request(`/api/crop-seasons/${id}`, { signal }), id !== null)
  const season = detail.data
  function saved(row) {
    setForm(null)
    setSelected([])
    setId(row.id)
    if (row.id === id) detail.replaceData(row)
    list.reload()
    setNotice('Đã lưu mùa vụ.')
  }
  return <>
    <PageHeader title="Mùa vụ" description="Theo dõi cây trồng và kết quả từng mùa vụ." />
    {can(P.CROP_SEASONS_MANAGE) && !form && <button onClick={() => setForm('create')}>Tạo mùa vụ</button>}
    {(form === 'create' || form === 'edit') && <CropSeasonForm key={form} season={form === 'edit' ? season : null} onSaved={saved} onCancel={() => setForm(null)} />}
    {notice && <p role="status">{notice}</p>}
    <ApiState loading={list.loading} error={list.error} reload={list.reload} />
    <DataTable caption="Mùa vụ" rows={list.data?.items ?? []} loading={list.loading} columns={[
      { key: 'name', header: 'Mùa vụ' }, { key: 'crop', header: 'Cây trồng' }, { key: 'farmId', header: 'Nông trại' },
      { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      ...(can(P.CROP_SEASONS_MANAGE) ? [{ key: 'compare', header: 'So sánh', render: (_, row) => row.ownerId === user.id &&
        <input type="checkbox" aria-label={`So sánh mùa vụ #${row.id}`} checked={selected.includes(row.id)}
          disabled={selected.length >= 50 && !selected.includes(row.id)}
          onChange={event => setSelected(event.target.checked ? [...selected, row.id] : selected.filter(id => id !== row.id))} /> }] : []),
      { key: 'open', header: 'Chi tiết', render: (_, row) => <button disabled={Boolean(form) || supportBusy} onClick={() => { setId(row.id); setNotice(''); setSupport(null) }}>Mở mùa vụ #{row.id}</button> },
    ]} footer={list.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={list.data.pagination.totalPages} pageSize={list.data.pagination.pageSize}
      totalItems={list.data.pagination.totalItems} onPageChange={setPage} disabled={list.loading} label="Phân trang danh sách mùa vụ" />} />
    {selected.length > 0 && <p>{selected.length} đã chọn · Chọn từ 2 đến 50 mùa vụ để so sánh. <button onClick={() => setSelected([])}>Bỏ chọn</button></p>}
    {can(P.CROP_SEASONS_MANAGE) && selected.length >= 2 && <CropSeasonComparison ids={selected} />}
    <ApiState loading={detail.loading} error={detail.error} reload={detail.reload} />
    {season && <SectionCard title={season.name}>
      <dl>{[
        ['Cây trồng', season.crop], ['Nông trại', season.farmId], ['Khu vực', season.zoneId ?? 'Toàn bộ nông trại'],
        ['Trạng thái', getStatusLabel(season.status)], ['Diện tích (ha)', season.areaHectares], ['Tuổi cây (ngày)', season.cropAgeDays],
        ['Ngày bắt đầu', season.startDate], ['Ngày kết thúc dự kiến', season.expectedEndDate], ['Ghi chú', season.notes],
        ['Ngày kết thúc', season.endDate], ['Sản lượng (kg)', season.yieldKg], ['Tổng chi phí (VNĐ)', season.totalCostVnd],
        ['Doanh thu (VNĐ)', season.revenueVnd], ['Ghi chú khi hoàn thành', season.completionNotes],
      ].map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value ?? '—'}</dd></div>)}</dl>
      {!form && can(P.CROP_SEASONS_MANAGE) && season.ownerId === user.id && season.status === 'ACTIVE' && <><button onClick={() => setForm('edit')}>Chỉnh sửa mùa vụ</button>
        <button onClick={() => setForm('activity')}>Ghi hoạt động</button>
        <button onClick={() => setForm('complete')}>Hoàn thành mùa vụ</button></>}
      {form === 'activity' && <CultivationActivityForm season={season} onSaved={saved} onCancel={() => setForm(null)} />}
      {!form && can(P.CROP_SUPPORT_CREATE) && season.ownerId === user.id && <button disabled={supportBusy} onClick={() => setForm('report')}>Báo cáo dấu hiệu bất thường của cây trồng</button>}
      {form === 'report' && <><CropReportForm key={season.id} initialSeason={season} busy={supportBusy} onBusyChange={setSupportBusy}
        onSaved={row => { setSupport(row); setForm(null); setNotice('Đã gửi báo cáo tình trạng cây trồng. Mùa vụ tiếp tục theo trạng thái hiện tại.') }} />
        <button disabled={supportBusy} onClick={() => setForm(null)}>Hủy báo cáo</button></>}
      {support && <CropSupportDetail key={`support:${support.id}`} report={support} onSaved={setSupport} busy={supportBusy} onBusyChange={setSupportBusy}
        onReload={async () => { try { setSupport(await api.request(`/api/crop-condition-reports/${support.id}`)) } catch (error) { setNotice(error.message) } }} />}
      <CultivationLog key={`journal:${season.id}`} season={season} />
      {form === 'complete' && <CropSeasonCompletion season={season} onSaved={saved} onCancel={() => setForm(null)} />}
    </SectionCard>}
  </>
}
