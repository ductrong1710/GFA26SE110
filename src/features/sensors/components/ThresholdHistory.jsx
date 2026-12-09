import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayTime } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import { DataTable } from '../../../shared/ui'

export default function ThresholdHistory({ channel }) {
  const [page, setPage] = useState(1)
  const query = useApiQuery(`threshold-history:${channel.id}:${page}`, signal =>
    api.request(`/api/sensor-channels/${channel.id}/threshold/history`, { query: { page }, signal }))
  return <section aria-label="Lịch sử thay đổi ngưỡng"><h3>Lịch sử ngưỡng · {channel.channelCode}</h3>
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Cấu hình ngưỡng đã ghi nhận" rows={query.data?.items ?? []} loading={query.loading} columns={[
      { key: 'changedAt', header: 'Ngày ghi nhận', render: displayTime },
      { key: 'changedByUserId', header: 'Người thay đổi', render: id => id == null ? 'Cấu hình cũ' : `Người dùng #${id}` },
      { key: 'minValue', header: 'Thấp nhất' }, { key: 'maxValue', header: 'Cao nhất' },
      { key: 'dataTimeoutMinutes', header: 'Thời gian chờ (phút)' }, { key: 'lowBatteryPercent', header: 'Ngưỡng pin yếu (%)' },
      { key: 'isEnabled', header: 'Quy tắc', render: enabled => enabled ? 'Đã bật' : 'Đã tắt' },
    ]} />
    <button type="button" disabled={page === 1 || query.loading} onClick={() => setPage(page - 1)}>Thay đổi mới hơn</button>
    <button type="button" disabled={query.loading || page >= (query.data?.pagination?.totalPages ?? 0)} onClick={() => setPage(page + 1)}>Thay đổi cũ hơn</button>
  </section>
}
