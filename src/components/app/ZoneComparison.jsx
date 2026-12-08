import { compareZoneAnalytics, compareSensorAnalytics, formatMetric } from '../../services/api/analytics'
import { ChartCard, DataTable } from './ui'
import EnvironmentalChart from './EnvironmentalChart'
import { useAuth } from '../../context/AuthContext'
import { useApiQuery } from '../../services/api/useApiQuery'
import { api } from '../../services/api'
import { parseAnalyticsTime, validateAnalyticsRange } from '../../services/api/analytics'
import ApiState from './ApiState'

export default function ZoneComparison({ operations, workspace, filters }) {
  const type = (operations.sensorTypes ?? []).find(({ id }) => id === Number(filters.typeId))
  const { user, activeRole } = useAuth()
  const data = type?.unit?.trim() ? compareZoneAnalytics(operations, workspace, filters) : null
  const zoneIds = data?.zones.map(zone => zone.id) ?? []
  const query = useApiQuery(`compare:${user?.id}:${activeRole}:${JSON.stringify(filters)}:${zoneIds.join(',')}`, async signal => {
    const from = new Date(parseAnalyticsTime(filters.from)).toISOString()
    const to = new Date(parseAnalyticsTime(filters.to)).toISOString()
    const summaries = []
    // The comparison endpoint accepts up to 20 zones per request.
    for (let start = 0; start < zoneIds.length; start += 20) {
      const batch = zoneIds.slice(start, start + 20)
      const rows = await api.get('/api/zones/compare', { zoneIds: batch.join(','), sensorTypeId: type.id, from, to }, signal)
      summaries.push(...rows)
    }
    return summaries
  }, Boolean(type) && zoneIds.length > 0 && !validateAnalyticsRange(filters))
  if (!data) return <ChartCard title="So sánh khu vực"><p role="alert">Chỉ có thể so sánh kết quả đo cùng loại và đơn vị.</p></ChartCard>
  const summaries = query.data ? query.data.map(r => ({ id: r.zoneId, name: r.zoneName, count: r.readingCount, min: r.minimum, max: r.maximum, average: r.average })) : data.summaries
  return <ChartCard title="So sánh khu vực" description={`${type?.name} · So sánh tất cả khu vực của nông trại đã chọn trong cùng khoảng thời gian. Bộ lọc khu vực và cảm biến áp dụng cho các phần khác.`} caption="Khu vực chưa đủ cảm biến được ghi là chưa có dữ liệu. Thống kê lịch sử gồm cả kết quả đo trước khi cảm biến mất kết nối.">
    <ApiState {...query} />
    <EnvironmentalChart series={data.series} zones={data.zones} type={type} label="Biểu đồ so sánh khu vực" />
    <DataTable caption="Tổng hợp so sánh khu vực" rows={summaries} columns={[
      { key: 'name', header: 'Khu vực' }, ...['min', 'max', 'average'].map((key) => ({ key, header: `${key === 'average' ? 'Trung bình' : key === 'min' ? 'Thấp nhất' : 'Cao nhất'} (${type?.unit})`, render: (value) => formatMetric(value, type) })), { key: 'count', header: 'Kết quả đo' },
    ]} />
    <h3>So sánh cảm biến</h3>
    <p>So sánh từng cảm biến cùng loại trong khu vực hoặc nông trại đã chọn và trong cùng khoảng thời gian.</p>
    <DataTable caption="Tổng hợp so sánh cảm biến" rows={compareSensorAnalytics(operations, workspace, filters)} columns={[
      { key: 'name', header: 'Cảm biến' }, { key: 'code', header: 'Mã thiết bị' },
      ...['min', 'max', 'average'].map(key => ({ key, header: `${key} (${type?.unit ?? ''})`, render: value => formatMetric(value, type) })),
      { key: 'count', header: 'Kết quả đo' },
    ]} />
  </ChartCard>
}
