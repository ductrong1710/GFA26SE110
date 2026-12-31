import DetailAction from '../../../shared/ui/DetailAction'
import PaymentStatus from '../../payments/components/PaymentStatus'
import { StatusBadge } from '../../../shared/ui'
import Icon from '../../../shared/components/Icon'
import { vietnamDateTimeInput } from '../../../shared/utils/display'
import { routeDistance, routeDuration } from './SiteVisitRouteMap'
import { money, date, calendarDate } from '../utils/visitSchedule.js'
import { paymentLabels } from '../constants/visitStatus.js'
import { VisitFact } from './VisitFact.jsx'
import { RouteFee } from './RouteFee.jsx'

export function VisitReport({ current }) {
  const showDecisionDetails = current.reviewStatus === 'PENDING'
  const reviewReason = current.reviewReason && <VisitFact label="Lý do phản hồi">{current.reviewReason}</VisitFact>
  return <>
    <dl className="consultation-visit__facts">
      <VisitFact label="Hình thức trong báo cáo">{current.channel === 'ONLINE' ? 'Trực tuyến' : 'Tại vườn'}</VisitFact>
      <VisitFact label="Phí đề xuất">{money(current.amountVnd)}</VisitFact>
      <VisitFact label={current.scheduledAt ? 'Lịch tư vấn đã chốt (giờ Việt Nam)' : 'Lịch tư vấn dự kiến (giờ Việt Nam)'}>
        {current.proposedAt ? date(current.proposedAt) : 'Chưa cung cấp'}
      </VisitFact>
      <VisitFact label="Thanh toán"><PaymentStatus status={current.paymentStatus} label={paymentLabels[current.paymentStatus] ?? 'Không xác định'} /></VisitFact>
      <VisitFact label="Chốt lịch">{current.reviewStatus === 'WITHDRAWN' ? 'Đã giải phóng lịch' : current.scheduledAt ? 'Đã chốt lịch' : 'Chưa chốt'}</VisitFact>
    </dl>
    {current.changeReason && showDecisionDetails && <dl className="consultation-visit__feedback"><VisitFact label="Lý do thay đổi hình thức tư vấn">{current.changeReason}</VisitFact></dl>}
    {current.reviewStatus === 'RETURNED' && reviewReason && <dl className="consultation-visit__feedback">{reviewReason}</dl>}
    {current.channel !== 'ON_SITE' && <details className="consultation-visit__details" key={current.reviewStatus} open={showDecisionDetails || undefined}>
      <DetailAction as="summary" aria-label="Chi tiết báo cáo" />
      <VisitReportDetails current={current} hideChangeReason={showDecisionDetails} hideReviewReason={current.reviewStatus === 'RETURNED'} />
    </details>}
  </>
}

export function VisitReportDetails({ current, tariff = current.appliedTariff, hideChangeReason, hideReviewReason, engineerLayout = false }) {
  const appointment = vietnamDateTimeInput(current.proposedAt)
  const clock = value => vietnamDateTimeInput(value).slice(11) || '—'
  const appliedDistance = current.route?.appliedDistanceMeters ?? (current.distanceKm == null ? null : current.distanceKm * 1000)
  const outboundSeconds = current.preparationDurationSeconds != null
    ? current.drivingDurationSeconds : current.route?.appliedDurationSeconds ?? current.drivingDurationSeconds
  const scheduleStatus = current.reviewStatus === 'WITHDRAWN' ? 'Đã giải phóng lịch' : current.scheduledAt ? 'Đã chốt lịch' : 'Chưa chốt lịch'
  const deadline = current.amountVnd === 0 ? 'Không cần thanh toán' : current.paymentDeadlineAt ? date(current.paymentDeadlineAt)
    : current.paymentDeadlineDate ? calendarDate(current.paymentDeadlineDate) : 'Chưa có dữ liệu'
  const deadlineDateTime = current.paymentDeadlineAt ? new Date(current.paymentDeadlineAt) : null
  const formattedDeadline = current.amountVnd !== 0 && deadlineDateTime && Number.isFinite(deadlineDateTime.getTime())
    ? `${deadlineDateTime.toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' })} · ${calendarDate(vietnamDateTimeInput(current.paymentDeadlineAt).slice(0, 10))}`
    : deadline
  return <div className="consultation-visit__detail-grid">
        {engineerLayout && <div className="visit-report-summary">
          <dl><VisitFact label="Quãng đường một chiều">{routeDistance(appliedDistance)}</VisitFact><VisitFact label="Phương tiện">Ô tô</VisitFact></dl>
          <dl><VisitFact label="Giờ hẹn khảo sát">{clock(current.proposedAt)}</VisitFact>{appointment && <p>{calendarDate(appointment.slice(0, 10))}</p>}</dl>
          <RouteFee reportSummary submitted amount={current.amountVnd} breakdown={current.breakdown}
            tariff={tariff} distanceMeters={appliedDistance} tariffVersion={current.tariffVersion} />
        </div>}
        {current.channel === 'ON_SITE' && <>
          <section className={engineerLayout ? 'visit-report-location' : undefined}><h3>{engineerLayout ? <><Icon name="mapPin" size={17} /> Địa điểm khảo sát</> : 'Địa điểm'}</h3><dl className="consultation-visit__facts">
            <VisitFact label="Trụ sở xuất phát">{current.officeLabel || 'Chưa cung cấp'}
              {engineerLayout && current.officeMapsUrl && <a href={current.officeMapsUrl} target="_blank" rel="noreferrer">Xem trên Google Maps <Icon name="arrow" size={13} /></a>}
            </VisitFact>
            {(engineerLayout || current.gardenAddress) && <VisitFact label={engineerLayout ? 'Địa chỉ nông trại' : 'Địa chỉ vườn'}>{current.gardenAddress || 'Chưa cung cấp'}
              {engineerLayout && current.mapsUrl && <a href={current.mapsUrl} target="_blank" rel="noreferrer">Xem trên Google Maps <Icon name="arrow" size={13} /></a>}
            </VisitFact>}
            {current.visitNotes && <VisitFact label="Ghi chú địa chỉ cụ thể">
              <span className="visit-report-note">{current.visitNotes}</span>
            </VisitFact>}
            {!engineerLayout && (current.mapsUrl || current.officeMapsUrl) && <VisitFact label="Vị trí trên Google Maps">
              {current.officeMapsUrl && <a href={current.officeMapsUrl} target="_blank" rel="noreferrer">Trụ sở xuất phát</a>}
              {current.mapsUrl && <a href={current.mapsUrl} target="_blank" rel="noreferrer">Nông trại</a>}
            </VisitFact>}
          </dl></section>
          <section className={engineerLayout ? 'visit-report-travel' : undefined}><h3>{engineerLayout ? <><Icon name="clock3" size={17} /> Thời gian di chuyển</> : 'Di chuyển'}</h3><dl className="consultation-visit__facts">
            {!engineerLayout && current.distanceKm != null && <VisitFact label="Quãng đường một chiều">{current.route ? current.route.appliedDistanceMeters / 1000 : current.distanceKm} km</VisitFact>}
            {outboundSeconds != null && <VisitFact label={engineerLayout ? 'Chiều đi' : 'Thời gian lái xe dự kiến'}>{routeDuration(outboundSeconds)}</VisitFact>}
            {engineerLayout && <VisitFact label="Chiều về">{routeDuration(current.returnDurationSeconds)}</VisitFact>}
            {current.preparationDurationSeconds != null && <>
              <VisitFact label={engineerLayout ? 'Chuẩn bị và dự phòng' : 'Thời gian chuẩn bị AE nhập'}>{routeDuration(current.preparationDurationSeconds)}</VisitFact>
              {current.preparationReason && <VisitFact label="Lý do thời gian chuẩn bị">{current.preparationReason}</VisitFact>}
              {!engineerLayout && <VisitFact label="Tổng thời gian cần thiết">{routeDuration(current.drivingDurationSeconds + current.preparationDurationSeconds)}</VisitFact>}
            </>}
            {engineerLayout && current.surveyDurationMinutes > 0 && <VisitFact label="Thời lượng khảo sát">{routeDuration(current.surveyDurationMinutes * 60)}</VisitFact>}
            {current.confirmedLeadDays != null && <VisitFact label="Số ngày chuẩn bị">{current.confirmedLeadDays} ngày (đề xuất {current.suggestedLeadDays} ngày){current.leadTimeReason && ` · ${current.leadTimeReason}`}</VisitFact>}
            {!engineerLayout && !current.breakdown && !tariff && <VisitFact label="Phí đề xuất">{money(current.amountVnd)}</VisitFact>}
            {(current.tariffVersion || current.pricingVersion) && <VisitFact label={current.tariffVersion ? 'Phiên bản biểu phí' : 'Mã báo giá lịch sử'}>
              {current.tariffVersion ?? current.pricingVersion}
            </VisitFact>}
            {current.manualReason && <VisitFact label="Lý do báo giá riêng">{current.manualReason}</VisitFact>}
          </dl>{!engineerLayout && (current.breakdown || tariff) && <RouteFee amount={current.amountVnd} breakdown={current.breakdown} tariff={tariff}
            submitted tariffVersion={current.tariffVersion} />}
            {engineerLayout && current.preparationDurationSeconds != null && <dl className="visit-report-travel__total">
              <VisitFact label="Tổng thời gian cần thiết">{routeDuration(current.drivingDurationSeconds + current.preparationDurationSeconds)}</VisitFact>
            </dl>}
          </section>
        </>}
        {engineerLayout ? <section className="visit-report-schedule">
          <div className="visit-report-schedule__heading">
            <h3><Icon name="clock3" size={17} /> Lịch trình công tác dự kiến</h3>
            <StatusBadge status={current.scheduledAt && current.reviewStatus !== 'WITHDRAWN' ? 'CONFIRMED' : current.reviewStatus === 'WITHDRAWN' ? 'CANCELLED' : 'PENDING'} label={scheduleStatus} />
          </div>
          {appointment && <p className="visit-report-schedule__date">Ngày {calendarDate(appointment.slice(0, 10))}</p>}
          <ol className="visit-report-timeline">
            {[[current.workStartAt, 'Bắt đầu công tác'], [current.proposedAt, 'Đến vườn'],
              [current.expectedSurveyEndAt, 'Hoàn thành khảo sát'], [current.expectedReturnAt, 'Về công ty']].map(([time, label]) =>
              <li key={label}><strong>{clock(time)}</strong><i aria-hidden="true" /><span>{label}</span></li>)}
          </ol>
          <div className="visit-report-schedule__deadline"><span><Icon name="clock3" size={17} /> Hạn thanh toán cuối cùng</span><strong>{formattedDeadline}</strong></div>
          {current.changeReason && !hideChangeReason && <p>Lý do thay đổi hình thức tư vấn · {current.changeReason}</p>}
          {current.reviewReason && !hideReviewReason && <p>Lý do phản hồi · {current.reviewReason}</p>}
        </section> : <>
          <section><h3>Lịch hẹn</h3>
          <dl className="consultation-visit__facts">
          {current.proposedAt && <VisitFact label="Giờ hẹn dự kiến">{date(current.proposedAt)}</VisitFact>}
          {current.paymentScheduleType && <VisitFact label="Loại lịch">{current.paymentScheduleType === 'SAME_DAY' ? 'Trong ngày' : 'Thông thường'}</VisitFact>}
          {current.workStartAt && <VisitFact label="Bắt đầu công tác">{date(current.workStartAt)}</VisitFact>}
          {current.surveyDurationMinutes > 0 && <VisitFact label="Thời lượng khảo sát dự kiến">{current.surveyDurationMinutes} phút</VisitFact>}
          {current.returnDurationSeconds > 0 && <VisitFact label="Thời gian di chuyển chiều về">{Math.ceil(current.returnDurationSeconds / 60)} phút</VisitFact>}
          {current.expectedSurveyEndAt && <VisitFact label="Hoàn thành khảo sát dự kiến">{date(current.expectedSurveyEndAt)}</VisitFact>}
          {current.expectedReturnAt && <VisitFact label="Về công ty dự kiến">{date(current.expectedReturnAt)}</VisitFact>}
          <VisitFact label="Hạn thanh toán cuối cùng">{deadline}</VisitFact>
          {current.amountVnd > 0 && current.paymentLinkValidityMinutes && <VisitFact label="Hiệu lực link tối đa">{current.paymentLinkValidityMinutes} phút</VisitFact>}
          <VisitFact label="Tình trạng">{current.reviewStatus === 'WITHDRAWN' ? 'Đã giải phóng lịch' : current.scheduledAt ? 'Đã chốt lịch' : 'Chưa chốt'}</VisitFact>
          {current.scheduledAt && <VisitFact label="Thời điểm xác nhận">{date(current.scheduledAt)}</VisitFact>}
        </dl></section>
        <section><h3>Thông tin báo cáo</h3><dl className="consultation-visit__facts">
          <VisitFact label="Phiên bản">{current.revision}</VisitFact>
          <VisitFact label="Hình thức trong báo cáo">{current.channel === 'ONLINE' ? 'Trực tuyến' : 'Tại vườn'}</VisitFact>
          {current.changeReason && !hideChangeReason && <VisitFact label="Lý do thay đổi hình thức tư vấn">{current.changeReason}</VisitFact>}
          {current.reviewReason && !hideReviewReason && <VisitFact label="Lý do phản hồi">{current.reviewReason}</VisitFact>}
        </dl></section>
        </>}
      </div>
}
