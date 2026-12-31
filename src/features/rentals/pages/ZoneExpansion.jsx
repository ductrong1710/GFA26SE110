import { useRequestBreadcrumbs } from '../../../shared/hooks/useRequestBreadcrumbs'
import PaymentStatus from '../../payments/components/PaymentStatus'
import { useState } from 'react'
import { farmCrumb, farmListCrumb } from '../../farms/utils/farmNavigation'
import { Link, useLocation, useParams } from 'react-router-dom'
import { QRCode } from 'antd'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import ApiState from '../../../shared/components/ApiState'
import RentalExceptionPanel from '../components/RentalExceptionPanel'
import { PageHeader, SectionCard, StatusBadge } from '../../../shared/ui'
import { formatVnd } from '../../../shared/utils/display'
import { paymentStatusLabels } from '../../payments/constants/paymentStatus.js'
import { endpoint, statusLabels, date, term } from '../utils/zoneExpansion.js'
import { Quote } from '../components/ZoneExpansionQuote.jsx'

export { zoneExpansionPath } from '../utils/zoneExpansion.js'
export { useConsultationExpansion } from '../hooks/useConsultationExpansion.js'
export { ZoneExpansionLinks } from '../components/ZoneExpansionLinks.jsx'
export { ZoneExpansionFarmAction } from '../components/ZoneExpansionFarmAction.jsx'

function expansionParents(row, state, can) {
  if (state?.farmSearch != null && can(PERMISSIONS.FARMS_VIEW)) {
    const params = new URLSearchParams(state.farmSearch)
    return [farmListCrumb(params), ...(row?.farmId ? [farmCrumb(row.farmId, row.farmName, params)] : [])]
  }
  if (can(PERMISSIONS.CONSULTATIONS_VIEW) && (state?.fromConsultation || !can(PERMISSIONS.RENTALS_VIEW))) {
    const parents = [{ to: '/app/consultations', label: 'Tư vấn' }]
    if (row?.consultationId) parents.push({ to: '/app/consultations/' + row.consultationId, label: 'Yêu cầu #' + row.consultationId })
    return parents
  }
  if (can(PERMISSIONS.RENTALS_VIEW)) {
    const parents = [{ to: '/app/rental-contracts', label: 'Hợp đồng thuê' }]
    if (row?.contractId) parents.push({ to: '/app/rental-contracts/electronic/' + row.contractId, label: 'HĐ-' + row.contractId })
    return parents
  }
  if (can(PERMISSIONS.INSTALLATIONS_VIEW)) return [{ to: '/app/installation-requests', label: 'Yêu cầu lắp đặt' }]
  return [{ to: '/app/dashboard', label: 'Tổng quan' }]
}

export default function ZoneExpansionPage() {
  const { id } = useParams()
  const { state } = useLocation()
  const parents = useRequestBreadcrumbs()
  const { can } = useAuth()
  const admin = can(PERMISSIONS.INSTALLATIONS_REVIEW)
  const path = endpoint + '/' + id
  const result = useApiQuery(path, signal => api.request(path, { signal }), true, 5000)
  const row = result.data
  const payments = useApiQuery(path + '/payments', signal => api.request(path + '/payments', { signal }),
    Boolean(row && (row.isOwner || admin) && row.final), 5000)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const current = payments.data?.[0]
  const problem = ['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED', 'EXPIRED', 'SUCCEEDED'].includes(current?.status)
  const finalNeedsReview = row?.final?.termsReviewRequired
  const finalCurrent = row?.final && !row.final.snapshot?.cropFlex && !finalNeedsReview && Date.parse(row.final.expiresAt) > Date.now()
  async function act(suffix, body) {
    setBusy(true)
    setError('')
    try { await api.request(path + suffix, { method: 'POST', body }); result.reload(); payments.reload() }
    catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  async function download(version) {
    setError('')
    try {
      const blob = await api.request(path + '/appendices/' + version, { responseType: 'blob' })
      const url = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = url
      link.download = 'phu-luc-zone-' + id + '.pdf'
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (err) { setError(err.message) }
  }
  return <main className="app-ui">
    <PageHeader title={'Thuê cho khu vực mới #' + id} breadcrumbs={parents.length > 1 ? parents : expansionParents(row, state, can)} />
    <ApiState vietnamese {...result} />
    {error && <p role="alert">{error}</p>}
    {row && <>
      <SectionCard title={row.farmName + ' · ' + row.zoneName} actions={<StatusBadge status={row.status} label={statusLabels[row.status]} />}>
        <p>{row.farmAddress} · {can(PERMISSIONS.RENTALS_VIEW)
          ? <Link to={'/app/rental-contracts/electronic/' + row.contractId}>Hợp đồng chính HĐ-{row.contractId}</Link>
          : 'Hợp đồng chính HĐ-' + row.contractId}</p>
        <p>{row.crop} · {row.areaHa?.toLocaleString('vi-VN')} ha · {term(row.months, row.days)}</p>
        {row.note && <p>{row.note}</p>}
        <ul>
          {can(PERMISSIONS.CONSULTATIONS_VIEW) && <li><Link to={'/app/consultations/' + row.consultationId}>Hồ sơ tư vấn</Link></li>}
          {admin && row.requestId && <li><Link to={'/app/installation-requests/' + row.requestId}>Yêu cầu lắp đặt</Link></li>}
          {row.jobId && can(PERMISSIONS.INSTALLATION_ACCEPTANCE_VIEW) && <li><Link to={'/app/installation-jobs/' + row.jobId + '/acceptance'}>Nghiệm thu lắp đặt</Link></li>}
        </ul>
      </SectionCard>
      {admin && ['Exception', 'Paid', 'ContractExpired'].includes(row.status) &&
        <RentalExceptionPanel path={path} status={row.status} busy={busy} onAction={act} />}
      {row.estimate && <Quote key={'e' + row.estimate.version} quote={row.estimate} allowDecision={row.isOwner && row.status === 'EstimatedQuote'} busy={busy} action={act} />}
      {admin && row.status === 'QuoteClosed' && <button className="app-ui-button" type="button" disabled={busy} onClick={() => act('/estimate')}>Kiểm tra tồn kho và lập lại báo giá</button>}
      {row.isOwner && ['FinalQuote', 'AwaitingPayment'].includes(row.status) && !finalCurrent && !problem &&
        <div>
          {finalNeedsReview && <p role="status">Điều khoản đã thay đổi. Tính lại báo giá và kiểm tra điều khoản trước khi xác nhận.</p>}
          <button className="app-ui-button" type="button" disabled={busy || payments.loading || Boolean(payments.error)}
            onClick={() => act('/final-quote')}>Tính báo giá chính thức</button>
        </div>}
      {row.final && <Quote key={'f' + row.final.version} quote={row.final} final allowDecision={row.isOwner && row.status === 'FinalQuote' && finalCurrent} busy={busy} action={act} download={download} />}
      {row.isOwner && row.status === 'AwaitingPayment' && finalCurrent && !problem && !payments.loading && !payments.error &&
        <button className="app-ui-button app-ui-button--primary" type="button" disabled={busy} onClick={() => act('/checkout')}>Thanh toán tiền thuê</button>}
      <ApiState vietnamese {...payments} />
      {current && <SectionCard title="Thanh toán PayOS">
        <p>Giao dịch #{current.orderCode} · {formatVnd(current.amountVnd)} · <PaymentStatus status={current.status} label={paymentStatusLabels[current.status] ?? 'Không xác định'} /></p>
        {row.isOwner && current.status === 'PENDING' && Date.parse(current.expiresAt) > Date.now() && <>
          <p>Liên kết thanh toán hết hạn {date(current.expiresAt)}</p>
          {current.qrCode && <QRCode value={current.qrCode} />}
          {current.checkoutUrl && <a target="_blank" rel="noreferrer" href={current.checkoutUrl}>Mở trang thanh toán PayOS</a>}
        </>}
        {current.status !== 'SUCCEEDED' && <button className="app-ui-button" type="button" disabled={busy} onClick={() => act('/payments/' + current.orderCode + '/reconcile')}>Kiểm tra trạng thái thanh toán</button>}
      </SectionCard>}
    </>}
  </main>
}
