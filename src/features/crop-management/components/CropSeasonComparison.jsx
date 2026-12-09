import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import { DataTable, SectionCard } from '../../../shared/ui'

import { cultivationActivityLabels } from '../../../shared/constants/operationLabels'

export default function CropSeasonComparison({ ids, description }) {
  const params = new URLSearchParams(ids.map(id => ['ids', String(id)]))
  const path = `/api/crop-seasons/compare?${params}`
  const query = useApiQuery(path, signal => api.request(path, { signal }))
  return <SectionCard title="So sánh mùa vụ" description={description}>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Kết quả các mùa vụ đã chọn" missingValue="Chưa có dữ liệu cho tiêu chí này." rows={query.data ?? []} loading={query.loading} columns={[
      { key: 'name', header: 'Mùa vụ' }, { key: 'crop', header: 'Cây trồng' }, { key: 'areaHectares', header: 'Diện tích (ha)' },
      { key: 'startDate', header: 'Bắt đầu' }, { key: 'endDate', header: 'Kết thúc' }, { key: 'durationDays', header: 'Số ngày' },
      { key: 'yieldKg', header: 'Sản lượng (kg)' }, { key: 'totalCostVnd', header: 'Chi phí (VNĐ)' }, { key: 'revenueVnd', header: 'Doanh thu (VNĐ)' },
      { key: 'profitVnd', header: 'Lợi nhuận (VNĐ)' }, { key: 'activities', header: 'Hoạt động canh tác',
        render: counts => counts.map(item => `${cultivationActivityLabels[item.type] ?? 'Không xác định'} (${item.count})`).join(', ') || 'Chưa ghi nhận' },
    ]} />
  </SectionCard>
}
