import { formatVnd } from '../../utils/display'
import { useEffect, useId, useRef, useState } from 'react'
import { ConfigProvider, DatePicker, QRCode } from 'antd'
import viVN from 'antd/locale/vi_VN'
import dayjs from 'dayjs'
import 'dayjs/locale/vi'
import ConsultationDraftGuard from './ConsultationDraftGuard'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { SectionCard, StatusBadge } from './ui'
import Icon from '../Icon'
import ManagementDialog from './ManagementDialog'
import { vietnamDateTimeInput } from '../../utils/display'
import EvidenceImages from './EvidenceImages'
import SiteVisitRouteMap, { routeDistance, routeDuration, SiteVisitRouteComparison } from './SiteVisitRouteMap'

const money = value => value == null ? '—' : new Intl.NumberFormat('vi-VN').format(value) + ' đ'
const date = value => new Date(value).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })
const calendarDate = value => value.split('-').reverse().join('/')

const minute = 60_000
const day = 86_400_000

function nextAppointmentMinute(now) {
  const nextMinute = Math.floor(now / minute) * minute + minute
  return vietnamDateTimeInput(new Date(nextMinute).toISOString())
}

function schedulePreview(proposedAt, hours, drivingSeconds, now) {
  const preparationSeconds = Number(hours) * 3600
  const totalSeconds = preparationSeconds + Number(drivingSeconds)
  if (!(preparationSeconds > 0) || !(drivingSeconds > 0) || !Number.isFinite(totalSeconds))
    return { error: 'Nhập thời gian chuẩn bị lớn hơn 0 và cần có kết quả lái xe từ OSRM.' }
  const appointment = Date.parse(proposedAt + '+07:00')
  if (!Number.isFinite(appointment) || totalSeconds >= (appointment - now) / 1000)
    return { totalSeconds, error: 'Không còn đủ thời gian chuẩn bị và di chuyển. Hãy chọn giờ hẹn muộn hơn.' }
  return { totalSeconds, deadline: appointment - totalSeconds * 1000 }
}

const preparationHoursLabel = 'Thời gian chuẩn bị và dự phòng (giờ)'
const visitFormTheme = { token: { colorPrimary: '#146449', controlHeight: 40 } }

const reviewLabels = { PENDING: 'Chờ quản trị viên duyệt', APPROVED: 'Đã duyệt', RETURNED: 'Đã trả để chỉnh sửa', WITHDRAWN: 'Đã thu hồi', RESCHEDULE_REQUESTED: 'Chờ kỹ sư đề xuất lịch mới', NOT_REQUIRED: 'Không cần duyệt' }
const paymentLabels = { UNPAID: 'Chưa thanh toán', CONFIRMED: 'Đã xác nhận', NOT_REQUIRED: 'Không cần thanh toán' }
const payOsLabels = { CREATING: 'Đang tạo đơn thanh toán', PENDING: 'Chờ thanh toán', SUCCEEDED: 'Đã thanh toán', FAILED: 'Thanh toán thất bại', EXPIRED: 'Đã hết hạn', RECONCILIATION_REQUIRED: 'Cần đối soát' }
const payOsResults = {
  CREATING: 'Giao dịch đang được khởi tạo.',
  PENDING: 'Giao dịch hiện vẫn đang chờ thanh toán.',
  SUCCEEDED: 'PayOS đã xác nhận thanh toán thành công.',
  FAILED: 'Giao dịch thanh toán thất bại.',
  EXPIRED: 'Liên kết thanh toán đã hết hạn.',
  RECONCILIATION_REQUIRED: 'Giao dịch cần được kiểm tra thêm.',
}

export default function SiteVisitPanel(props) {
  return <SiteVisitActions key={props.consultationId} {...props} />
}

function SiteVisitActions({ consultationId, visit, editable, admin, preferredChannel, farmLocation, requiresPayOs, onSaved, readOnly = false, initialChannel, managedChannel = false,
  title, withdrawalNote, reportLinkKey }) {
  const base = '/api/consultations/' + consultationId
  const addressHelpId = useId()
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const [reportOpen, setReportOpen] = useState(false)
  useEffect(() => {
    if (reportLinkKey) {
      setReportRevision(null)
      setReportOpen(true)
    }
  }, [reportLinkKey])
  const [rejectionReason, setRejectionReason] = useState(null)
  const rejectionReasonRef = useRef(null)
  const [preparationOpen, setPreparationOpen] = useState(false)
  const [sendingProposal, setSendingProposal] = useState(false)
  const proposalInFlight = useRef(false)
  const [reportRevision, setReportRevision] = useState(null)
  const [detailsOrder, setDetailsOrder] = useState(null)
  const [checkingPayment, setCheckingPayment] = useState(false)
  const checkInFlight = useRef(false)
  const [paymentNotice, setPaymentNotice] = useState(null)
  const [form, setForm] = useState(() => {
    const current = visit.current
    if (current?.reviewStatus === 'RESCHEDULE_REQUESTED') {
      return {}
    }
    if (current?.reviewStatus !== 'RETURNED' || current.channel !== 'ON_SITE') return {}
    return {
      channelChoice: 'ON_SITE', officeCode: current.officeCode, gardenAddress: current.gardenAddress,
      visitNotes: current.visitNotes,
      proposedAt: vietnamDateTimeInput(current.proposedAt),
      channelReason: current.changeReason, destination: current.route?.destination,
    }
  })
  const [bills, setBills] = useState([])
  const cleanForm = useRef(form)
  const unsaved = !readOnly && (form !== cleanForm.current || bills.length > 0)
  const [reading, setReading] = useState(false)
  const [busy, setBusy] = useState(false)
  const [awaitingRefresh, setAwaitingRefresh] = useState(false)
  const [error, setError] = useState('')
  const [creatingCheckout, setCreatingCheckout] = useState(false)
  const [copied, setCopied] = useState(false)
  const [routeSelectionVersion, setRouteSelectionVersion] = useState(0)
  const [adjustment, setAdjustment] = useState(null)
  const [editingAdjustment, setEditingAdjustment] = useState(false)
  const current = visit.current
  const channel = visit.channel
  const previousChoice = channel ?? preferredChannel ?? current?.channel
  const requiresChangeReason = previousChoice === 'ONLINE'
  const selectedOffice = visit.offices?.find(office => office.code === form.officeCode)
  const payOs = current?.payOs
  const hasPayOsOrder = payOs?.orderCode > 0
  const canCheckPayment = !readOnly && current?.reviewStatus !== 'WITHDRAWN' && admin && hasPayOsOrder && payOs.status !== 'SUCCEEDED'
  const payOsBlocked = Boolean(payOs && !['FAILED', 'EXPIRED'].includes(payOs.status))
  const payOsUnresolved = ['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'].includes(payOs?.status)
  const awaitingPayment = current?.reviewStatus === 'APPROVED' && current.channel === 'ON_SITE' &&
    current.paymentStatus === 'UNPAID' && !current.scheduledAt
  const workStartAt = current?.workStartAt ?? current?.proposedAt
  const workStarted = workStartAt && Date.parse(workStartAt) <= now
  const appointmentPassed = awaitingPayment && workStarted
  const cutoff = current?.paymentDeadlineAt ? Date.parse(current.paymentDeadlineAt)
    : current?.paymentDeadlineDate ? Date.parse(current.paymentDeadlineDate + 'T00:00:00+07:00') + day : Infinity
  const deadlinePassed = awaitingPayment && cutoff <= now
  const linkExpired = !!payOs?.expiresAt && Date.parse(payOs.expiresAt) <= now
  const previewExpiry = current?.paymentLinkValidityMinutes
    ? Math.min(now + current.paymentLinkValidityMinutes * minute, cutoff) : null
  const rescheduleRequested = current?.reviewStatus === 'RESCHEDULE_REQUESTED'
  const withdrawn = current?.reviewStatus === 'WITHDRAWN'
  const locked = !withdrawn && (current?.scheduledAt || current?.paymentStatus === 'CONFIRMED')
  const field = key => ({ value: form[key] ?? '', onChange: e => setForm({ ...form, [key]: e.target.value }) })
  const canChoose = editable && !readOnly && !locked && !payOsBlocked &&
    (!current || withdrawn || current.reviewStatus === 'RETURNED' ||
      (managedChannel && initialChannel === 'ON_SITE' && current.channel === 'ONLINE' && current.reviewStatus === 'APPROVED'))
  const channelChoice = form.channelChoice ?? initialChannel ?? (channel === 'ON_SITE' && !current ? 'ON_SITE' : '')
  const canChooseOnline = previousChoice === 'ON_SITE' || (!visit.revision && !channel)
  const siteForm = canChoose && channelChoice === 'ON_SITE'
  const compactSiteForm = !admin && managedChannel && initialChannel === 'ON_SITE'
  const onlineForm = canChoose && channelChoice === 'ONLINE' && canChooseOnline
  const tariff = visit.tariff
  const supportsRouteQuotes = Boolean(tariff?.version)
  const routeKey = JSON.stringify([consultationId, visit.revision, visit.processingVersion, selectedOffice?.code, selectedOffice?.coordinates, form.destination, routeSelectionVersion])
  const preview = useApiQuery('visit-fee:' + routeKey,
    signal => api.request(base + '/site-visit/fee-preview', { method: 'POST', toast: false,
      body: { officeCode: form.officeCode, destination: form.destination }, signal }),
    Boolean(siteForm && supportsRouteQuotes && selectedOffice?.coordinates && form.destination))
  const adjustmentActive = adjustment?.routeKey === routeKey
  const baseQuoteId = preview.data?.quoteId
  const adjusted = useApiQuery('adjusted-visit-fee:' + JSON.stringify([baseQuoteId, adjustment]), signal =>
    api.request(base + '/site-visit/fee-preview', { method: 'POST', toast: false, retry: false, signal,
      body: { officeCode: form.officeCode, destination: form.destination, baseQuoteId, adjustment: adjustment.values } }),
    Boolean(siteForm && adjustmentActive && baseQuoteId))
  const quote = adjustmentActive ? adjusted.data : preview.data
  const seconds = quote?.route?.systemRoute?.durationSeconds ?? quote?.drivingDurationSeconds
  const schedule = schedulePreview(form.proposedAt, form.preparationHours, seconds, now)
  const rescheduleSeconds = current?.route?.systemRoute?.durationSeconds ?? current?.drivingDurationSeconds
  const reschedule = schedulePreview(form.proposedAt, form.preparationHours, rescheduleSeconds, now)
  const surveyMinutes = Number(form.surveyHours ?? 0) * 60 + Number(form.surveyMinutes ?? 0)
  const hasSurveyDuration = Number.isInteger(surveyMinutes) && surveyMinutes > 0 && surveyMinutes <= 10080
  const preparationFields = { preparationHours: Number(form.preparationHours) }
  const surveyFields = { surveyDurationMinutes: surveyMinutes }
  const returnPlan = seconds => <SurveyDurationFields field={field} proposedAt={form.proposedAt}
    surveyMinutes={surveyMinutes} returnSeconds={seconds} />
  const gardenAddress = form.gardenAddress ?? current?.gardenAddress ?? farmLocation
  const canSubmitQuote = quote?.status === 'CALCULATED' && quote.quoteId && form.proposedAt &&
    !form.resolvingAddress &&
    (!requiresChangeReason || form.channelReason?.trim()) && (!requiresPayOs || gardenAddress?.trim()) &&
    !schedule.error && hasSurveyDuration && quote?.route?.returnDurationSeconds > 0
  const calculatedQuote = quote?.status === 'CALCULATED' ? quote : null
  const systemRoute = preview.data?.route?.systemRoute
  const routeError = preview.data?.routeError ?? preview.error?.message
  const routeFeedback = <>
    {!supportsRouteQuotes && <p role="alert">API hiện tại chưa hỗ trợ báo giá theo tuyến. Hãy tải lại sau khi API được cập nhật.</p>}
    {selectedOffice && !selectedOffice.coordinates && <p role="alert">Trụ sở chưa có tọa độ. Hãy chọn trụ sở khác hoặc liên hệ quản trị viên.</p>}
    {preview.loading && <p role="status">Đang lấy kết quả tuyến đường…</p>}
    {routeError && !calculatedQuote && <p role="alert">{routeError} <button type="button" onClick={preview.reload}>Thử lại</button></p>}
    {adjusted.error && adjustmentActive && <p role="alert">{adjusted.error.message} <button type="button" onClick={preview.reload}>Lấy báo giá mới</button></p>}
    {adjustmentActive && adjusted.loading && <p role="status">Đang tính phí theo điều chỉnh…</p>}
  </>
  function changeRoute(fields) {
    setRouteSelectionVersion(version => version + 1)
    setAdjustment(null)
    setForm(previous => ({ ...previous, ...fields }))
  }
  async function createCheckout() {
    if (busy || awaitingRefresh || payOsBlocked || !visit.payOsEnabled) return
    setBusy(true); setCreatingCheckout(true); setError(''); setCopied(false)
    try {
      await api.request(base + '/site-visit/payments/payos/checkout', {
        method: 'POST', body: { expectedRevision: visit.revision }, retry: false,
      })
      setAwaitingRefresh(true)
      await loadCurrent()
    } catch (err) {
      setError(err.status >= 500
        ? 'Không thể tạo liên kết thanh toán PayOS. Hãy kiểm tra trạng thái giao dịch trước khi thử lại.'
        : err.message)
    }
    finally { setBusy(false); setCreatingCheckout(false) }
  }
  async function loadCurrent() {
    const fresh = await api.request(base + '/site-visit')
    onSaved(fresh)
    setAwaitingRefresh(false)
  }
  async function checkPayment() {
    if (!canCheckPayment || busy || awaitingRefresh || checkInFlight.current) return
    checkInFlight.current = true
    setCheckingPayment(true)
    setBusy(true)
    setPaymentNotice(null)
    let result
    try {
      result = await api.request(`/api/payments/payos/${payOs.orderCode}/reconcile`, { method: 'POST', retry: false })
    } catch (err) {
      setPaymentNotice({ error: true, message: err.status
        ? 'Không thể kiểm tra thanh toán với PayOS. Vui lòng thử lại.'
        : 'Không thể kết nối để kiểm tra thanh toán. Vui lòng thử lại.' })
    } finally {
      try {
        await loadCurrent()
        if (result) setPaymentNotice({ message: payOsResults[result.status] ?? 'Chưa xác định được trạng thái giao dịch.' })
      } catch {
        if (result) setPaymentNotice({ error: true, message: 'Đã kiểm tra với PayOS nhưng chưa tải được trạng thái mới. Hệ thống sẽ tự tải lại.' })
      } finally {
        checkInFlight.current = false
        setCheckingPayment(false)
        setBusy(false)
      }
    }
  }
  async function refreshVisit() {
    setBusy(true)
    try { await loadCurrent(); setCopied(false); setError('') }
    catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }
  async function save(path, values, method = 'POST') {
    if (busy || awaitingRefresh) return
    setBusy(true); setError('')
    try {
      await api.request(base + path, { method, body: { ...values, expectedRevision: visit.revision,
          ...(path === '/site-visit/proposals' && visit.processingVersion != null
            ? { expectedProcessingVersion: visit.processingVersion } : {}) }, retry: false,
        ...(path === '/site-visit/proposals' && managedChannel ? { toastMessage: 'Đã gửi báo cáo chi phí và lịch khảo sát.' } : {}),
      })
      setAwaitingRefresh(true)
      const empty = {}
      cleanForm.current = empty
      await loadCurrent(); setForm(empty); setBills([])
      return true
    } catch (err) {
      if (values.quoteId && err.status === 409 && (err.message === 'Kết quả tuyến đường đã thay đổi hoặc hết hạn. Hãy tính lại.' || err.message.startsWith('Biểu phí đã thay đổi.'))) {
        preview.reload()
        setError((err.message.startsWith('Biểu phí đã thay đổi.') ? 'Biểu phí đã thay đổi.' : 'Kết quả tuyến đường đã hết hiệu lực.') + ' Hệ thống đang lấy báo giá mới. Hãy kiểm tra lại trước khi gửi báo cáo.')
      } else setError(err.message)
    }
    finally { setBusy(false) }
  }
  const proposal = async event => {
    event.preventDefault()
    if (!canSubmitQuote || busy || awaitingRefresh || proposalInFlight.current) return
    proposalInFlight.current = true
    setSendingProposal(true)
    try {
      await save('/site-visit/proposals', { channel: 'ON_SITE', officeCode: form.officeCode,
        quoteId: quote.quoteId, destination: form.destination,
        ...preparationFields, ...surveyFields,
        ...(compactSiteForm && {
          preparationDuration: displayVisitDuration(Math.round(Number(form.preparationHours) * 60), '.'),
          surveyDuration: displayVisitDuration(surveyMinutes, '.'),
        }),
        gardenAddress,
        visitNotes: form.visitNotes?.trim() || null,
        proposedAt: new Date(form.proposedAt + '+07:00').toISOString(), pricingVersion: quote.pricingVersion,
        ...(requiresChangeReason ? { reason: form.channelReason } : {}) })
    } finally {
      proposalInFlight.current = false
      setSendingProposal(false)
    }
  }
  const titleText = title ?? (current?.channel === 'ON_SITE' || siteForm
    ? 'Báo cáo chi phí và lịch khảo sát' : current ? 'Báo cáo tư vấn' : 'Hình thức tư vấn')
  const showCurrentReport = current && !(siteForm && current.channel === 'ONLINE' && current.reviewStatus === 'APPROVED')
  const showCountdown = current?.channel === 'ON_SITE' && ['PENDING', 'APPROVED'].includes(current.reviewStatus) &&
    !current.scheduledAt && !current.payment && current.paymentStatus !== 'CONFIRMED'
  const hasFee = current?.amountVnd > 0
  const countdownDeadline = hasFee ? cutoff : Date.parse(current?.workStartAt)
  const canCreateLink = admin && awaitingPayment && !appointmentPassed && !deadlinePassed
  const paidTooLate = current?.payment?.paidAt && Date.parse(current.payment.paidAt) >= cutoff
  const affectedBeforeDeparture = current?.affectedAt && !current.departedAt
  const canRequestReschedule = admin && !payOsUnresolved && current?.channel === 'ON_SITE' && current.proposedAt &&
    (visit.processingChannel ?? visit.channel) === 'ON_SITE' && (
      affectedBeforeDeparture && ['PENDING', 'APPROVED'].includes(current.reviewStatus) ||
      current.reviewStatus === 'APPROVED' && (
        current.returnedAt && current.workIssue && !current.surveyCompletedAt ||
        current.amountVnd > 0 && !current.scheduledAt &&
          (deadlinePassed || (current.payment ? workStarted || paidTooLate : Date.parse(current.proposedAt) <= now))
    ))
  const canSchedule = admin && current?.reviewStatus === 'APPROVED' && current.channel === 'ON_SITE' &&
    !current.scheduledAt && (current.amountVnd === 0 ? current.paymentStatus === 'NOT_REQUIRED' : current.paymentStatus === 'CONFIRMED') && !payOsUnresolved && !workStarted &&
    (!current.payment?.paidAt || Date.parse(current.payment.paidAt) < cutoff)

  const hasOnSiteReport = current?.channel === 'ON_SITE'
  const showPayment = Boolean(!withdrawn && current && (current.payment || payOs || rescheduleRequested || hasOnSiteReport && current.reviewStatus === 'APPROVED'))
  const canReviewReport = hasOnSiteReport && admin && !readOnly && current.reviewStatus === 'PENDING'
  const requestRescheduleButton = !readOnly && canRequestReschedule && <button type="button"
    className="app-ui-button app-ui-button--primary" disabled={busy || awaitingRefresh}
    onClick={() => save('/site-visit/review', { decision: 'REQUEST_RESCHEDULE' })}>Yêu cầu kỹ sư hẹn lại</button>
  const approveReport = () => save('/site-visit/review', { decision: 'APPROVE' })
  const closeRejection = () => {
    if (!busy) setRejectionReason(null)
  }
  const pastReports = visit.history?.filter(item => item.channel === 'ON_SITE') ?? []
  const report = pastReports.find(item => item.revision === reportRevision) ?? current
  const closeReport = () => {
    setReportRevision(null)
    setReportOpen(false)
  }
  const channelReasonField = requiresChangeReason && <label className="visit-channel-reason">Lý do chuyển sang tư vấn tại vườn
    <textarea required maxLength={1000} rows={1}
      placeholder="Nhập lý do thay đổi" aria-describedby="visit-channel-reason-help" {...field('channelReason')} />
    <small id="visit-channel-reason-help">Nêu nội dung cần kiểm tra tại trang trại để quản trị viên xem xét.</small>
  </label>
  const adjustRoute = preview.data?.quoteId && <button type="button" className="app-ui-button"
    onClick={() => setEditingAdjustment(true)}>{systemRoute ? 'Điều chỉnh khoảng cách và thời gian' : 'Nhập kết quả tham khảo'}</button>
  const resetRoute = baseQuoteId && adjustmentActive && adjustment.values && <button type="button" className="app-ui-button" onClick={() => {
    setAdjustment(systemRoute ? { routeKey, values: null } : null)
    setForm(previous => ({ ...previous, confirmedQuoteId: null }))
  }}>{systemRoute ? 'Khôi phục kết quả OSRM' : 'Bỏ kết quả tham khảo'}</button>
  const routeComparison = quote?.route?.adjustment && <SiteVisitRouteComparison route={quote.route} amount={quote.amountVnd} money={money} />

  return <div className={showPayment ? "consultation-visit consultation-visit--with-payment" : "consultation-visit"}>
  <SectionCard title={titleText} className={hasOnSiteReport ? "consultation-visit__report" : undefined}
    actions={showCurrentReport && <span className="consultation-visit__revision">Phiên bản {current.revision} <StatusBadge status={current.reviewStatus} label={reviewLabels[current.reviewStatus] ?? 'Không xác định'} /></span>}>
    {!managedChannel && <p className="consultation-visit__channel">Hình thức đã xác nhận: <strong>{channel === 'ONLINE' ? 'Tư vấn trực tuyến · 0 đ' : channel === 'ON_SITE' ? 'Tư vấn tại vườn' : 'Chưa xác nhận'}</strong></p>}
    {showCurrentReport && <VisitReport current={current} />}
    {withdrawn && <p role="status">Đề xuất đã thu hồi. {withdrawalNote || 'Lịch và thông tin duyệt trước đó được giữ trong hồ sơ.'}</p>}
    {withdrawn && hasPayOsOrder && <button type="button" className="app-ui-button" onClick={() => setDetailsOrder(payOs.orderCode)}>Xem giao dịch đã lưu</button>}
    {unsaved && <ConsultationDraftGuard isDirty={() => unsaved} title="Đề xuất chưa lưu" />}
    {current?.reviewStatus === 'APPROVED' && current.amountVnd === 0 && current.scheduledAt && <p role="status">Chuyến miễn phí đã được chốt khi duyệt.</p>}
    {showCountdown && Number.isFinite(countdownDeadline) &&
      <VisitCountdown deadline={countdownDeadline} now={now} hasFee={hasFee} />}
    {error && <p role="alert">{error} <button type="button" disabled={busy} onClick={refreshVisit}>Tải phiên bản hiện hành</button>
      {siteForm && form.destination && <button type="button" disabled={busy || preview.loading || adjusted.loading}
        onClick={() => { setError(''); preview.reload() }}>Lấy báo giá mới</button>}</p>}
    {!readOnly && <fieldset disabled={busy || awaitingRefresh} className="management-form consultation-visit__controls">
      {editable && rescheduleRequested && !payOsUnresolved && <form className="management-form" onSubmit={event => {
        event.preventDefault()
        if (reschedule.error || current.returnDurationSeconds && !hasSurveyDuration) return
        save('/site-visit/proposals', { proposedAt: new Date(form.proposedAt + '+07:00').toISOString(),
          ...(managedChannel && visit.processingVersion != null ? { expectedProcessingVersion: visit.processingVersion } : {}),
          ...preparationFields, ...(current.returnDurationSeconds ? surveyFields : {}) })
      }}>
        <PreparationFields field={field} seconds={rescheduleSeconds} schedule={reschedule}
          proposedAt={form.proposedAt} requiresPayment={!current.payment && current.amountVnd > 0}
          onExplain={() => setPreparationOpen(true)} />
        {current.returnDurationSeconds > 0 && returnPlan(current.returnDurationSeconds)}
        <button className="app-ui-button app-ui-button--primary" disabled={Boolean(reschedule.error) || Boolean(current.returnDurationSeconds && !hasSurveyDuration)}>Gửi giờ hẹn mới để duyệt</button>
      </form>}
      {canChoose && !managedChannel && <label>Hình thức tư vấn thực tế
        <select value={channelChoice} onChange={event => setForm({ ...form, channelChoice: event.target.value })}>
          <option value="">Chọn hình thức</option>
          {canChooseOnline && <option value="ONLINE">Tư vấn trực tuyến</option>}
          <option value="ON_SITE">Tư vấn tại vườn</option>
        </select>
      </label>}
      {onlineForm && !managedChannel && <button type="button" onClick={() => previousChoice === 'ON_SITE'
        ? save('/site-visit/proposals', { channel: 'ONLINE' })
        : save('/channel', { channel: 'ONLINE' }, 'PUT')}>
        {previousChoice === 'ON_SITE' ? 'Gửi báo cáo chuyển sang trực tuyến' : 'Xác nhận tư vấn trực tuyến'}
      </button>}
      {siteForm && <form className={`management-form consultation-visit__form${compactSiteForm ? ' visit-proposal-form--compact' : ''}`} onSubmit={proposal}>
        {!visit.offices?.length && <p>Chưa có trụ sở xuất phát. Quản trị viên cần thêm trụ sở trước khi lập báo cáo.</p>}
        {compactSiteForm && channelReasonField}
        <div className="visit-route-layout">
        <div className="management-form visit-route-fields">
        {!compactSiteForm && channelReasonField}
        <label>Trụ sở xuất phát<select disabled={!visit.offices?.length} required value={form.officeCode ?? ''}
          onChange={event => changeRoute({ officeCode: event.target.value })}><option value="">Chọn trụ sở</option>{visit.offices?.map(o => <option key={o.code} value={o.code}>{o.label}</option>)}</select></label>
        {selectedOffice?.mapsUrl && <p><a href={selectedOffice.mapsUrl} target="_blank" rel="noreferrer">Mở vị trí trụ sở trên Google Maps</a></p>}
        <label>Điểm đến (B)<input required={requiresPayOs} maxLength={500} {...field('gardenAddress')}
          readOnly={form.resolvingAddress} aria-busy={form.resolvingAddress}
          placeholder={form.resolvingAddress ? 'Đang xác định địa chỉ...' : undefined}
          aria-describedby={form.approximateAddress || (form.addressNeedsInput && !gardenAddress?.trim()) ? addressHelpId : undefined}
          value={form.resolvingAddress ? '' : gardenAddress ?? ''} /></label>
        {form.approximateAddress && <div>
          <small id={addressHelpId} role="status">Địa chỉ gần đúng: {form.approximateAddress}</small>{' '}
          {!gardenAddress?.trim() && <button type="button" onClick={() => setForm(previous => ({
            ...previous, gardenAddress: previous.approximateAddress,
          }))}>Dùng gợi ý</button>}
        </div>}
        {!form.approximateAddress && form.addressNeedsInput && !gardenAddress?.trim() &&
          <small id={addressHelpId} role="status">Chưa tìm thấy địa chỉ. Vui lòng nhập địa chỉ của điểm B.</small>}
        <label>Ghi chú địa chỉ cụ thể (không bắt buộc)
          <textarea rows={3} maxLength={1000} placeholder="Nhập thông tin nhận biết vị trí, đường vào trang trại..."
            {...field('visitNotes')} value={form.visitNotes ?? ''} />
        </label>
        {!compactSiteForm && <>
          <dl className="visit-route-facts">
            <VisitFact label="Phương tiện">Ô tô</VisitFact>
            <VisitFact label="Khoảng cách một chiều">{routeDistance(quote?.route?.appliedDistanceMeters)}</VisitFact>
            <VisitFact label="Thời gian dự kiến">{routeDuration(quote?.route?.appliedDurationSeconds)}</VisitFact>
          </dl>
          {routeFeedback}{adjustRoute}{resetRoute}{routeComparison}
          {calculatedQuote && <RouteFee amount={quote.amountVnd} breakdown={quote.breakdown} tariff={quote.tariff ?? tariff} distanceMeters={quote.route?.appliedDistanceMeters} />}
          {quote?.status === 'PRICING_NOT_CONFIGURED' && <p role="status">Chưa cấu hình trụ sở để tính phí</p>}
        </>}
        </div>
        <SiteVisitRouteMap compact={compactSiteForm} origin={selectedOffice?.coordinates} destination={form.destination}
          route={quote?.route ?? (adjustmentActive ? preview.data?.route : null)} loading={preview.loading}
          disabled={busy || awaitingRefresh} onConfirm={destination => changeRoute({
            destination, gardenAddress: '', approximateAddress: '', addressNeedsInput: false, resolvingAddress: true,
          })} onAddressResolved={(point, address, approximateAddress) => setForm(previous => previous.destination === point
            ? { ...previous, gardenAddress: address, approximateAddress, addressNeedsInput: !address, resolvingAddress: false }
            : previous)} />
        </div>
        {compactSiteForm ? <>
          <div className="visit-proposal-summary visit-proposal-summary--route">
            <dl className="visit-proposal-summary__column">
              <VisitFact label="Phương tiện">Ô tô</VisitFact>
              <VisitFact label="Thời gian di chuyển chiều đi">{routeDuration(calculatedQuote?.route?.appliedDurationSeconds)}</VisitFact>
            </dl>
            <dl className="visit-proposal-summary__column visit-proposal-summary__column--center">
              <VisitFact label="Khoảng cách một chiều">{routeDistance(quote?.route?.appliedDistanceMeters)}</VisitFact>
              <VisitFact label="Thời gian di chuyển chiều về">{routeDuration(calculatedQuote?.route?.returnDurationSeconds)}</VisitFact>
            </dl>
            <RouteFee compact amount={calculatedQuote?.amountVnd} breakdown={calculatedQuote?.breakdown}
              tariff={quote?.tariff ?? tariff} distanceMeters={calculatedQuote?.route?.appliedDistanceMeters} comparison={routeComparison}
              routeActions={<>
                <div className="app-ui-actions">{adjustRoute}{resetRoute}</div>
                <div className="visit-proposal-feedback" aria-live="polite">{routeFeedback}
                  {quote?.status === 'PRICING_NOT_CONFIGURED' && <p role="status">Chưa cấu hình trụ sở để tính phí</p>}
                </div>
              </>} />
          </div>
          <ConfigProvider locale={viVN} theme={visitFormTheme}>
            <CompactVisitSchedule form={form} setForm={setForm} now={now} surveyMinutes={surveyMinutes}
              returnSeconds={quote?.route?.returnDurationSeconds} schedule={schedule}
              requiresPayment={quote?.amountVnd > 0} onExplain={() => setPreparationOpen(true)} />
          </ConfigProvider>
        </> : <>
          {returnPlan(quote?.route?.returnDurationSeconds)}
          <PreparationFields field={field} seconds={seconds} schedule={schedule} proposedAt={form.proposedAt}
            requiresPayment={quote?.amountVnd > 0} onExplain={() => setPreparationOpen(true)} />
        </>}
        <button type="submit" className="app-ui-button app-ui-button--primary visit-submit"
          disabled={!canSubmitQuote || busy || awaitingRefresh} aria-busy={sendingProposal}>
          <Icon name="send" size={17} />{sendingProposal ? 'Đang gửi báo cáo…' : 'Gửi báo cáo'}
        </button>
      </form>}
      {admin && !hasOnSiteReport && current?.reviewStatus === 'PENDING' && <div className="consultation-visit__review">
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => save('/site-visit/review',{decision:'APPROVE'})}>{current.channel === 'ON_SITE' && current.amountVnd === 0 ? 'Duyệt và chốt lịch miễn phí' : 'Duyệt báo giá'}</button>
        <form onSubmit={e => { e.preventDefault(); save('/site-visit/review',{decision:'RETURN',reason:form.reason}) }}>
          <label>Lý do trả sửa<input required {...field('reason')} /></label><button className="app-ui-button">Trả sửa</button></form></div>}
    </fieldset>}
    {hasOnSiteReport && <div className={canReviewReport ? 'consultation-visit__report-action app-ui-actions' : 'consultation-visit__report-action'}>
      <button type="button" className={canReviewReport ? 'app-ui-button' : 'consultation-visit__report-trigger'} aria-haspopup="dialog"
        onClick={() => setReportOpen(true)}>{!canReviewReport && <Icon name="report" size={16} />}Xem chi tiết báo cáo</button>
      {canReviewReport && <div className="consultation-visit__paired-actions">
        <button type="button" className="app-ui-button" aria-haspopup="dialog" disabled={busy || awaitingRefresh}
          onClick={() => { setError(''); setRejectionReason('') }}>Từ chối</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || awaitingRefresh}
          onClick={approveReport}>{current.amountVnd === 0 ? 'Duyệt và chốt lịch miễn phí' : 'Duyệt báo giá'}</button>
      </div>}
    </div>}
    {current?.reviewStatus === 'PENDING' && requestRescheduleButton}
  </SectionCard>
  {showPayment && <SectionCard className="consultation-payment"
    title={<span className="consultation-visit__title"><Icon name="report" size={17} />Thanh toán phí tư vấn tại vườn</span>}
    actions={<StatusBadge status={current.paymentStatus} label={current.paymentStatus === 'UNPAID' ? 'Phí chưa thanh toán' : current.paymentStatus === 'CONFIRMED' ? 'Đã thanh toán' : paymentLabels[current.paymentStatus] ?? 'Không xác định'} />}>
    <div className="consultation-payment__overview">
      <dl className="consultation-visit__facts">
        <VisitFact label="Phí tư vấn"><strong className="consultation-payment__amount">{money(current.amountVnd)}</strong></VisitFact>


        {hasPayOsOrder && <VisitFact label="Giao dịch PayOS">
          {payOsLabels[payOs.status] ?? 'Không xác định'} · Mã đơn {payOs.orderCode}
        </VisitFact>}
        {current.paymentDeadlineAt && <VisitFact label="Hạn thanh toán cuối cùng">{date(current.paymentDeadlineAt)}</VisitFact>}
        {current.amountVnd > 0 && current.paymentLinkValidityMinutes && <VisitFact label="Hiệu lực liên kết tối đa">{current.paymentLinkValidityMinutes} phút</VisitFact>}
        {canCreateLink && (!payOs || ['FAILED', 'EXPIRED'].includes(payOs.status)) && previewExpiry && <VisitFact label="Liên kết dự kiến hết hạn">{date(previewExpiry)}</VisitFact>}
        {payOs?.paymentLinkId && payOs.createdAt && <VisitFact label="Đã tạo liên kết lúc">{date(payOs.createdAt)}</VisitFact>}
        {payOs?.expiresAt && <VisitFact label="Liên kết PayOS hết hạn">{date(payOs.expiresAt)}</VisitFact>}
        {payOs?.status === 'PENDING' && !linkExpired && <VisitFact label="Thời gian còn lại">{Math.ceil((Date.parse(payOs.expiresAt) - now) / minute)} phút</VisitFact>}
      </dl>
      {!readOnly && canCreateLink && <button type="button" className="app-ui-button app-ui-button--primary"
        aria-busy={busy || awaitingRefresh} disabled={!visit.payOsEnabled || payOsBlocked || busy || awaitingRefresh}
        aria-describedby={!visit.payOsEnabled ? 'payos-unavailable' : undefined} onClick={createCheckout}>{creatingCheckout ? 'Đang tạo liên kết…' : 'Tạo liên kết thanh toán PayOS'}</button>}
      {current.reviewStatus !== 'PENDING' && requestRescheduleButton}
    </div>
    {((!readOnly && canSchedule) || hasPayOsOrder) && <div className="consultation-payment__actions">
      {!readOnly && canSchedule && <button type="button" className="app-ui-button app-ui-button--primary"
        disabled={busy || awaitingRefresh} onClick={() => save('/site-visit/schedule', {})}>Chốt lịch và thông báo kỹ sư</button>}
      {canCheckPayment && <button type="button" className="app-ui-button" onClick={checkPayment}
        aria-busy={checkingPayment} disabled={busy || awaitingRefresh}>
        <Icon name="refresh" className={checkingPayment ? 'consultation-payment__checking' : undefined} size={16} />
        {checkingPayment ? 'Đang kiểm tra...' : 'Kiểm tra thanh toán với PayOS'}
      </button>}
      {hasPayOsOrder && <button type="button" className="app-ui-button" aria-haspopup="dialog"
        onClick={() => setDetailsOrder(payOs.orderCode)}>Chi tiết giao dịch</button>}
    </div>}
    {paymentNotice && <p role={paymentNotice.error ? 'alert' : 'status'}>{paymentNotice.message}</p>}
    {appointmentPassed && <p role="status">Giờ hẹn dự kiến đã qua. Không thể tạo liên kết thanh toán PayOS.
      {admin && payOsBlocked && ' Hãy đối soát đơn hiện tại trước khi yêu cầu hẹn lại.'}
    </p>}
    {current.payment && !current.scheduledAt && workStarted && <p role="status">Đã ghi nhận thanh toán. Thời điểm bắt đầu công tác đã qua.</p>}
    {rescheduleRequested && <p role="status">Chờ kỹ sư đề xuất lịch mới.</p>}
    {current.amountVnd > 0 && !current.paymentDeadlineAt && current.paymentDeadlineDate && <p>Hạn thanh toán đến hết ngày {calendarDate(current.paymentDeadlineDate)} (giờ Việt Nam).</p>}
    {deadlinePassed && <p role="status">Đã hết hạn thanh toán. Cần yêu cầu kỹ sư hẹn lại với khách hàng.</p>}
    {awaitingPayment && linkExpired && !deadlinePassed && <p role="status">Link PayOS đã hết hạn. Hạn thanh toán vẫn còn. Quản trị viên có thể đối soát trước khi tạo link mới.</p>}
    {(admin || readOnly) && current.payment && <div className="consultation-payment__receipt">
      <strong>{current.payment.source === 'PAYOS' ? 'Thanh toán đã được PayOS xác nhận.' : 'Biên nhận phí tư vấn'}</strong>
      <p>Thực nhận {money(current.payment.paidAmountVnd)} · {date(current.payment.paidAt)} · {current.payment.reference}</p>
      <EvidenceImages vietnamese images={current.payment.bills ?? []} />
    </div>}
    {!readOnly && <fieldset disabled={busy || awaitingRefresh} className="management-form consultation-visit__controls">
      {(admin || editable) && payOs && current?.paymentStatus !== 'CONFIRMED' && <div className="consultation-payment__attempt">
            <p>Số tiền: {money(payOs.amountVnd ?? current?.amountVnd)}</p>
            {['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'].includes(payOs.status) && <p>Chưa thể chốt lịch hoặc xác nhận thu thủ công khi giao dịch PayOS đang chờ hoặc cần đối soát.</p>}
            {payOs.status === 'PENDING' && !linkExpired && payOs.checkoutUrl && <div className="consultation-payment__checkout">
              <div className="consultation-payment__link">
              <p>{admin ? 'Kỹ sư phụ trách có thể lấy liên kết này trong hồ sơ để gửi khách.' : 'Sao chép liên kết và gửi khách để thanh toán phí tư vấn.'}</p>
              <label>Liên kết thanh toán PayOS<input readOnly value={payOs.checkoutUrl} onFocus={event => event.currentTarget.select()} /></label>
              <button type="button" className="app-ui-button" onClick={async () => {
                try { await navigator.clipboard.writeText(payOs.checkoutUrl); setCopied(true) }
                catch { setError('Không thể sao chép tự động. Hãy sao chép liên kết trong ô phía trên.') }
              }}>Sao chép liên kết</button>{copied && <p role="status">Đã sao chép liên kết.</p>}
              </div>
              {payOs.qrCode && <figure><QRCode value={payOs.qrCode} size={176} /><figcaption>Mã QR thanh toán PayOS</figcaption></figure>}
            </div>}
          </div>}
      {!admin && editable && awaitingPayment && !payOs && <p role="status">Báo giá đã được duyệt. Đang chờ quản trị viên tạo liên kết thanh toán.</p>}
      {canCreateLink && <>
        {!visit.payOsEnabled && <div className="consultation-payment__notice">
          <p id="payos-unavailable">Máy chủ chưa sẵn sàng tạo liên kết PayOS. Kiểm tra cấu hình PayOS và URL HTTPS quay về.</p>
          <button type="button" className="app-ui-button" onClick={refreshVisit}>Kiểm tra lại cấu hình</button>
        </div>}
          {!requiresPayOs && <form className="management-form" onSubmit={e => { e.preventDefault(); if (payOsBlocked) return; save('/site-visit/payments/confirm',{
          paidAmountVnd:Number(form.paid), paidAt:new Date(form.paidAt).toISOString(), reference:form.reference, bills }) }}>
          <fieldset disabled={payOsBlocked} className="management-form">
          <label>Số tiền thực nhận (VND)<input required type="number" min="1" step="1" {...field('paid')} /></label>
          <label>Thời điểm giao dịch<input required type="datetime-local" {...field('paidAt')} /></label>
          <label>Mã tham chiếu<input required {...field('reference')} /></label><EvidenceImages vietnamese images={bills} onChange={setBills} onBusyChange={setReading} />
          <button disabled={reading || !bills.length}>Xác nhận đã nhận tiền</button></fieldset></form>}
      </>}
    </fieldset>}
  </SectionCard>}
  {detailsOrder === payOs?.orderCode && hasPayOsOrder && <PayOsDetailsDialog
    attempt={payOs} admin={admin} historyOnly={withdrawn} receipt={current.payment} onClose={() => setDetailsOrder(null)} />}
  {reportOpen && hasOnSiteReport && <ManagementDialog title={<>
      <small className="visit-report-reference">Hồ sơ tư vấn #{consultationId} · Phiên bản {report.revision}</small>
      Báo cáo chi phí và lịch khảo sát
    </>}
    className="consultation-visit__report-dialog visit-report-dialog--engineer" onClose={closeReport} closeLabel="Đóng hộp thoại">
    <div className="consultation-visit__report-dialog-body">
      {pastReports.length > 0 && <label>Phiên bản báo cáo <select value={report.revision} onChange={event => {
        setReportRevision(Number(event.target.value))
      }}>
        {[current, ...pastReports].map(item => <option value={item.revision} key={item.revision}>Phiên bản {item.revision}</option>)}
      </select></label>}
      <div className="visit-report-meta">
        <StatusBadge status={report.reviewStatus} label={reviewLabels[report.reviewStatus] ?? 'Không xác định'} /> Tư vấn tại vườn
      </div>
      <VisitReportDetails current={report} engineerLayout tariff={report.appliedTariff ?? (report.tariffVersion === tariff?.version ? tariff : null)} />
      {report.route && <div className="visit-report-map-panel">
        <h3>Lộ trình di chuyển</h3>
        <SiteVisitRouteMap key={report.revision} origin={report.route.origin} destination={report.route.destination} route={report.route} readOnly />
      </div>}
      {report.route?.adjustment && <SiteVisitRouteComparison route={report.route} amount={report.amountVnd} money={money} />}
    </div>
    <footer><button type="button" className="app-ui-button" onClick={closeReport}>Đóng</button></footer>
  </ManagementDialog>}
  {canReviewReport && rejectionReason !== null && <ManagementDialog title="Từ chối báo giá" closeLabel="Đóng hộp thoại"
    onClose={closeRejection} closeDisabled={busy} initialFocusRef={rejectionReasonRef}>
    <form className="management-form" aria-busy={busy} onSubmit={async event => {
      event.preventDefault()
      const reason = rejectionReason.trim()
      if (!reason || busy || awaitingRefresh) return
      if (await save('/site-visit/review', { decision: 'RETURN', reason })) setRejectionReason(null)
    }}>
      <label>Lý do từ chối
        <textarea ref={rejectionReasonRef} required rows={3} value={rejectionReason} disabled={busy || awaitingRefresh}
          onChange={event => setRejectionReason(event.target.value)} />
      </label>
      {error && <p role="alert" className="management-error">{error}</p>}
      <div className="consultation-visit__paired-actions">
        <button type="button" className="app-ui-button" disabled={busy} onClick={closeRejection}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary"
          disabled={!rejectionReason.trim() || busy || awaitingRefresh}>Xác nhận</button>
      </div>
    </form>
  </ManagementDialog>}
  {preparationOpen && <ManagementDialog title="Cách tính thời gian chuẩn bị" closeLabel="Đóng hộp thoại"
    onClose={() => setPreparationOpen(false)} className="visit-policy-dialog">
    <div className="visit-policy-dialog__body">
      <p>Hạn thanh toán = Giờ hẹn tư vấn − Thời gian lái xe một chiều từ OSRM − Thời gian chuẩn bị do AE nhập.</p>
      <p>Thời gian chuẩn bị gồm kiểm tra thanh toán, chốt lịch, chuẩn bị thiết bị và hồ sơ, nghỉ ngơi và dự phòng.</p>
      <p>Ví dụ: Hẹn 14:00, lái xe 3 giờ và chuẩn bị 5 giờ thì hạn thanh toán là 06:00 cùng ngày.</p>
    </div>
    <footer><button type="button" className="app-ui-button" onClick={() => setPreparationOpen(false)}>Đóng</button></footer>
  </ManagementDialog>}
  {editingAdjustment && <RouteAdjustmentDialog systemRoute={systemRoute}
    initial={adjustmentActive ? adjustment.values : null} onClose={() => setEditingAdjustment(false)}
    onApply={values => {
      setAdjustment({ routeKey, values })
      setForm(previous => ({ ...previous, confirmedQuoteId: null }))
      setEditingAdjustment(false)
    }} />}
  </div>
}

function RouteAdjustmentDialog({ systemRoute, initial, onClose, onApply }) {
  const [values, setValues] = useState({
    distanceKm: initial?.distanceKm ?? '',
    durationMinutes: initial?.durationSeconds == null ? '' : initial.durationSeconds / 60,
    source: initial?.source ?? '',
    reason: initial?.reason ?? '',
  })
  const input = key => ({ value: values[key], onChange: event => setValues({ ...values, [key]: event.target.value }) })
  return <ManagementDialog title="Điều chỉnh khoảng cách và thời gian" closeLabel="Đóng hộp thoại" onClose={onClose}>
    <form className="management-form" onSubmit={event => {
      event.preventDefault()
      if ((!values.distanceKm && !values.durationMinutes) || !values.reason.trim()) return
      onApply({
        distanceKm: values.distanceKm === '' ? null : Number(values.distanceKm),
        durationSeconds: values.durationMinutes === '' ? null : Math.round(Number(values.durationMinutes) * 60),
        source: values.source, reason: values.reason.trim(),
      })
    }}>
      {systemRoute && <p>OSRM · {systemRoute.distanceMeters / 1000} km · {Math.ceil(systemRoute.durationSeconds / 60)} phút</p>}
      <label>Khoảng cách tham khảo (km)<input type="number" min=".001" max="9999999.99" step=".001" required={!systemRoute} {...input('distanceKm')} /></label>
      <label>Thời gian tham khảo (phút)<input type="number" min="1" max="10080" step="1" required={!systemRoute} {...input('durationMinutes')} /></label>
      <label>Nguồn tham khảo<select required {...input('source')}><option value="">Chọn nguồn</option>
        <option value="GOOGLE_MAPS">Google Maps</option><option value="CUSTOMER">Khách hàng xác nhận</option><option value="OTHER">Nguồn khác</option>
      </select></label>
      <label>Lý do điều chỉnh<textarea required maxLength={1000} {...input('reason')} /></label>
      <footer><button type="button" className="app-ui-button" onClick={onClose}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={(!values.distanceKm && !values.durationMinutes) || !values.reason.trim()}>Áp dụng</button></footer>
    </form>
  </ManagementDialog>
}

export function PayOsDetailsDialog({ attempt, admin, receipt, onClose, historyOnly = false, inline = false }) {
  const closeRef = useRef(null)
  const [copyMessage, setCopyMessage] = useState('')
  const detail = useApiQuery('payos-detail:' + attempt.orderCode + ':' + attempt.status,
    signal => api.request(`/api/payments/payos/${attempt.orderCode}`, { signal }), Boolean(admin && !historyOnly))
  const transaction = detail.data
  const status = attempt.status
  const payment = status === 'SUCCEEDED' && receipt?.source === 'PAYOS' ? receipt : null
  const amount = transaction?.amountVnd ?? attempt.amountVnd
  const paidAt = transaction?.paidAt ?? payment?.paidAt ?? attempt.paidAt
  const reference = transaction?.providerReference || payment?.reference
  const linkId = transaction?.paymentLinkId || attempt.paymentLinkId
  const checkoutUrl = historyOnly || (inline && (status !== 'PENDING' || Date.parse(attempt.expiresAt) <= Date.now())) ? null : transaction?.checkoutUrl || attempt.checkoutUrl
  const qrCode = !historyOnly && status === 'PENDING' && (!inline || checkoutUrl) ? transaction?.qrCode ?? attempt.qrCode : null
  const succeeded = status === 'SUCCEEDED'
  const paymentUrl = /^https:\/\//i.test(checkoutUrl ?? '') ? checkoutUrl : null
  const copy = (value, label) => <button type="button" className="visit-payos-copy" aria-label={'Sao chép ' + label} title={'Sao chép ' + label}
    onClick={async () => {
      try { await navigator.clipboard.writeText(String(value)); setCopyMessage('Đã sao chép ' + label + '.') }
      catch { setCopyMessage('Không thể sao chép. Vui lòng thử lại.') }
    }}><Icon name="clipboard" size={15} /></button>
  const timestamp = value => {
    const local = vietnamDateTimeInput(value)
    if (!local) return '—'
    return <time dateTime={value}><strong>{new Date(value).toLocaleTimeString('vi-VN', {
      timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
    })}</strong><span>{calendarDate(local.slice(0, 10))}</span></time>
  }
  const inlineTimestamp = value => {
    const local = vietnamDateTimeInput(value)
    return local ? new Date(value).toLocaleTimeString('vi-VN', {
      timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
    }) + ' · ' + calendarDate(local.slice(0, 10)) : '—'
  }
  if (inline) return <div className="site-payment-details">
    <div className="site-payment-summary">
      <div className="site-payment-summary__main">
        <div><small>Số tiền thanh toán</small><strong>{money(amount)}</strong></div>
        <div className="site-payment-summary__status">
          {succeeded ? <strong><Icon name="check" size={16} /> Đã thanh toán</strong>
            : <StatusBadge status={status} label={payOsLabels[status] ?? 'Không xác định'} />}
          {paidAt && <small>{inlineTimestamp(paidAt)}</small>}
        </div>
      </div>
      {(transaction?.providerAmountVnd != null || transaction?.providerCode) && <dl className="site-payment-fields site-payment-summary__provider">
        {transaction.providerAmountVnd != null && <VisitFact label="Số tiền PayOS ghi nhận">{money(transaction.providerAmountVnd)}</VisitFact>}
        {transaction.providerCode && <VisitFact label="Mã kết quả PayOS">{transaction.providerCode}</VisitFact>}
      </dl>}
    </div>
    {detail.loading && <p role="status">Đang tải chi tiết giao dịch…</p>}
    {detail.error && <p role="alert">Không tải được thông tin bổ sung. <button type="button" className="app-ui-button" onClick={detail.reload}>Thử lại</button></p>}
    <section><h3>Thông tin giao dịch</h3><dl className="site-payment-fields">
      <VisitFact label="Mã đơn PayOS"><span className="visit-payos-copy-row">{attempt.orderCode}{copy(attempt.orderCode, 'mã đơn')}</span></VisitFact>
      {reference && <VisitFact label="Mã tham chiếu"><span className="visit-payos-copy-row">{reference}{copy(reference, 'mã tham chiếu')}</span></VisitFact>}
    </dl></section>
    <section><h3>Thời gian giao dịch</h3><dl className="site-payment-fields site-payment-fields--three">
      <VisitFact label="Thời điểm tạo">{inlineTimestamp(attempt.createdAt)}</VisitFact>
      <VisitFact label="Hạn thanh toán">{inlineTimestamp(attempt.expiresAt)}</VisitFact>
      <VisitFact label="Thời gian thanh toán">{inlineTimestamp(paidAt)}</VisitFact>
    </dl></section>
    {(linkId || paymentUrl || qrCode) && <section><h3>Thông tin thanh toán</h3><dl className="site-payment-links">
      {linkId && <VisitFact label="Mã liên kết thanh toán"><span className="visit-payos-copy-row site-payment-link">{linkId}{copy(linkId, 'mã liên kết')}</span></VisitFact>}
      {paymentUrl && <VisitFact label="Đường dẫn thanh toán"><span className="visit-payos-copy-row site-payment-link"><a href={paymentUrl} target="_blank" rel="noreferrer">{paymentUrl}</a>{copy(paymentUrl, 'đường dẫn thanh toán')}</span></VisitFact>}
      {qrCode && <VisitFact label="Mã QR thanh toán"><QRCode value={qrCode} size={160} /></VisitFact>}
    </dl></section>}
    <span className={copyMessage ? 'visit-payos-copy-message' : 'app-ui-sr-only'} role="status">{copyMessage}</span>
  </div>
  const receiptDetails = payment && <section className={succeeded ? 'visit-payos-receipt' : undefined}>
    <h3>Biên nhận thanh toán</h3>
    <div className="visit-payos-receipt__card">
      <dl className="visit-payos-dates">
        {payment.paidAmountVnd != null && <VisitFact label="Số tiền thực nhận"><strong>{money(payment.paidAmountVnd)}</strong></VisitFact>}
        {payment.verifiedAt && <VisitFact label="Thời gian xác nhận biên nhận">{timestamp(payment.verifiedAt)}</VisitFact>}
      </dl>
      {payment.verifiedAt && <p><Icon name="check" size={14} /> Đã xác nhận biên nhận thanh toán</p>}
    </div>
  </section>
  return <ManagementDialog title={<><Icon name="report" size={22} /><span>Chi tiết giao dịch PayOS</span></>} closeLabel="Đóng hộp thoại"
    className={`consultation-visit__report-dialog consultation-payment__dialog visit-payos-dialog${succeeded ? ' visit-payos-dialog--succeeded' : ''}`} onClose={onClose} initialFocusRef={closeRef}
    description="Thanh toán chi phí tư vấn tại vườn">
    <div className="consultation-visit__report-dialog-body visit-payos-body">
      <div className="visit-payos-amount"><div><span>Số tiền thanh toán</span><strong>{money(amount)}</strong></div>
        {succeeded ? <div className="visit-payos-paid"><strong><Icon name="check" size={15} /> Đã thanh toán</strong>
          {paidAt && timestamp(paidAt)}</div> : <StatusBadge status={status} label={payOsLabels[status] ?? 'Không xác định'} />}</div>
      {detail.loading && <p role="status">Đang tải chi tiết giao dịch...</p>}
      {detail.error && <p role="alert">Không tải được thông tin bổ sung. <button type="button" className="app-ui-button" onClick={detail.reload}>Thử lại</button></p>}
      <div className={'visit-payos-layout' + (!succeeded && (qrCode || paymentUrl) ? ' visit-payos-layout--payment' : '')}>
        <div className="visit-payos-data">
          <section><h3>Thông tin giao dịch</h3><dl className={succeeded ? 'visit-payos-dates' : undefined}>
            <VisitFact label="Mã đơn PayOS"><span className="visit-payos-copy-row"><strong>{attempt.orderCode}</strong>{copy(attempt.orderCode, 'mã đơn')}</span></VisitFact>
            {succeeded && reference && <VisitFact label="Mã tham chiếu"><span className="visit-payos-copy-row"><strong>{reference}</strong>{copy(reference, 'mã tham chiếu')}</span></VisitFact>}
          </dl><dl className="visit-payos-dates">
            {attempt.createdAt && <VisitFact label="Thời điểm tạo">{timestamp(attempt.createdAt)}</VisitFact>}
            {attempt.expiresAt && <VisitFact label="Hạn thanh toán">{timestamp(attempt.expiresAt)}</VisitFact>}
            {!succeeded && paidAt && <VisitFact label="Thời gian thanh toán">{timestamp(paidAt)}</VisitFact>}
            {!succeeded && reference && <VisitFact label="Mã tham chiếu">{reference}</VisitFact>}
            {transaction?.providerAmountVnd != null && <VisitFact label="Số tiền PayOS ghi nhận">{formatVnd(transaction.providerAmountVnd)}</VisitFact>}
          </dl></section>
          {receiptDetails}
          {(linkId || (!succeeded && paymentUrl)) && <section><h3>Thông tin thanh toán</h3><dl>
            {linkId && <VisitFact label="Mã liên kết thanh toán"><span className="visit-payos-copy-row"><span className="visit-payos-value" title={linkId}>{linkId}</span>{copy(linkId, 'mã liên kết')}</span></VisitFact>}
            {!succeeded && paymentUrl && <VisitFact label="Đường dẫn thanh toán"><span className="visit-payos-copy-row"><a className="visit-payos-value" href={paymentUrl} target="_blank" rel="noreferrer" title={paymentUrl}>{paymentUrl.replace(/^https:\/\//i, '')}</a>{copy(paymentUrl, 'đường dẫn thanh toán')}</span></VisitFact>}
          </dl></section>}
          {(status === 'RECONCILIATION_REQUIRED' || transaction?.providerCode) && <section><h3>Thông tin đối soát</h3><dl>
            {status === 'RECONCILIATION_REQUIRED' && <VisitFact label="Trạng thái đối soát">Cần đối soát</VisitFact>}
            {transaction?.providerCode && <VisitFact label="Mã kết quả PayOS">{transaction.providerCode}</VisitFact>}
          </dl></section>}
        </div>
        {!succeeded && (qrCode || paymentUrl) && <section className="visit-payos-qr">
          {qrCode && <><h3>Mã QR thanh toán</h3><QRCode value={qrCode} size={176} /><p>Quét mã bằng ứng dụng ngân hàng để thanh toán</p></>}
          {paymentUrl && <a className="app-ui-button app-ui-button--primary" href={paymentUrl} target="_blank" rel="noreferrer">Mở trang thanh toán <Icon name="arrow" size={14} /></a>}
        </section>}
      </div>
      <span className={copyMessage ? 'visit-payos-copy-message' : 'app-ui-sr-only'} role="status">{copyMessage}</span>
    </div>
    <footer><button ref={closeRef} type="button" className="app-ui-button" onClick={onClose}>Đóng</button></footer>
  </ManagementDialog>
}

function VisitFact({ label, children }) {
  return <div><dt>{label}</dt><dd>{children}</dd></div>
}

function VisitCountdown({ deadline, now, hasFee }) {
  const labelId = useId()
  const remaining = Math.max(0, Math.ceil((deadline - now) / 1000))
  const days = Math.floor(remaining / 86400)
  const time = [Math.floor(remaining / 3600) % 24, Math.floor(remaining / 60) % 60, remaining % 60]
    .map(value => String(value).padStart(2, '0')).join(':')
  return <dl className="consultation-visit__feedback consultation-visit__countdown">
    <dt id={labelId}>{hasFee ? 'Còn lại đến hạn thanh toán' : 'Còn lại đến lúc chuẩn bị'}</dt>
    <dd>
      {remaining > 0
        ? <span role="timer" aria-labelledby={labelId}>{days ? `${days} ngày ` : ''}{time}</span>
        : <span role="status">{hasFee ? 'Đã hết hạn thanh toán' : 'Đã đến lúc chuẩn bị'}</span>}
    </dd>
  </dl>
}

function VisitReport({ current }) {
  const showDecisionDetails = current.reviewStatus === 'PENDING'
  const reviewReason = current.reviewReason && <VisitFact label="Lý do phản hồi">{current.reviewReason}</VisitFact>
  return <>
    <dl className="consultation-visit__facts">
      <VisitFact label="Hình thức trong báo cáo">{current.channel === 'ONLINE' ? 'Trực tuyến' : 'Tại vườn'}</VisitFact>
      <VisitFact label="Phí đề xuất">{money(current.amountVnd)}</VisitFact>
      <VisitFact label={current.scheduledAt ? 'Lịch tư vấn đã chốt (giờ Việt Nam)' : 'Lịch tư vấn dự kiến (giờ Việt Nam)'}>
        {current.proposedAt ? date(current.proposedAt) : 'Chưa cung cấp'}
      </VisitFact>
      <VisitFact label="Thanh toán">{paymentLabels[current.paymentStatus] ?? 'Không xác định'}</VisitFact>
      <VisitFact label="Chốt lịch">{current.reviewStatus === 'WITHDRAWN' ? 'Đã giải phóng lịch' : current.scheduledAt ? 'Đã chốt lịch' : 'Chưa chốt'}</VisitFact>
    </dl>
    {current.changeReason && showDecisionDetails && <dl className="consultation-visit__feedback"><VisitFact label="Lý do thay đổi hình thức tư vấn">{current.changeReason}</VisitFact></dl>}
    {current.reviewStatus === 'RETURNED' && reviewReason && <dl className="consultation-visit__feedback">{reviewReason}</dl>}
    {current.channel !== 'ON_SITE' && <details className="consultation-visit__details" key={current.reviewStatus} open={showDecisionDetails || undefined}>
      <summary>Xem chi tiết báo cáo</summary>
      <VisitReportDetails current={current} hideChangeReason={showDecisionDetails} hideReviewReason={current.reviewStatus === 'RETURNED'} />
    </details>}
  </>
}

function surveyPlan(proposedAt, surveyMinutes, returnSeconds) {
  const appointment = Date.parse(proposedAt + '+07:00')
  const surveyEnd = appointment + surveyMinutes * 60000
  const returnAt = surveyEnd + returnSeconds * 1000
  return {
    surveyEnd: surveyMinutes > 0 && Number.isFinite(surveyEnd) ? date(surveyEnd) : null,
    returnAt: surveyMinutes > 0 && returnSeconds > 0 && Number.isFinite(returnAt) ? date(returnAt) : null,
  }
}

function readVisitDuration(value) {
  const compact = /^(\d{2,})([0-5]\d)$/.exec(value)
  const parts = compact ?? /^(\d+)[:.]([0-5]\d)$/.exec(value)
  if (!parts || !Number.isSafeInteger(Number(parts[1]) * 60 + Number(parts[2]))) return null
  return { hours: Number(parts[1]), minutes: Number(parts[2]) }
}

function displayVisitDuration(totalMinutes, separator = ':') {
  return `${String(Math.floor(totalMinutes / 60)).padStart(2, '0')}${separator}${String(totalMinutes % 60).padStart(2, '0')}`
}

function CompactVisitSchedule({ form, setForm, now, surveyMinutes, returnSeconds, schedule, requiresPayment, onExplain }) {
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


function SurveyDurationFields({ field, proposedAt, surveyMinutes, returnSeconds }) {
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

function PreparationFields({ field, seconds, schedule, proposedAt, requiresPayment, onExplain }) {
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


function RouteFee({ amount, breakdown, tariff, distanceMeters, submitted = false, tariffVersion = tariff?.version, compact = false, reportSummary = false, routeActions, comparison }) {
  const [open, setOpen] = useState(false)
  const meters = breakdown?.distanceMeters ?? distanceMeters
  const tiers = tariff?.version ? [
    { label: 'Dưới ' + tariff.freeBelowKm + ' km', price: 'Miễn phí' },
    { label: 'Từ ' + tariff.freeBelowKm + ' đến ' + tariff.firstTierThroughKm + ' km', price: money(tariff.firstTierVnd) },
    { label: 'Trên ' + tariff.firstTierThroughKm + ' đến ' + tariff.baseThroughKm + ' km', price: money(tariff.baseVnd) },
    { label: 'Trên ' + tariff.baseThroughKm + ' km', price: money(tariff.baseVnd) + ' + ' + money(tariff.extraVndPerKm) + ' × số km vượt quá ' + tariff.baseThroughKm + ' km theo khoảng cách thực tế.' },
  ] : []
  const tier = meters == null || !tariff?.version || (submitted && !breakdown) ? null
    : meters < tariff.freeBelowKm * 1000 ? 0 : meters <= tariff.firstTierThroughKm * 1000 ? 1
      : meters <= tariff.baseThroughKm * 1000 ? 2 : 3
  const kilometers = value => (value / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 6 }) + ' km'
  const canExplain = Boolean(breakdown || tiers.length > 0)
  const explainButton = <button type="button" className={compact || reportSummary ? 'visit-proposal-policy' : 'app-ui-button visit-policy-button'}
    aria-haspopup="dialog" onClick={() => setOpen(true)}><Icon name="info" size={15} />Xem cách tính phí</button>
  return <section className={reportSummary ? 'visit-report-fee' : compact ? 'visit-proposal-fee' : 'visit-route-fee'}>
    {reportSummary ? <>
      <h3>Chi phí tư vấn</h3><strong>{money(amount)}</strong>
      {canExplain && explainButton}
    </> : compact ? <>
      <div className="visit-proposal-summary__column visit-proposal-summary__column--end">
        <div><h3>Chi phí tư vấn dự kiến</h3><strong className="visit-route-fee__total" role="status">{money(amount)}</strong></div>
        <div className="visit-proposal-fee__policy">{canExplain && explainButton}</div>
      </div>
      {comparison}
      <div className="visit-proposal-summary__footer">
        <div className="visit-proposal-summary__actions">{routeActions}</div>
      </div>
    </> : <>
      <h3>{submitted ? 'Chi phí tư vấn' : 'Chi phí tư vấn dự kiến'}</h3>
      <div className="visit-section-heading">
        <strong className="visit-route-fee__total" role="status">{money(amount)}</strong>
        {canExplain && explainButton}
      </div>
      {tier != null && <small>Mức áp dụng · {tiers[tier].label}</small>}
    </>}
    {open && canExplain && <ManagementDialog title="Chi tiết cách tính phí tư vấn" closeLabel="Đóng hộp thoại"
      onClose={() => setOpen(false)} className="visit-policy-dialog">
      <div className="visit-policy-dialog__body">
        {meters != null && <dl className="visit-route-facts"><VisitFact label="Khoảng cách đường bộ một chiều">{kilometers(meters)}</VisitFact></dl>}
        {(compact || reportSummary) && tier != null && <p>Mức áp dụng · {tiers[tier].label}</p>}
        {tiers.length > 0 && <table className="visit-policy-table">
          <thead><tr><th scope="col">Khoảng cách một chiều</th><th scope="col">Phí tư vấn</th></tr></thead>
          <tbody>{tiers.map(({ label, price }, index) => <tr key={label} aria-current={index === tier ? 'true' : undefined}>
            <th scope="row">{label}</th><td>{price}</td>
          </tr>)}</tbody>
        </table>}
        <dl className="visit-route-facts">
          {breakdown && <>
            <VisitFact label="Phí cơ bản">{money(breakdown.baseFeeVnd)}</VisitFact>
            {breakdown.excessMeters > 0 && <>
              <VisitFact label="Khoảng cách vượt">{kilometers(breakdown.excessMeters)}</VisitFact>
              <VisitFact label={tariffVersion === 'ROAD-40-65-100-v1' ? 'Số km vượt làm tròn lên' : tariffVersion === 'ROAD-40-65-100-v2' ? 'Số km vượt tính phí (bỏ phần thập phân)' : 'Số km vượt tính phí'}>{kilometers(breakdown.roundedExcessKm * 1000)}</VisitFact>
              <VisitFact label="Phí vượt mức">{tariff?.extraVndPerKm != null && <>{breakdown.roundedExcessKm.toLocaleString('vi-VN', { maximumFractionDigits: 6 })} × {money(tariff.extraVndPerKm)} = </>}{money(breakdown.extraFeeVnd)}</VisitFact>
            </>}
          </>}
          <VisitFact label="Tổng chi phí"><strong>{money(breakdown?.totalVnd ?? amount)}</strong></VisitFact>
        </dl>
      </div>
      <footer><button type="button" className="app-ui-button" onClick={() => setOpen(false)}>Đóng</button></footer>
    </ManagementDialog>}
  </section>
}

function VisitReportDetails({ current, tariff = current.appliedTariff, hideChangeReason, hideReviewReason, engineerLayout = false }) {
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
