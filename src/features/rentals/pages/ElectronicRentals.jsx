import PaymentStatus from '../../payments/components/PaymentStatus'
import Icon from '../../../shared/components/Icon'
import { OpenGoogleMaps } from '../../../shared/components/GoogleMapLinkInput'
import RentalPdfPreview from '../components/RentalPdfPreview'
import { useEffect, useId, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import RentalPaymentLink, { rentalPaymentLabels, usePaymentRemaining } from '../../payments/components/RentalPaymentLink'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { companySettingsPath, rentalTermsEndpoint, termsSettingsPath } from '../constants/rentalContractSettings'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { PageHeader, SectionCard, StatusBadge } from '../../../shared/ui'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { ZoneExpansionLinks } from '../components/ZoneExpansionLinks.jsx'
import { RentalSupplementLinks } from '../components/RentalSupplementLinks.jsx'
import { RentalCropConversionLinks } from '../../crop-management/components/RentalCropConversionLinks.jsx'
import RentalRenewals from '../components/RentalRenewals'
import '../styles/electronic-rental.css'
import { loadPdf } from '../api/rentalDocuments.js'
import { root, path, actionButton, primaryButton, consent, labels } from '../constants/electronicRental.js'
import { EquipmentGroup } from '../components/ContractEquipmentGroup.jsx'
import { ContractProgress } from '../components/ContractProgress.jsx'
import { RentalRetrieval } from '../components/ContractRetrieval.jsx'
import { TenantDetails } from '../components/TenantDetails.jsx'

export { ElectronicRentalList } from '../components/ElectronicRentalList.jsx'

export default function ElectronicRentalDetailPage() {
  const { contractId, orderCode } = useParams()
  return <ElectronicRentalDetail key={contractId + ':' + (orderCode ?? '')} {...{ contractId, orderCode }} />
}

function ElectronicRentalDetail({ contractId, orderCode }) {
  const { state, hash, key } = useLocation()
  const { can } = useAuth()
  const endpoint = root + '/' + contractId
  const signatureDescriptionId = useId()
  const [confirmed, setConfirmed] = useState(false)
  const [dialog, setDialog] = useState(false)
  const [cancelOpen, setCancelOpen] = useState(false)
  const [cancelError, setCancelError] = useState('')
  const [cancelReason, setCancelReason] = useState('')
  const [contactOutcome, setContactOutcome] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [preview, setPreview] = useState(null)
  const query = useApiQuery(endpoint, signal => api.request(endpoint, { signal }), true, 5000)
  const pay = useApiQuery(endpoint + '/payments', signal => api.request(endpoint + '/payments', { signal }), Boolean(query.data), 5000)
  const row = query.data
  const tenant = useApiQuery(endpoint + '/tenant', signal => api.request(endpoint + '/tenant', { signal }), Boolean(row?.requestId))
  const configuration = useApiQuery(rentalTermsEndpoint, signal => api.request(rentalTermsEndpoint, { signal }),
    Boolean(row?.admin && !row.document))
  const versions = useApiQuery(endpoint + '/document-history', signal => api.request(endpoint + '/document-history', { signal }), Boolean(row?.admin))
  const acceptancePath = row?.jobId ? '/api/installation-acceptances/' + row.jobId : null
  const acceptance = useApiQuery(acceptancePath + ':' + row?.acceptanceId,
    signal => api.request(acceptancePath, { signal, query: { roundId: row.acceptanceId } }),
    Boolean(acceptancePath && row?.acceptanceId && row?.admin && row?.cancellation))
  const sectionReady = Boolean(row && (hash === '#tong-quan-hop-dong' || (hash === '#thong-tin-ben-thue' && row.requestId)))
  useEffect(() => {
    if (!sectionReady) return
    const frame = requestAnimationFrame(() => {
      const section = document.getElementById(hash.slice(1))
      section?.focus({ preventScroll: true })
      section?.scrollIntoView({ block: 'start' })
    })
    return () => cancelAnimationFrame(frame)
  }, [hash, key, sectionReady])

  async function run(action, body) {
    setBusy(true); setError(''); setCancelError('')
    try {
      await api.request(endpoint + action, { method: 'POST', body, retry: false,
        ...(action === '/confirm' && { toastMessage: 'Đã ký hợp đồng thành công.' }),
      })
      tenant.reload(); versions.reload(); setDialog(false); setCancelOpen(false)
    } catch (err) {
      if (action === '/cancel') setCancelError(err.message)
      else setError(err.message)
    } finally {
      query.reload(); pay.reload(); setBusy(false)
    }
  }
  async function file(action, name, reportError = setError) {
    setError('')
    if (!name) {
      const viewer = window.open('about:blank', '_blank')
      if (!viewer) { setPreview(action); return }
      viewer.opener = null
      viewer.document.title = 'Đang mở hợp đồng PDF'
      viewer.document.body.textContent = 'Đang tải nội dung hợp đồng PDF…'
      try {
        const blob = await api.request(endpoint + action, { responseType: 'blob' })
        if (!(blob instanceof Blob) || blob.size === 0) throw new Error('Tệp PDF không có nội dung.')
        const objectUrl = URL.createObjectURL(blob)
        viewer.location.replace(objectUrl)
        window.setTimeout(() => URL.revokeObjectURL(objectUrl), 600000)
      } catch (err) {
        if (!viewer.closed) {
          viewer.document.title = 'Không thể mở hợp đồng PDF'
          viewer.document.body.textContent = 'Không thể mở PDF. Hãy đóng tab này và thử lại.'
        }
        reportError(err.message)
      }
      return
    }
    try {
      const url = URL.createObjectURL(await api.request(endpoint + action, { responseType: 'blob' }))
      const link = document.createElement('a')
      link.href = url
      link.download = name
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (err) { reportError(err.message) }
  }
  const latest = pay.data?.[0]
  const current = orderCode ? pay.data?.find(x => String(x.orderCode) === orderCode) : latest
  const historical = Boolean(orderCode && String(latest?.orderCode) !== orderCode)
  const cancelled = row?.status === 'CANCELLED_AWAITING_RETRIEVAL'
  const stage = historical ? current?.status : row?.paymentStage ?? current?.status
  const expiresAt = !cancelled && !row?.balanceVerifiedAt && row?.balanceVnd > 0 &&
    !historical && stage === 'PENDING' && current?.status === 'PENDING' ? current.actualLinkExpiresAt : null
  const remaining = usePaymentRemaining(expiresAt, query.reload)
  const canIssue = row?.admin && row.canCheckout && !cancelled && !historical && !pay.loading && !pay.error &&
    !row.balanceVerifiedAt && ['LINK_CREATION_FAILED', 'FAILED', 'EXPIRED'].includes(stage)
  const pdfPath = row?.document && '/documents/' + row.document.version
  function closeSignatureDialog() {
    if (!busy) setDialog(false)
  }
  return <div className="app-ui electronic-rental-detail" data-ui>
    <PageHeader title={orderCode ? 'Chi tiết thanh toán tiền thuê' : 'Chi tiết hợp đồng HĐ-' + contractId}
      breadcrumbs={[orderCode ? { to: state?.paymentList ?? '/app/payments', label: 'Quản lý thanh toán' }
        : { to: '/app/rental-contracts', label: 'Hợp đồng thuê' }]}
      actions={orderCode && <Link to={path + '/' + contractId}>Xem hợp đồng HĐ-{contractId}</Link>} />
    <ApiState vietnamese {...query} />
    {error && <p role="alert">{error}</p>}
    {row && <>
      <SectionCard id="tong-quan-hop-dong" tabIndex={-1} title={row.snapshot.farmName}
        actions={<><StatusBadge status={row.status} label={labels[row.status]} />
        {!orderCode && row.requestId && can(P.INSTALLATIONS_VIEW) && <Link className={actionButton}
          to={'/app/installation-requests/' + row.requestId}>
          Chuyển đến yêu cầu lắp đặt <Icon name="arrowRight" size={16} />
        </Link>}</>}>
        <dl className="contract-facts">
          <div><dt>Mã hợp đồng</dt><dd>HĐ-{row.id}</dd></div>
          <div><dt>Vị trí nông trại</dt><dd>{/^https:\/\/(?:maps\.app\.goo\.gl\/|(?:www\.)?google\.com\/maps\/|maps\.google\.com\/)/i.test(row.snapshot.address)
            ? <OpenGoogleMaps href={row.snapshot.address} /> : row.snapshot.address || '—'}</dd></div>
          <div><dt>Khách hàng</dt><dd>{row.snapshot.customerName}</dd></div>
          {row.snapshot.email && <div><dt>Email</dt><dd>{row.snapshot.email}</dd></div>}
          {row.document && <div><dt>Ngày phát hành</dt><dd>{displayVietnameseTime(row.document.publishedAt)}</dd></div>}
          {row.document?.acceptedAt && <div><dt>Ngày ký hợp đồng điện tử</dt><dd>{displayVietnameseTime(row.document.acceptedAt)}</dd></div>}
        </dl>
        <ContractProgress row={row} />
        {!orderCode && row.status === 'ACTIVE' && can(P.INCIDENTS_CREATE) &&
          <Link to={'/app/device-incidents/new?electronicRentalId=' + row.id}>Báo sự cố thiết bị thuê</Link>}
      </SectionCard>
      <SectionCard title="Thời hạn thuê theo khu vực"
        actions={!row.sampleBasis && row.status === 'ACTIVATION_REQUIRED' &&
          <button className={primaryButton} type="button" disabled={busy} onClick={() => run('/activate')}>Thử kích hoạt lại</button>}>
        {row.activatedAt ? <dl className="contract-facts">
          <div><dt>Ngày kích hoạt hợp đồng</dt><dd>{displayVietnameseTime(row.activatedAt)}</dd></div>
          <div><dt>Hết hạn toàn nông trại</dt><dd>{row.farmEndsAt ? displayVietnameseTime(row.farmEndsAt) : '—'}</dd></div>
          <div><dt>Bảo hành đến</dt><dd>{row.warrantyEndsAt ? displayVietnameseTime(row.warrantyEndsAt) : '—'}</dd></div>
        </dl> : cancelled ? <p>Hợp đồng đã hủy trước khi kích hoạt.</p> : <>
          <p>Kỳ thuê bắt đầu khi hợp đồng được kích hoạt và kết thúc khi khu vực cuối cùng hết hạn.</p>
          {row.sampleBasis && row.status === 'ACTIVATION_REQUIRED' && <p className="contract-notice" role="status">
            <strong>Chưa thể kích hoạt.</strong> Biên bản nghiệm thu sử dụng dữ liệu mẫu. Cần kết quả kiểm thử thực tế trong báo cáo được nghiệm thu.
          </p>}
        </>}
        <ul className="contract-rows contract-terms">{row.snapshot.zones.map(zone => {
          const period = row.activatedAt && row.zonePeriods?.find(item => item.surveyZoneId === zone.surveyZoneId)
          const pending = cancelled || row.activatedAt ? '—' : 'Chờ kích hoạt'
          return <li key={zone.surveyZoneId}>
            <strong>{zone.name}</strong>
            <div><small>Thời hạn ban đầu</small>{zone.rentalMonths != null ? zone.rentalMonths + ' tháng' : '—'}</div>
            <div><small>Ngày bắt đầu</small>{period?.startsAt ? displayVietnameseTime(period.startsAt) : pending}</div>
            <div><small>Ngày hết hạn</small>{period?.endsAt ? displayVietnameseTime(period.endsAt) : pending}</div>
          </li>
        })}</ul>
      </SectionCard>
      {(row.acceptanceId || current || row.canCancel) && <SectionCard className="contract-payment" title="Thanh toán đợt 2 · Tiền thuê còn lại"
        actions={stage && !cancelled && <PaymentStatus status={stage} label={rentalPaymentLabels[stage] ?? stage} />}>
        <ApiState vietnamese {...pay} />
        {historical && !current && !pay.loading && <p role="alert">Không tìm thấy giao dịch được chọn.</p>}
        {!cancelled && !row.sampleBasis && row.balanceVnd === 0 && <p role="status">{row.activatedAt ? 'Hợp đồng đã kích hoạt.' :
          'Số dư 0 ₫. Hệ thống đang xử lý kích hoạt.'}</p>}
        {current && <dl className="contract-facts contract-transaction">
          <div><dt>Số tiền giao dịch</dt><dd>{formatVnd(current.amountVnd)}</dd></div>
          <div><dt>Mã giao dịch</dt><dd>#{current.orderCode}</dd></div>
          {current.paidAt && <div><dt>Thời điểm thanh toán</dt><dd>{displayVietnameseTime(current.paidAt)}</dd></div>}
        </dl>}
        {!cancelled && row.balanceVerifiedAt && <p className="contract-paid" role="status"><Icon name="check" size={18} />
          {historical || !current ? 'Đã ghi nhận ' + formatVnd(row.balanceVnd) + ' cho hợp đồng.' : 'Đã ghi nhận thanh toán.'} Bạn không cần thanh toán lại.</p>}
        {row.sampleBasis && row.status !== 'ACTIVATION_REQUIRED' && <p className="contract-notice" role="status"><strong>Nghiệm thu bằng dữ liệu mẫu.</strong>{' '}
          {!row.balanceVerifiedAt && 'PayOS thu tiền thật. '}Cần kết quả kiểm thử thực tế để kích hoạt dịch vụ.</p>}
        {!cancelled && !row.admin && ['EXPIRED', 'LINK_CREATION_FAILED', 'RECONCILIATION_REQUIRED'].includes(stage) &&
          <p>Vui lòng liên hệ quản trị viên để được hỗ trợ thanh toán.</p>}
        {expiresAt && current.checkoutUrl && <RentalPaymentLink link={{ ...current, expiresAt }} remaining={remaining} />}
        {remaining === 0 && <p role="status">Đã đến hạn. Đang tải trạng thái thanh toán mới nhất.</p>}
        <div className="app-ui-actions">
          {!cancelled && current && ['PENDING', 'CREATING', 'RECONCILIATION_REQUIRED'].includes(current.status) &&
            <button className={actionButton} type="button" disabled={busy}
              onClick={() => run('/payments/' + current.orderCode + '/reconcile')}>Kiểm tra thanh toán với PayOS</button>}
          {canIssue && <button className={primaryButton} type="button" disabled={busy} onClick={() => run('/checkout')}>
            Cấp lại liên kết thanh toán</button>}
          {row.admin && row.canCancel && !historical && <button className={actionButton + ' app-ui-button--danger'} type="button" disabled={busy}
            onClick={() => { setCancelError(''); setCancelReason(''); setContactOutcome(''); setCancelOpen(true) }}>Hủy hợp đồng</button>}
        </div>
        {(pay.data?.length > 1 || (!current && pay.data?.length > 0)) && <details className="contract-history">
          <summary>Lịch sử giao dịch</summary>
          <ul className="contract-rows">{pay.data.map(payment => <li key={payment.orderCode}>
            <span>#{payment.orderCode}</span><strong>{formatVnd(payment.amountVnd)}</strong>
            <span>{payment.paidAt ? displayVietnameseTime(payment.paidAt) : payment.actualLinkExpiresAt && payment.status !== 'SUCCEEDED' ? 'Hạn liên kết ' + displayVietnameseTime(payment.actualLinkExpiresAt) : '—'}</span>
            <PaymentStatus status={payment.status} label={rentalPaymentLabels[payment.status] ?? 'Không xác định'} /></li>)}</ul>
        </details>}
      </SectionCard>}
      {cancelled && <RentalRetrieval row={row} acceptance={acceptance.data} />}
      {row.requestId && <SectionCard id="thong-tin-ben-thue" tabIndex={-1} title="Bên B · Bên thuê dịch vụ">
        <ApiState vietnamese {...tenant} />
        {tenant.data?.details && <TenantDetails key={contractId + ':' + tenant.data.revision + ':' + tenant.data.status}
          profile={tenant.data} admin={row.admin} locked={Boolean(row.document)}
          openDocument={pdfPath ? () => file(pdfPath) : null} {...{ run, busy }} />}
      </SectionCard>}
      {row.admin && versions.data?.length > 0 && <SectionCard title="Lịch sử hợp đồng">
        <ul className="contract-rows">{versions.data.map(version => <li key={version.version}>
          <strong>Phiên bản {version.version}</strong>
          <span>Phát hành {displayVietnameseTime(version.publishedAt)}</span>
          <span>{version.revokedAt ? 'Đã thu hồi ' + displayVietnameseTime(version.revokedAt) + ' · ' + version.reason :
            version.acceptedAt ? 'Đã ký ' + displayVietnameseTime(version.acceptedAt) : 'Chờ ký'}</span>
          <button className={actionButton} type="button" onClick={() => file('/documents/' + version.version)}><Icon name="report" size={16} />Xem PDF</button>
        </li>)}</ul>
        {row.document && !row.document.acceptedAt && <form className="management-form" onSubmit={event => {
          event.preventDefault()
          run('/revoke', { version: row.document.version, reason: new FormData(event.currentTarget).get('reason') })
        }}>
          <label>Lý do thu hồi<textarea name="reason" required maxLength={1000} /></label>
          <button type="submit" disabled={busy}>Thu hồi PDF chưa ký</button>
        </form>}
      </SectionCard>}
      <SectionCard title="Giá trị hợp đồng" actions={row.acceptanceId && row.jobId &&
        <Link className={actionButton} to={'/app/installation-jobs/' + row.jobId + '/acceptance?round=' + row.acceptanceId}>Xem biên bản nghiệm thu</Link>}>
        <dl className="rental-finance">
          {row.cropFlexVnd > 0 && <div><dt>Tổng tiền thuê thiết bị</dt><dd>{formatVnd(row.rentalVnd)}</dd></div>}
          {row.cropFlexVnd > 0 && <div><dt>Phí CropFlex</dt><dd>{formatVnd(row.cropFlexVnd)}</dd></div>}
          <div className="rental-finance-total"><dt>Tổng giá trị hợp đồng</dt><dd>{formatVnd(row.rentalVnd + row.cropFlexVnd)}</dd></div>
          <div><dt>Đã thanh toán cọc</dt><dd>{formatVnd(row.depositVnd)}</dd></div>
          {row.balanceVerifiedAt && <div><dt>Đã thanh toán đợt 2</dt><dd>{formatVnd(row.balanceVnd)}</dd></div>}
          {row.cropFlexVnd > 0 && <div><dt>Đã thanh toán CropFlex</dt><dd>{formatVnd(row.cropFlexVnd)}</dd></div>}
          <div className="rental-finance-total"><dt>{cancelled ? 'Tiền thuê chưa thanh toán khi hủy' : 'Tiền thuê còn lại'}</dt><dd>{formatVnd(row.balanceVerifiedAt ? 0 : row.balanceVnd)}</dd></div>
        </dl>
        {!cancelled && !row.acceptanceId && !row.balanceVerifiedAt && row.balanceVnd > 0 && <p>Thanh toán tiền thuê còn lại sau khi nghiệm thu lắp đặt.</p>}
        {row.document?.acceptedAt && !row.activatedAt && !row.acceptanceId &&
          <p>{row.jobId ? 'Đã xác nhận hợp đồng · Đang chờ hoàn tất lắp đặt' : 'Đã xác nhận hợp đồng · Đang chờ phân công kỹ thuật viên'}</p>}
      </SectionCard>
      <SectionCard title="Danh sách thiết bị">
        {row.snapshot.farmEquipment && <EquipmentGroup title="Thiết bị dùng chung cấp nông trại" group={row.snapshot.farmEquipment}
          status={labels[row.status]} admin={row.admin}
          period={row.activatedAt && row.farmEndsAt ? { startsAt: row.activatedAt, endsAt: row.farmEndsAt } : null} />}
        {row.snapshot.zones.map(zone => {
          const survey = row.snapshot.surveyZones.find(x => x.key === zone.sourceZoneKey)
          const period = row.zonePeriods?.find(x => x.surveyZoneId === zone.surveyZoneId)
          const status = period ? (Date.parse(period.endsAt) <= Date.now() ? 'Đã hết kỳ thuê' : 'Đang thuê') : labels[row.status]
          return <EquipmentGroup key={zone.surveyZoneId} title={zone.name} group={zone} {...{ survey, period, status }} admin={row.admin} />
        })}
      </SectionCard>
      {row.admin && (row.activatedAt || row.cancellation) && <div className="rental-document-actions">
        <Link className={actionButton} to={'/app/rental-retrievals?rental=' + contractId}>Xem phạm vi thu hồi</Link>
      </div>}
      {row.activatedAt && <><RentalRenewals endpoint={endpoint} file={file} reloadContract={query.reload} />
        <RentalCropConversionLinks contractId={row.id} /><RentalSupplementLinks contractId={row.id} /><ZoneExpansionLinks contractId={row.id} /></>}
      <SectionCard title="Tài liệu hợp đồng">
        {pdfPath ? <>
          <p>Hợp đồng thuê thiết bị IoT.pdf · HĐ-{contractId} · Tài liệu phiên bản {row.document.version} · Điều khoản phiên bản {row.document.termsVersionId}</p>
          <p>{row.document.acceptedAt ? 'FarmOwner đã ký hợp đồng điện tử.' : 'Đã phát hành PDF · Chờ FarmOwner ký.'}</p>
          <p>Thông tin Bên A và điều khoản áp dụng được lưu trong PDF đã phát hành.</p>
          <div className="rental-document-actions">
            <button className={actionButton} type="button" onClick={() => file(pdfPath)}><Icon name="eye" size={16} /> Xem hợp đồng</button>
            <button className={actionButton} type="button" onClick={() => file(pdfPath, 'hop-dong-' + contractId + '.pdf')}><Icon name="download" size={16} /> Tải PDF</button>
          </div>
          {row.document.acceptedAt && <p>Đã ký hợp đồng lúc {displayVietnameseTime(row.document.acceptedAt)} · <button type="button" onClick={() => file(pdfPath + '?confirmation=true')}>Xem xác nhận điện tử</button></p>}
          {row.activatedAt && !tenant.data?.revision && <button type="button" onClick={() => file('/activation-document')}>Xem xác nhận kích hoạt</button>}
        </> : row.admin ? <>
          <p>Chưa phát hành PDF · Chưa xác nhận hợp đồng.</p>
          <ApiState vietnamese {...configuration} />
          {!configuration.loading && !configuration.error && (configuration.data ? <>
            <p>Điều khoản đang áp dụng · Phiên bản #{configuration.data.id}</p>
            <details className="rental-equipment-group">
              <summary>Bên A · Bên cung cấp dịch vụ</summary>
              <dl className="farm-detail-grid">
                <div><dt>Tên doanh nghiệp</dt><dd>{configuration.data.company}</dd></div>
                <div><dt>Địa chỉ</dt><dd>{configuration.data.address}</dd></div>
                <div><dt>Mã số thuế</dt><dd>{configuration.data.taxId || '—'}</dd></div>
                <div><dt>Người đại diện</dt><dd>{configuration.data.representative}</dd></div>
                <div><dt>Liên hệ</dt><dd>{configuration.data.contact}</dd></div>
              </dl>
            </details>
          </> : <p>Hệ thống chưa có phiên bản chứa tên doanh nghiệp, địa chỉ, mã số thuế, người đại diện, thông tin liên hệ và điều khoản hợp đồng.</p>)}
          <div className="rental-document-actions">
            <Link className={actionButton} to={companySettingsPath}>Cấu hình doanh nghiệp</Link>
            <Link className={actionButton} to={termsSettingsPath}>Cấu hình điều khoản</Link>
          </div>
          {!row.requestId && <p>Cần xác nhận hồ sơ đã thanh toán và liên kết chủ trang trại.</p>}
          {row.requestId && !tenant.loading && !tenant.error && tenant.data?.status !== 'APPROVED' &&
            <p>Cần duyệt thông tin bên thuê trước khi phát hành.</p>}
          {row.termsReviewRequired && <p role="status">
            Cần rà soát và lưu điều khoản hợp lệ trước khi phát hành hợp đồng mới.
            {' '}<Link to={termsSettingsPath}>Mở cấu hình điều khoản</Link>
          </p>}
          {row.canPublish && <p>Có thể phát hành bản PDF để khách hàng xác nhận.</p>}
          {row.canPublish && <button className={primaryButton} type="button" disabled={busy} onClick={() => run('/publish')}>Phát hành hợp đồng</button>}
        </> : <p>Hợp đồng đang chờ phát hành.</p>}
        {row.canConfirm && <div className="management-form">
          <label className="rental-consent"><input type="checkbox" checked={confirmed} onChange={e => setConfirmed(e.target.checked)} /><span>{consent}</span></label>
          <button className={primaryButton} type="button" disabled={!confirmed || busy} onClick={() => setDialog(true)}>Xác nhận ký hợp đồng</button>
        </div>}
      </SectionCard>
    </>}
    {preview && <RentalPdfPreview key={endpoint + preview} url={endpoint + preview} load={loadPdf}
      download={reportError => file(preview, 'hop-dong-' + contractId + '.pdf', reportError)} onClose={() => setPreview(null)} />}
    {cancelOpen && row?.admin && <ManagementDialog title="Hủy hợp đồng" closeLabel="Đóng hộp thoại" closeDisabled={busy}
      onClose={() => { if (!busy) setCancelOpen(false) }}>
      <form className="management-form" onSubmit={event => {
        event.preventDefault()
        const reason = cancelReason.trim()
        if (!reason || !['DECLINED', 'UNREACHABLE'].includes(contactOutcome)) {
          setCancelError('Chọn kết quả liên hệ và nhập lý do hủy.')
          return
        }
        if (row.canCancel && !busy) void run('/cancel', { contactOutcome, reason })
      }}>
        <div className="rental-cancellation-context">
          <strong>HĐ-{row.id} · {row.snapshot.customerName} · {row.snapshot.farmName}</strong>
          <p>Tiền thuê chưa thanh toán <strong>{formatVnd(row.balanceVnd)}</strong> · <PaymentStatus status={stage} label={rentalPaymentLabels[stage] ?? stage} /></p>
          <p>Hệ thống sẽ đối soát PayOS trước khi hủy. Thiết bị tại nông trại chuyển sang chờ thu hồi. Chính sách tài chính áp dụng theo bản hợp đồng đã ký.</p>
        </div>
        {cancelError && <p role="alert">{cancelError}</p>}
        <label>Kết quả liên hệ<select name="contactOutcome" required value={contactOutcome} onChange={event => setContactOutcome(event.target.value)}>
          <option value="" disabled>Chọn kết quả</option>
          <option value="DECLINED">Khách không còn nhu cầu thanh toán</option>
          <option value="UNREACHABLE">Không liên hệ được khách</option>
        </select></label>
        <label>Lý do hủy<textarea name="reason" required maxLength={1000} value={cancelReason} onChange={event => setCancelReason(event.target.value)} /></label>
        <div className="app-ui-actions">
          <button className={actionButton} type="button" disabled={busy} onClick={() => setCancelOpen(false)}>Quay lại</button>
          <button className={actionButton + ' app-ui-button--danger'} disabled={busy || !row.canCancel}>Xác nhận hủy</button>
        </div>
      </form>
    </ManagementDialog>}
    {dialog && row?.canConfirm && <ManagementDialog className="rental-signature-dialog" title={<>
      <span className="rental-signature-dialog__icon" aria-hidden="true">
        <Icon name="report" size={34} />
        <Icon name="check" size={18} className="rental-signature-dialog__check" />
      </span>
      <span>Xác nhận ký hợp đồng</span>
    </>} aria-describedby={signatureDescriptionId} closeLabel="Đóng" closeIcon={<Icon name="close" size={24} />}
      onClose={closeSignatureDialog} closeDisabled={busy}>
      <p id={signatureDescriptionId}>Bạn đồng ý với phiên bản {row.document.version} của hợp đồng <strong>HĐ-{contractId}</strong>?</p>
      {error && <p role="alert">{error}</p>}
      <footer>
        <button className={actionButton} type="button" disabled={busy} onClick={closeSignatureDialog}>Hủy</button>
        <button className={primaryButton} type="button" disabled={busy || !confirmed} onClick={() => run('/confirm', {
          version: row.document.version, sha256: row.document.sha256, agreed: confirmed,
        })}>
          <Icon name="edit" size={20} />
          {busy ? 'Đang xác nhận…' : 'Đồng ý và xác nhận'}
        </button>
      </footer>
    </ManagementDialog>}
  </div>
}
