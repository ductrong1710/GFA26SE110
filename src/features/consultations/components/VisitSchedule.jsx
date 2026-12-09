import { useId } from 'react'
import { DatePicker } from 'antd'
import dayjs from 'dayjs'
import Icon from '../../../shared/components/Icon'
import { routeDuration } from './SiteVisitRouteMap'
import { date, nextAppointmentMinute, surveyPlan, readVisitDuration, displayVisitDuration } from '../utils/visitSchedule.js'
import { VisitFact } from './VisitFact.jsx'

const preparationHoursLabel = 'Thời gian chuẩn bị và dự phòng (giờ)'

export const visitFormTheme = { token: { colorPrimary: '#146449', controlHeight: 40 } }

export function CompactVisitSchedule({ form, setForm, now, surveyMinutes, returnSeconds, schedule, requiresPayment, onExplain }) {
  const headingId = useId()
  const durationId = useId()
  const preparationId = useId()
  const appointmentId = useId()
  const [savedDate, savedTime] = (form.proposedAt ?? '').split('T')
  const appointmentDate = form.appointmentDate ?? savedDate
  const appointmentTime = form.appointmentTime ?? savedTime ?? ''
  const earliest = nextAppointmentMinute(now)
  const earliestDate = earliest.slice(0, 10)
  const invalidAppointmentTime = Boolean(appointmentTime && (!/^([01]\d|2[0-3]):[0-5]\d$/.test(appointmentTime) ||
    (appointmentDate && `${appointmentDate}T${appointmentTime}` < earliest)))
  const dateUnavailable = !appointmentDate || appointmentDate < earliestDate
  const selectedDate = dayjs(appointmentDate).locale('vi')
  const plan = surveyPlan(form.proposedAt, surveyMinutes, returnSeconds)

  function durationField(name, currentValue, update, isValid = parts => Boolean(parts)) {
    const value = form[name] ?? (currentValue >= 0 ? displayVisitDuration(currentValue) : '')
    return {
      value,
      required: true,
      inputMode: 'numeric',
      autoComplete: 'off',
      'aria-invalid': Boolean(value) && !isValid(readVisitDuration(value)) || undefined,
      onChange: event => {
        const text = event.target.value
        const parts = readVisitDuration(text)
        setForm(previous => ({ ...previous, [name]: /^\d{4}$/.test(text) && isValid(parts)
          ? displayVisitDuration(parts.hours * 60 + parts.minutes) : text, ...update(parts) }))
      },
      onBlur: event => {
        const parts = readVisitDuration(event.target.value)
        if (isValid(parts)) setForm(previous => ({ ...previous, [name]: displayVisitDuration(parts.hours * 60 + parts.minutes) }))
      },
    }
  }
  function setAppointmentDate(value) {
    const earliest = nextAppointmentMinute(Date.now())
    setForm(previous => {
      if (value && value < earliest.slice(0, 10)) return previous
      const timePart = previous.appointmentTime ?? savedTime ?? ''
      const proposedAt = value && /^([01]\d|2[0-3]):[0-5]\d$/.test(timePart) ? `${value}T${timePart}` : ''
      if (proposedAt && proposedAt < earliest) return { ...previous, appointmentDate: value,
        appointmentTime: '', proposedAt: '' }
      return { ...previous, appointmentDate: value, appointmentTime: timePart, proposedAt }
    })
  }

  return <section className="visit-proposal-schedule" aria-labelledby={headingId}>
    <h3 id={headingId}>Thời gian và lịch khảo sát</h3>
    <div className="visit-proposal-schedule__durations">
      <div role="group" aria-labelledby={durationId}>
        <p id={durationId} className="visit-proposal-schedule__label">Thời lượng khảo sát dự kiến</p>
        <div className="visit-proposal-schedule__controls">
          <input className="visit-duration-input" type="text" aria-labelledby={durationId} placeholder="HH:mm"
            {...durationField('surveyDurationInput', surveyMinutes || -1, parts => ({ surveyHours: parts?.hours, surveyMinutes: parts?.minutes }))} />
        </div>
      </div>
      <div role="group" aria-labelledby={preparationId}>
        <p id={preparationId} className="visit-proposal-schedule__label">Thời gian chuẩn bị và dự phòng</p>
        <div className="visit-proposal-schedule__controls">
          <input className="visit-duration-input" type="text" aria-labelledby={preparationId} placeholder="HH:mm"
            {...durationField('preparationDurationInput', form.preparationHours == null ? -1 : Math.round(Number(form.preparationHours) * 60),
              parts => ({ preparationHours: parts ? parts.hours + parts.minutes / 60 : null }))} />
        </div>
        <button type="button" className="visit-proposal-policy" aria-haspopup="dialog" onClick={onExplain}><Icon name="info" size={15} />Xem cách tính thời gian chuẩn bị</button>
        <p className="visit-proposal-schedule__guidance">Dành cho việc chuẩn bị dụng cụ, tài liệu và dự phòng thời gian di chuyển.</p>
      </div>
    </div>
    <div role="group" aria-labelledby={appointmentId}>
      <p id={appointmentId} className="visit-proposal-schedule__label">Ngày giờ tư vấn tại vườn dự kiến (giờ Việt Nam)</p>
      <div className="visit-proposal-schedule__controls visit-proposal-schedule__controls--appointment">
        <DatePicker aria-label="Ngày tư vấn tại vườn dự kiến" aria-required="true" placeholder="Chọn ngày khảo sát"
          format="DD/MM/YYYY" showToday={false} value={appointmentDate && selectedDate.format('YYYY-MM-DD') === appointmentDate ? selectedDate : null}
          disabledDate={value => value.format('YYYY-MM-DD') < earliestDate}
          onChange={value => setAppointmentDate(value?.isValid() ? value.format('YYYY-MM-DD') : '')} />
        <input className="visit-appointment-time-input" type="text" inputMode="numeric" autoComplete="off"
          aria-label="Giờ khảo sát" placeholder="HH:mm" required disabled={dateUnavailable}
          value={appointmentTime} aria-invalid={invalidAppointmentTime || undefined}
          onChange={event => {
            const raw = event.target.value
            const time = raw.replace(/^(\d{2})(\d{2})$/, '$1:$2')
              .replace(/^(\d{2})\s*giờ\s*(\d{2})(?:\s*phút)?$/i, '$1:$2')
            const proposedAt = /^([01]\d|2[0-3]):[0-5]\d$/.test(time) ? `${appointmentDate}T${time}` : ''
            setForm(previous => ({ ...previous, appointmentTime: time,
              proposedAt: proposedAt >= nextAppointmentMinute(Date.now()) ? proposedAt : '' }))
          }} />
      </div>
    </div>
    <dl className="visit-proposal-summary visit-proposal-summary--schedule">
      <VisitFact label="Tổng thời gian cần thiết">{schedule.totalSeconds ? routeDuration(schedule.totalSeconds) : '—'}</VisitFact>
      <VisitFact label={requiresPayment ? 'Hạn thanh toán dự kiến' : 'Bắt đầu chuẩn bị dự kiến'}>
        {schedule.deadline == null ? '—' : date(schedule.deadline)}
      </VisitFact>
      <VisitFact label="Hoàn thành khảo sát dự kiến">{plan.surveyEnd ?? '—'}</VisitFact>
      <VisitFact label="Về công ty dự kiến">{plan.returnAt ?? '—'}</VisitFact>
    </dl>
    <div className="visit-proposal-schedule__feedback" aria-live="polite">
      {invalidAppointmentTime ? <p role="alert">Nhập giờ khảo sát theo định dạng HH:mm và chọn thời điểm trong tương lai.</p>
        : form.proposedAt && schedule.error && <p role="alert">{schedule.error}</p>}
    </div>
  </section>
}

export function SurveyDurationFields({ field, proposedAt, surveyMinutes, returnSeconds }) {
  const plan = surveyPlan(proposedAt, surveyMinutes, returnSeconds)
  return <div className="management-form">
    <strong>Thời lượng khảo sát dự kiến</strong>
    <label>Số giờ<input type="number" min="0" max="168" step="1" {...field('surveyHours')} /></label>
    <label>Số phút<input type="number" min="0" max="59" step="1" {...field('surveyMinutes')} /></label>
    {returnSeconds > 0 && <p>Thời gian di chuyển chiều về: {Math.ceil(returnSeconds / 60)} phút</p>}
    {plan.surveyEnd && <p>Hoàn thành khảo sát dự kiến: {plan.surveyEnd}</p>}
    {plan.returnAt && <p>Về công ty dự kiến: {plan.returnAt}</p>}
  </div>
}

export function PreparationFields({ field, seconds, schedule, proposedAt, requiresPayment, onExplain }) {
  const headingId = useId()
  return <section className="visit-lead-time" aria-labelledby={headingId}>
    <header className="visit-section-heading">
      <h3 id={headingId}>Thời gian chuẩn bị và dự phòng</h3>
      <button type="button" className="app-ui-button visit-policy-button" aria-haspopup="dialog" onClick={onExplain}>
        Xem cách tính thời gian chuẩn bị
      </button>
    </header>
    <dl className="consultation-visit__facts">
      <VisitFact label="Thời gian lái xe OSRM">{seconds > 0 ? routeDuration(seconds) : 'Chưa có kết quả OSRM'}</VisitFact>
      <VisitFact label="Tổng thời gian cần thiết">{schedule.totalSeconds ? routeDuration(schedule.totalSeconds) : '—'}</VisitFact>
    </dl>
    <p className="visit-lead-time__guidance">Bao gồm thời gian chuẩn bị dụng cụ, tài liệu và thời gian dự phòng khi di chuyển thực tế lâu hơn dự kiến.</p>
    <div className="visit-schedule-fields">
      <label>{preparationHoursLabel}<input required type="number" min="0" step="any" {...field('preparationHours')} /></label>
      <label>Ngày giờ tư vấn tại vườn dự kiến (giờ Việt Nam)
        <input required type="datetime-local" {...field('proposedAt')} />
      </label>
    </div>
    <dl className="consultation-visit__facts">
      <VisitFact label={requiresPayment ? 'Hạn thanh toán dự kiến' : 'Bắt đầu chuẩn bị dự kiến'}>
        {schedule.deadline == null ? '—' : date(schedule.deadline)}
      </VisitFact>
    </dl>
    {proposedAt && schedule.error && <p role="alert">{schedule.error}</p>}
  </section>
}
