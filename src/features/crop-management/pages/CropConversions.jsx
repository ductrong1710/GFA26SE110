import { Link, useParams } from 'react-router-dom'
import ApiState from '../../../shared/components/ApiState'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import { DataTable, PageHeader, SectionCard, StatusBadge } from '../../../shared/ui'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { endpoint, statuses, date, cropConversionPath } from '../constants/cropConversion.js'
import { CropFlexLimit } from '../components/CropConversionZoneAction.jsx'
import { DeviceList, PlanEditor } from '../components/ConversionPlan.jsx'
import { ConversionDecisions } from '../components/ConversionDecisions.jsx'
import { CropSettlementPayments } from '../components/CropSettlementPayments.jsx'
import { Boundaries } from '../components/ConversionBoundaries.jsx'

export { cropConversionPath } from '../constants/cropConversion.js'
export { useCropConversion } from '../hooks/useCropConversion.js'
export { CropConversionZoneAction } from '../components/CropConversionZoneAction.jsx'
export { CropConversionSurveyEditor } from '../components/CropConversionSurveyEditor.jsx'
export { RentalCropConversionLinks } from '../components/RentalCropConversionLinks.jsx'

export default function CropConversionsPage() {
  const { id } = useParams()
  const { can } = useAuth()
  const path = endpoint + (id ? '/' + id : '')
  const result = useApiQuery(path, signal => api.request(path, { signal }), true, id ? 5000 : undefined)
  const detail = id ? result.data : null
  const row = detail?.request
  const columns = [
    { key: 'id', header: 'Mã yêu cầu', render: value => <Link to={cropConversionPath(value)}>#{value}</Link> },
    { key: 'farm', header: 'Trang trại' },
    { key: 'zone', header: 'Khu vực' },
    { key: 'requestedCrop', header: 'Cây trồng mới' },
    { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={statuses[value]} /> },
  ]
  return <div className="app-ui">
    {id && <Breadcrumb parents={[{ to: cropConversionPath(), label: 'Chuyển đổi cây trồng' }]} current={'Yêu cầu #' + id} />}
    <PageHeader title={id ? 'Chi tiết chuyển đổi cây trồng #' + id : 'Chuyển đổi cây trồng'} />
    <ApiState vietnamese {...result} />
    {row && <SectionCard title={row.farm + ' · ' + row.zone} actions={<StatusBadge status={row.status} label={statuses[row.status]} />}>
      <dl className="farm-detail-grid">
        <div><dt>Cây trồng trước chuyển đổi</dt><dd>{row.previousCrop}</dd></div>
        <div><dt>Cây trồng đề nghị</dt><dd>{row.requestedCrop}</dd></div>
        {row.requestedDate && <div><dt>Ngày chuyển đổi đề nghị</dt><dd>{date(row.requestedDate)}</dd></div>}
        {row.notes && <div><dt>Ghi chú</dt><dd>{row.notes}</dd></div>}
        {row.cancellationReason && <div><dt>Lý do hủy</dt><dd>{row.cancellationReason}</dd></div>}
        {detail.executionDeadlineAt && row.status !== 'Exception' &&
          <div><dt>Hạn xử lý</dt><dd>{displayVietnameseTime(detail.executionDeadlineAt)}</dd></div>}
      </dl>
      {detail.executionIssue && <p role="alert">{detail.executionIssue}</p>}
      {!!row.electronicRentalId && can(PERMISSIONS.RENTALS_VIEW) &&
        <p><Link to={'/app/rental-contracts/electronic/' + row.electronicRentalId}>Hợp đồng điện tử HĐ-{row.electronicRentalId}</Link></p>}
      {can(PERMISSIONS.CONSULTATIONS_VIEW) && <Link to={'/app/consultations/' + row.consultationId}>Xem hồ sơ tư vấn #{row.consultationId}</Link>}
      {detail.engineerName && <p>AE phụ trách · {detail.engineerName}</p>}
      {detail.reconsultationNote && <p>Nội dung tư vấn lại · {detail.reconsultationNote}</p>}
      {detail.approvedSurveyReportId && <p><Link to={`/app/consultations/${row.consultationId}/survey/${detail.approvedSurveyReportId}`}>Xem báo cáo khảo sát đã duyệt</Link></p>}
      {detail.canSchedule && <p><Link className="app-ui-button app-ui-button--primary"
        to={'/app/installation-requests/' + detail.estimate.installationRequestId}>Lập lịch và phân công KTV</Link></p>}
      {detail.installationJobId && can(PERMISSIONS.INSTALLATIONS_REVIEW) && <p>
        <Link to={'/app/installation-jobs/' + detail.installationJobId}>Theo dõi công tác KTV</Link></p>}
      {detail.installationJobId && can(PERMISSIONS.INSTALLATIONS_CONFIRM) && detail.canOpenAcceptance && <p>
        <Link to={'/app/installation-jobs/' + detail.installationJobId + '/acceptance'}>Mở trang nghiệm thu</Link></p>}
    </SectionCard>}
    {detail && <>
      {(detail.result || detail.canPublishResult) && <ConversionDecisions key={row.id + ':' + row.status}
        detail={detail} reload={result.reload} />}
      {detail.result && (can(PERMISSIONS.INSTALLATIONS_CONFIRM) || can(PERMISSIONS.INSTALLATIONS_REVIEW)) &&
        <CropSettlementPayments detail={detail} reload={result.reload} />}
      <SectionCard title="Ranh giới đang vận hành"><Boundaries detail={detail} /></SectionCard>
      <SectionCard title="Thiết bị đang thuê"><DeviceList devices={detail.devices} /></SectionCard>
      {(detail.cropFlex?.limitVnd > 0 || detail.history?.length > 0) && <SectionCard title="Quyền lợi và lịch sử CropFlex">
        <CropFlexLimit balance={detail.cropFlex} />
        <DataTable vietnamese caption="Lịch sử CropFlex" rows={detail.history} rowKey={item => item.requestId + ':' + item.quoteVersion}
          columns={[{ key: 'requestId', header: 'Yêu cầu' }, { key: 'quoteVersion', header: 'Phiên bản' },
            { key: 'amountVnd', header: 'Số tiền', render: value => formatVnd(value) },
            { key: 'releasedAmountVnd', header: 'Phần đã giải phóng', render: value => value ? formatVnd(value) : '—' },
            { key: 'status', header: 'Trạng thái', render: value => ({ Held: 'Đang giữ', Released: 'Đã giải phóng', Consumed: 'Đã sử dụng' })[value] }]} />
      </SectionCard>}
      {detail.canEditPlan && <PlanEditor key={row.id + ':' + (detail.plan?.version ?? 0)} detail={detail} reload={result.reload} />}
      {!detail.result && !detail.canPublishResult && <ConversionDecisions key={row.id + ':' + (detail.estimate?.version ?? 0)}
        detail={detail} reload={result.reload} />}
    </>}
    {!id && result.data && <DataTable vietnamese caption="Yêu cầu chuyển đổi cây trồng" clientPageSize={10} columns={columns} rows={result.data} />}
  </div>
}
