import { useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, EmptyState, StatusBadge, TablePagination } from '../../../shared/ui'
import DetailAction from '../../../shared/ui/DetailAction'
import { states } from '../../rentals/utils/rentalSupplement'
import { statusLabels } from '../../rentals/utils/zoneExpansion'
import { displayTime } from '../../../shared/utils/display'

const sources = {
  incident: ['/api/device-incidents', '/app/device-incidents/'],
  crop: ['/api/crop-condition-reports', '/app/crop-support?reportId='],
  equipment: ['/api/rental-supplements', '/app/rental-supplements/'],
  expansion: ['/api/zone-expansions', '/app/zone-expansions/'],
}

const pageSize = 20

export default function RequestHistory({ type, farms, title }) {
  const [params, setParams] = useSearchParams()
  const page = Math.max(1, Number.parseInt(params.get('page'), 10) || 1)
  const [endpoint, path] = sources[type]
  const expansion = type === 'expansion'
  const farmId = farms.find(f => f.id === Number(params.get('farmId')))?.id ?? farms[0]?.id
  const query = useApiQuery('history:' + endpoint + ':' + (expansion ? farmId : page), async signal => {
    if (!expansion) return api.request(endpoint, { query: { page, pageSize }, signal })
    return { items: farmId ? await api.get(endpoint, { farmId }, signal) : [] }
  })
  const items = query.data?.items ?? []
  const totalPages = Math.max(1, Math.ceil(items.length / pageSize))
  const current = expansion ? Math.min(page, totalPages) : page
  const pagination = expansion ? { totalItems: items.length, totalPages, pageSize } : query.data?.pagination
  const rows = expansion ? items.slice((current - 1) * pageSize, current * pageSize) : items
  const filters = expansion && farmId ? { farmId } : {}
  const history = new URLSearchParams({ history: type, ...filters, page: current }).toString()
  return <>
    {expansion && farms.length > 1 && <div className="owner-requests__fields">
      <label>Nông trại<select value={farmId} onChange={e => setParams({ farmId: e.target.value })}>
        {farms.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}
      </select></label>
    </div>}
    <DataTable vietnamese caption={title} rowKey="id" rows={rows} loading={query.loading}
      emptyState={<EmptyState title="Chưa có yêu cầu nào" />}
      error={query.error?.message} columns={[
        { key: 'id', header: 'Mã', render: id => '#' + id },
        { key: 'farmId', header: 'Nông trại', render: (_, row) => row.zone?.farm ?? row.farmName ?? farms.find(f => f.id === (row.farmId ?? filters.farmId))?.name ?? '—' },
        { key: 'description', header: 'Nội dung', render: (_, row) => [row.zone?.zone ?? row.zoneName ?? row.crop ?? row.deviceCode, row.description].filter(Boolean).join(' · ') || '—' },
        ...(['incident', 'crop'].includes(type) ? [{ key: 'reportedAt', header: 'Ngày gửi', render: displayTime }] : []),
        { key: 'status', header: 'Trạng thái', render: value => (expansion ? statusLabels : states)[value] ?? <StatusBadge status={value} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <DetailAction to={path + row.id} state={{ requestHistory: history }} /> },
      ]} footer={pagination && !query.error && !query.loading && <TablePagination {...pagination} page={current}
        label={'Phân trang ' + title.toLowerCase()} itemLabel="yêu cầu"
        onPageChange={value => setParams({ ...filters, page: value }, { replace: true })} />} />
  </>
}
