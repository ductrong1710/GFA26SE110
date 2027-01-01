import DetailAction from '../../../shared/ui/DetailAction'
import PaymentStatus from '../../payments/components/PaymentStatus'
import { useEffect, useId, useRef, useState } from 'react'
import { ConfigProvider, QRCode } from 'antd'
import viVN from 'antd/locale/vi_VN'
import 'dayjs/locale/vi'
import ConsultationDraftGuard from './ConsultationDraftGuard'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { SectionCard, StatusBadge } from '../../../shared/ui'
import Icon from '../../../shared/components/Icon'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { vietnamDateTimeInput } from '../../../shared/utils/display'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import SiteVisitRouteMap, { routeDistance, routeDuration, SiteVisitRouteComparison } from './SiteVisitRouteMap'
import { money, date, calendarDate, minute, day, schedulePreview, displayVisitDuration } from '../utils/visitSchedule.js'
import { visitFormTheme, CompactVisitSchedule, SurveyDurationFields, PreparationFields } from './VisitSchedule.jsx'
import { reviewLabels, paymentLabels, payOsLabels } from '../constants/visitStatus.js'
import { payOsResults, PayOsDetailsDialog } from '../../payments/components/PayOsDetailsDialog.jsx'
import { RouteAdjustmentDialog } from './RouteAdjustmentDialog.jsx'
import { VisitFact } from './VisitFact.jsx'
import { VisitCountdown } from './VisitCountdown.jsx'
import { VisitReport, VisitReportDetails } from './VisitReport.jsx'
import { RouteFee } from './RouteFee.jsx'

export { PayOsDetailsDialog } from '../../payments/components/PayOsDetailsDialog.jsx'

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
  const canRequestReschedule = admin && !visit.schedule?.scheduleWarnings?.includes('WAITING_RESCHEDULE') && !visit.schedule?.allowedActions?.includes('REQUEST_RESCHEDULE') && !visit.schedule?.scheduleWarnings?.includes('CUSTOMER_DECLINED') && !payOsUnresolved && current?.channel === 'ON_SITE' && current.proposedAt &&
    (visit.processingChannel ?? visit.channel) === 'ON_SITE' && (
      affectedBeforeDeparture && ['PENDING', 'APPROVED'].includes(current.reviewStatus) ||
      current.reviewStatus === 'APPROVED' && (
        current.returnedAt && current.workIssue && !current.surveyCompletedAt ||
        current.amountVnd > 0 && !current.scheduledAt &&
          (deadlinePassed || (current.payment ? workStarted || paidTooLate : Date.parse(current.proposedAt) <= now))
    ))
  const canSchedule = admin && current?.reviewStatus === 'APPROVED' && current.channel === 'ON_SITE' &&
    !current.scheduledAt && current.workStatus !== 'WAITING_DEPARTURE' && (current.amountVnd === 0 ? current.paymentStatus === 'NOT_REQUIRED' : current.paymentStatus === 'CONFIRMED') && !payOsUnresolved && !workStarted &&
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
      {editable && !visit.schedule?.canReschedule && rescheduleRequested && !payOsUnresolved && <form className="management-form" onSubmit={event => {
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
    {canReviewReport && workStarted && <div role="alert" className="consultation-visit__feedback management-error">
      <strong>Quá hạn phê duyệt</strong><p>Đã qua thời gian bắt đầu chuẩn bị. Vui lòng trả lại báo cáo để AE thống nhất lịch hẹn mới với khách hàng.</p>
    </div>}
    {hasOnSiteReport && <div className={canReviewReport ? 'consultation-visit__report-action app-ui-actions' : 'consultation-visit__report-action'}>
      <DetailAction aria-label="Chi tiết báo cáo" aria-haspopup="dialog"
        onClick={() => setReportOpen(true)} />
      {canReviewReport && <div className="consultation-visit__paired-actions">
        <button type="button" className="app-ui-button" aria-haspopup="dialog" disabled={busy || awaitingRefresh}
          onClick={() => { setError(''); setRejectionReason('') }}>{workStarted ? 'Trả lại báo cáo' : 'Từ chối'}</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || awaitingRefresh || workStarted}
          onClick={approveReport}>{current.amountVnd === 0 ? 'Duyệt và chốt lịch miễn phí' : 'Duyệt báo giá'}</button>
      </div>}
    </div>}
    {current?.reviewStatus === 'PENDING' && requestRescheduleButton}
  </SectionCard>
  {showPayment && <SectionCard className="consultation-payment"
    title={<span className="consultation-visit__title"><Icon name="report" size={17} />Thanh toán phí tư vấn tại vườn</span>}
    actions={<PaymentStatus status={deadlinePassed ? 'EXPIRED' : current.paymentStatus} label={deadlinePassed ? 'Hết hạn thanh toán' : current.paymentStatus === 'UNPAID' ? 'Phí chưa thanh toán' : current.paymentStatus === 'CONFIRMED' ? 'Đã thanh toán' : paymentLabels[current.paymentStatus] ?? 'Không xác định'} />}>
    <div className="consultation-payment__overview">
      <dl className="consultation-visit__facts">
        <VisitFact label="Phí tư vấn"><strong className="consultation-payment__amount">{money(current.amountVnd)}</strong></VisitFact>


        {hasPayOsOrder && <VisitFact label="Giao dịch PayOS">
          <PaymentStatus status={payOs.status} label={payOsLabels[payOs.status] ?? 'Không xác định'} /> · Mã đơn {payOs.orderCode}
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
    {current.paymentStatus === 'CONFIRMED' && current.scheduledAt && current.scheduledBy == null &&
      <p role="status">Hệ thống đã chốt lịch khảo sát và thông báo cho kỹ sư.</p>}
    {!readOnly && canSchedule && current.paymentStatus === 'CONFIRMED' &&
      <p role="status">Đã nhận tiền nhưng lịch chưa được chốt. Kiểm tra lịch trước khi chốt thủ công.</p>}
    {((!readOnly && canSchedule) || hasPayOsOrder) && <div className="consultation-payment__actions">
      {!readOnly && canSchedule && <button type="button" className="app-ui-button app-ui-button--primary"
        disabled={busy || awaitingRefresh} onClick={() => save('/site-visit/schedule', {})}>Chốt lịch và thông báo kỹ sư</button>}
      {canCheckPayment && <button type="button" className="app-ui-button" onClick={checkPayment}
        aria-busy={checkingPayment} disabled={busy || awaitingRefresh}>
        <Icon name="refresh" className={checkingPayment ? 'consultation-payment__checking' : undefined} size={16} />
        {checkingPayment ? 'Đang kiểm tra...' : 'Kiểm tra thanh toán với PayOS'}
      </button>}
      {hasPayOsOrder && <DetailAction aria-label="Chi tiết giao dịch" aria-haspopup="dialog"
        onClick={() => setDetailsOrder(payOs.orderCode)} />}
    </div>}
    {paymentNotice && <p role={paymentNotice.error ? 'alert' : 'status'}>{paymentNotice.message}</p>}
    {appointmentPassed && <p role="status">Giờ hẹn dự kiến đã qua. Không thể tạo liên kết thanh toán PayOS.
      {admin && payOsBlocked && ' Hãy đối soát đơn hiện tại trước khi yêu cầu hẹn lại.'}
    </p>}
    {current.payment && !current.scheduledAt && workStarted && <p role="status">Đã ghi nhận thanh toán. Thời điểm bắt đầu công tác đã qua.</p>}
    {rescheduleRequested && !visit.schedule?.canReschedule && <p role="status">Chờ kỹ sư đề xuất lịch mới.</p>}
    {current.amountVnd > 0 && !current.paymentDeadlineAt && current.paymentDeadlineDate && <p>Hạn thanh toán đến hết ngày {calendarDate(current.paymentDeadlineDate)} (giờ Việt Nam).</p>}
    {deadlinePassed && <p role="status"><PaymentStatus status="EXPIRED" label="Đã hết hạn thanh toán." /> Cần yêu cầu kỹ sư hẹn lại với khách hàng.</p>}
    {awaitingPayment && linkExpired && !deadlinePassed && <p role="status"><PaymentStatus status="EXPIRED" label="Link PayOS đã hết hạn." /> Hạn thanh toán vẫn còn. Quản trị viên có thể đối soát trước khi tạo link mới.</p>}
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
  {canReviewReport && rejectionReason !== null && <ManagementDialog title={workStarted ? "Trả lại báo cáo" : "Từ chối báo giá"} closeLabel="Đóng hộp thoại"
    onClose={closeRejection} closeDisabled={busy} initialFocusRef={rejectionReasonRef}>
    <form className="management-form" aria-busy={busy} onSubmit={async event => {
      event.preventDefault()
      const reason = rejectionReason.trim()
      if (!reason || busy || awaitingRefresh) return
      if (await save('/site-visit/review', { decision: 'RETURN', reason })) setRejectionReason(null)
    }}>
      <label>{workStarted ? "Lý do trả lại" : "Lý do từ chối"}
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
