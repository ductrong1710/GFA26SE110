import DetailAction from '../../../shared/ui/DetailAction'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, TablePagination, StatusBadge } from '../../../shared/ui'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { states } from '../../rentals/utils/rentalSupplement'

const retrievalLabels = {
  Scheduled: 'Đã phân công', OnSite: 'Đang thu hồi', Reported: 'Chờ duyệt báo cáo',
  RevisionRequested: 'Cần chỉnh báo cáo', Approved: 'Đã duyệt báo cáo', Completed: 'Đã hoàn tất',
  Incomplete: 'Còn số sê-ri cần xử lý', Cancelled: 'Đã hủy',
}

export default function StockSourceList({ source, title, page, onPageChange }) {
  const trips = source === 'rental-retrievals'
  const service = source === 'service-jobs'
  const query = useApiQuery(['stock-source', source, page].join(':'), signal =>
    api.request('/api/' + source, { signal, query: trips ? undefined : { page } }))
  const pagination = query.data?.pagination
  const context = service ? [{ key: 'deviceCode', header: 'Thiết bị' }, { key: 'scheduledAt', header: 'Lịch hẹn', render: time }]
    : trips ? [{ key: 'farm', header: 'Trang trại' }, { key: 'technician', header: 'Kỹ thuật viên' },
      { key: 'appointmentAt', header: 'Lịch thu hồi', render: time }]
      : [{ key: 'customer', header: 'Khách hàng' }, { key: 'zone', header: 'Phạm vi', render: zone => zone.farm + ' · ' + zone.zone }]
  return <section>
    <h2>{title}</h2>
    <p>{service ? 'Mở công việc để đối chiếu phiếu vật tư theo từng lượt, kể cả phiếu đã trả hoặc hủy.'
      : trips ? 'Chỉ tính nhập kho sau khi đối soát từng thiết bị.' : 'Đối chiếu yêu cầu thuê với phạm vi thiết bị cần cấp.'}</p>
    <DataTable vietnamese caption={title} loading={query.loading} error={query.error?.message}
      errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
      rows={(trips ? query.data?.trips : query.data?.items) ?? []} clientPageSize={trips ? 10 : 0}
      columns={[
        { key: 'id', header: service ? 'Công việc' : trips ? 'Chuyến' : 'Yêu cầu', render: id => '#' + id },
        ...context,
        { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value}
          label={service ? undefined : (trips ? retrievalLabels : states)[value]} /> },
        { key: 'action', header: 'Đối chiếu', render: (_, row) => service
          ? <Link className="app-ui-button" state={{ serviceJobParent: { to: '/app/inventory/stock-requests?source=service-jobs&page=' + page, label: title } }}
              to={'/app/' + source + '/' + row.id + '?materials=list'}>Phiếu vật tư</Link>
          : <DetailAction to={'/app/' + source + '/' + row.id} /> },
      ]} footer={pagination && <TablePagination {...pagination} page={page} onPageChange={onPageChange} />} />
  </section>
}
