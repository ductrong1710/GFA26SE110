import DetailAction from '../../../shared/ui/DetailAction'
import { useMemo } from 'react'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { actualDuration, appointmentCountdown, arrivalTiming, departureTone } from '../../consultations/utils/siteVisitTime'
import { InstallationTripTimes } from './JobAssignmentForm'
import Icon from '../../../shared/components/Icon'
import SiteVisitRouteMap, { routeDistance } from '../../consultations/components/SiteVisitRouteMap'
import { useServerTime } from '../hooks/useServerTime.js'

function TripActualTimeCards({ trip, now, archived = false }) {
  const arrivedAt = Date.parse(trip.arrivedAt)
  const installationStartedAt = Date.parse(trip.installationStartedAt)
  const installationEnd = trip.installationCompletedAt ? Date.parse(trip.installationCompletedAt)
    : archived ? NaN : Math.max(installationStartedAt, now)

  return <>
    <div className="site-work-progress__timer">
      <span>Giờ đến nông trại</span>
      <strong>{time(trip.arrivedAt)}</strong>
      <small>{arrivalTiming(arrivedAt, Date.parse(trip.plan.appointmentAt))}</small>
    </div>
    <div className="site-work-progress__timer">
      <span>Thời gian di chuyển thực tế</span>
      <strong>{actualDuration(Date.parse(trip.departedAt), arrivedAt)}</strong>
    </div>
    {trip.installationStartedAt && <div className={`site-work-progress__timer${!trip.installationCompletedAt && !archived
      ? ' site-work-progress__timer--primary' : ''}`}>
      <span>Thời gian lắp đặt thực tế</span>
      <strong>{actualDuration(installationStartedAt, installationEnd)}</strong>
      <small>Bắt đầu lúc {time(trip.installationStartedAt)}</small>
    </div>}
  </>
}

export function InstallationActualTimes({ trip, serverTime }) {
  const now = useServerTime(serverTime, Boolean(trip.installationStartedAt && !trip.installationCompletedAt))
  return <div className="site-work-progress__timers installation-time-row" role="group" aria-label="Thời gian công tác thực tế" aria-live="off">
    <TripActualTimeCards trip={trip} now={now} />
  </div>
}

export function TripProgress({ trip, serverTime, archived = false }) {
  const plan = trip.plan
  const now = useServerTime(serverTime, !archived && !trip.returnedAt)
  const appointment = Date.parse(plan.appointmentAt)
  const countdown = appointmentCountdown(appointment, now)
  const tone = departureTone(appointment, now, plan.outboundSeconds, trip.departedAt ? 'TRAVELING' : 'WAITING_DEPARTURE')
  const departedAt = Date.parse(trip.departedAt)
  const traveling = !archived && Number.isFinite(departedAt) && !trip.arrivedAt
  const routeKey = JSON.stringify(plan.outboundGeometry ?? [])
  const outbound = useMemo(() => JSON.parse(routeKey), [routeKey])
  const timing = [
    ['Di chuyển chiều đi', trip.departedAt, trip.arrivedAt],
    ['Lắp đặt', trip.installationStartedAt, trip.installationCompletedAt],
    ['Quay về', trip.returnStartedAt, trip.returnedAt],
  ]
  return <div className={archived ? 'site-work-progress installation-trip-progress' : 'installation-trip-progress'}>
    <div className="site-work-progress__timers installation-time-row" role="group" aria-label="Lịch trình và quãng đường" aria-live="off">
      <div className="site-work-progress__timer"><span>Chuyến {trip.number} · Lịch hẹn</span>
        <strong>{time(plan.appointmentAt)}</strong></div>
      {!archived && !trip.arrivedAt && <div className={`site-work-progress__timer site-work-progress__timer--primary${tone === 'normal' ? '' : ' is-' + tone}`}>
        <span>{countdown.state === 'overdue' ? 'Quá giờ hẹn' : tone === 'warning' ? 'Đến thời điểm cần xuất phát' : 'Đến lịch hẹn'}</span>
        <strong>{countdown.text}</strong>
      </div>}
      {traveling && <div className="site-work-progress__timer">
        <span>Thời gian đã di chuyển</span>
        <strong>{actualDuration(departedAt, Math.max(departedAt, now))}</strong>
      </div>}
      {trip.arrivedAt && <TripActualTimeCards trip={trip} now={now} archived={archived} />}
      <div className="site-work-progress__timer"><span>Tuyến đi</span><strong>{routeDistance(plan.outboundMeters)}</strong></div>
      <div className="site-work-progress__timer"><span>Tuyến về</span><strong>{routeDistance(plan.returnMeters)}</strong></div>
    </div>
    {!archived && trip.departedAt && !trip.returnedAt && now > Date.parse(plan.expectedReturnAt) &&
      <p role="status" className="site-work-progress__warning is-late">Đã quá thời gian về trụ sở dự kiến.</p>}
    {!archived && outbound.length >= 2 && <TripRoute geometry={outbound}
      meters={plan.outboundMeters} seconds={plan.outboundSeconds} />}
    {!archived && outbound.length < 2 && <p>Kế hoạch đã lưu chưa có hình học tuyến đi.</p>}
    <details className="site-work-progress__milestones"><summary>
      <span><Icon name="clock3" size={17} /> Mốc thời gian công tác</span>
      <DetailAction as="span" />
    </summary>
      <InstallationTripTimes trip={plan} className="site-work-progress__facts">
        <div><dt>Thời gian lắp đặt dự kiến</dt><dd>{plan.installationMinutes} phút</dd></div>
        {timing.filter(([, start]) => start).map(([label, start, end]) =>
          <div key={label}><dt>{label}</dt><dd>{time(start)}{end && ' → ' + time(end)} · {actualDuration(Date.parse(start), end ? Date.parse(end) : now)}</dd></div>)}
        {trip.arrivedAt && <div><dt>Kết quả đến nơi</dt><dd>{arrivalTiming(Date.parse(trip.arrivedAt), appointment)}</dd></div>}
        {trip.returnedAt && <div><dt>Kết quả về trụ sở</dt><dd>{arrivalTiming(Date.parse(trip.returnedAt), Date.parse(plan.expectedReturnAt)).replace(/^Đến/, 'Về trụ sở')}</dd></div>}
      </InstallationTripTimes>
    </details>
  </div>
}

function TripRoute({ geometry, meters, seconds }) {
  const start = geometry[0]
  const end = geometry.at(-1)
  return <SiteVisitRouteMap readOnly origin={{ latitude: start[1], longitude: start[0] }}
    destination={{ latitude: end[1], longitude: end[0] }} route={{ systemRoute: { geometry, distanceMeters: meters, durationSeconds: seconds } }} />
}
