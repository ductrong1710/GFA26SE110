import { Link } from 'react-router-dom'
import { EmptyState, SectionCard } from '../../../shared/ui'
import { cultivationActivityLabels } from '../../../shared/constants/operationLabels'
import CropSeasonComparison from '../../crop-management/components/CropSeasonComparison'

export default function DashboardOperations({ data, admin = false }) {
  if (!data) return <p>Chưa có tổng hợp vận hành.</p>
  return <>
    <SectionCard title="Công việc vận hành" description="Công việc chờ hoàn thành hoặc phê duyệt">
      <p><Link to="/app/installation-jobs">{data.openInstallations} công việc lắp đặt</Link></p>
      <p><Link to="/app/service-jobs">{data.openMaintenance} công việc bảo trì</Link></p>
      <p><Link to="/app/service-jobs">{data.openRepairs} công việc sửa chữa</Link></p>
    </SectionCard>
    <SectionCard title="Hợp đồng thuê" actions={<Link to="/app/rental-contracts">Xem hợp đồng</Link>}>
      <p>{data.activeRentals} hợp đồng đang hiệu lực</p>
      <p>{data.expiringRentals} hợp đồng sắp hết hạn trong {data.warningDays} ngày</p>
      <p>{data.expiredRentals} hợp đồng hết hạn đang chờ gia hạn hoặc kết thúc</p>
    </SectionCard>
    <SectionCard title="Hoạt động canh tác gần đây" description={`${data.activeSeasons} mùa vụ đang diễn ra`}
      actions={<Link to="/app/crop-seasons">{admin ? 'Xem mùa vụ' : 'Xem và so sánh mùa vụ'}</Link>}>
      {data.recentCultivation.length ? <ul>{data.recentCultivation.map(activity => <li key={activity.id}>
        <strong>{activity.seasonName}</strong> · {cultivationActivityLabels[activity.type] ?? 'Không xác định'} · <time dateTime={activity.date}>{activity.date}</time>
        <p>{activity.description}</p>
      </li>)}</ul> : <EmptyState title="Chưa ghi nhận hoạt động canh tác" />}
    </SectionCard>
    {!admin && (data.recentOwnedSeasonIds?.length === 2
      ? <CropSeasonComparison ids={data.recentOwnedSeasonIds} description="Hai mùa vụ được tạo gần nhất tại nông trại này." />
      : <SectionCard title="So sánh mùa vụ"><p>Cần ít nhất hai mùa vụ tại nông trại này để so sánh.</p></SectionCard>)}
  </>
}
