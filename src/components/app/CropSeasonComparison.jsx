import { displayStatus } from '../../utils/vietnamese.js'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'
import { DataTable, SectionCard } from './ui'

export default function CropSeasonComparison({ ids, description }) {
  const params = new URLSearchParams(ids.map(id => ['ids', String(id)]))
  const path = `/api/crop-seasons/compare?${params}`
  const query = useApiQuery(path, signal => api.request(path, { signal }))
  return <SectionCard title="So sánh mùa vụ" description={description}>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Kết quả mùa vụ đã chọn" missingValue="Chưa có dữ liệu cho tiêu chí này." rows={query.data ?? []} loading={query.loading} columns={[
      { key: 'name', header: "Mùa vụ" }, { key: 'crop', header: "Cây trồng" }, { key: 'areaHectares', header: "Diện tích (ha)" },
      { key: 'startDate', header: "Bắt đầu" }, { key: 'endDate', header: "Kết thúc" }, { key: 'durationDays', header: "Số ngày" },
      { key: 'yieldKg', header: "Sản lượng (kg)" }, { key: 'totalCostVnd', header: "Chi phí (đồng)" }, { key: 'revenueVnd', header: "Doanh thu (đồng)" },
      { key: 'profitVnd', header: "Lợi nhuận (đồng)" }, { key: 'activities', header: "Hoạt động canh tác",
        render: counts => counts.map(item => `${displayStatus(item.type)} (${item.count})`).join(', ') || "Chưa ghi nhận" },
    ]} />
  </SectionCard>
}
