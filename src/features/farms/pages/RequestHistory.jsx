import { useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, StatusBadge, TablePagination } from '../../../shared/ui'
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

export default function RequestHistory({ types, farms }) {
  const [params, setParams] = useSearchParams()
  const type = types.some(([key]) => key === params.get('history')) ? params.get('history') : 'incident'
  const page = Math.max(1, Number(params.get('page')) || 1)
  const [endpoint, path] = sources[type]
  const expansion = type === 'expansion'
  const farmId = farms.find(f => f.id === Number(params.get('farmId')))?.id ?? farms[0]?.id
  const query = useApiQuery('history:' + endpoint + ':' + farmId + ':' + page, async signal => {
    if (!expansion) return api.request(endpoint, { query: { page }, signal })
    return { items: farmId ? await api.get(endpoint, { farmId }, signal) : [] }
  })
  return <>
    <div className="owner-requests__fields">
      <label>Loại yêu cầu<select value={type} onChange={e => setParams({ history: e.target.value })}>
        {types.map(([key, name]) => <option key={key} value={key}>{name}</option>)}
      </select></label>
      {expansion && <label>Nông trại<select disabled={farms.length === 1} value={farmId ?? ''} onChange={e => setParams({ history: type, farmId: e.target.value })}>
        {farms.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}
      </select></label>}
    </div>
    <DataTable caption="Lịch sử yêu cầu" rowKey="id" rows={query.data?.items ?? []} loading={query.loading}
      error={query.error?.message} columns={[
        { key: 'id', header: 'Mã', render: id => '#' + id },
        { key: 'farmId', header: 'Nông trại', render: (_, row) => row.zone?.farm ?? row.farmName ?? farms.find(f => f.id === (row.farmId ?? farmId))?.name ?? '—' },
        { key: 'description', header: 'Nội dung', render: (_, row) => [row.zone?.zone ?? row.zoneName ?? row.crop ?? row.deviceCode, row.description].filter(Boolean).join(' · ') || '—' },
        ...(['incident', 'crop'].includes(type) ? [{ key: 'reportedAt', header: 'Ngày gửi', render: displayTime }] : []),
        { key: 'status', header: 'Trạng thái', render: value => (expansion ? statusLabels : states)[value] ?? <StatusBadge status={value} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => <DetailAction to={path + row.id} state={{ requestHistory: params.toString() }} /> },
      ]} footer={query.data?.pagination?.totalPages > 1 && <TablePagination {...query.data.pagination} page={page}
        onPageChange={value => setParams({ history: type, page: value })} />} />
  </>
}
