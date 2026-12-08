import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { DataTable, SectionCard } from './ui'

import { cultivationActivityLabels } from '../../config/operationLabels'

export default function CropSeasonComparison({ ids, description }) {
  const params = new URLSearchParams(ids.map(id => ['ids', String(id)]))
  const path = `/api/crop-seasons/compare?${params}`
  const query = useApiQuery(path, signal => api.request(path, { signal }))
  return <SectionCard title="So sánh mùa vụ" description={description}>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Kết quả các mùa vụ đã chọn" missingValue="No data recorded for this criterion." rows={query.data ?? []} loading={query.loading} columns={[
      { key: 'name', header: 'Mùa vụ' }, { key: 'crop', header: 'Cây trồng' }, { key: 'areaHectares', header: 'Diện tích (ha)' },
      { key: 'startDate', header: 'Bắt đầu' }, { key: 'endDate', header: 'Kết thúc' }, { key: 'durationDays', header: 'Số ngày' },
      { key: 'yieldKg', header: 'Sản lượng (kg)' }, { key: 'totalCostVnd', header: 'Chi phí (VNĐ)' }, { key: 'revenueVnd', header: 'Doanh thu (VNĐ)' },
      { key: 'profitVnd', header: 'Lợi nhuận (VNĐ)' }, { key: 'activities', header: 'Hoạt động canh tác',
        render: counts => counts.map(item => `${cultivationActivityLabels[item.type] ?? 'Không xác định'} (${item.count})`).join(', ') || 'Chưa ghi nhận' },
    ]} />
  </SectionCard>
}
