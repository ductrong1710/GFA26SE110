import Icon from '../../components/Icon'
import RentalPdfPreview from './RentalPdfPreview'
import { useEffect, useId, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import RentalPaymentLink, { rentalPaymentLabels, usePaymentRemaining } from '../../components/app/RentalPaymentLink'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import { companySettingsPath, rentalTermsEndpoint, termsSettingsPath } from '../../config/rentalContractSettings'
import ApiState from '../../components/app/ApiState'
import ManagementDialog from '../../components/app/ManagementDialog'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayVietnameseTime, formatVnd } from '../../utils/display'

import { ZoneExpansionLinks } from './ZoneExpansion'
import { RentalSupplementLinks } from './RentalSupplements'
import { RentalCropConversionLinks } from './CropConversions'
import RentalRenewals, { zoneRenewalStatus } from './RentalRenewals'
import '../../styles/electronic-rental.css'

const loadPdf = (url, signal) => api.request(url, { signal, responseType: 'blob' })

const root = '/api/electronic-rentals'
const path = '/app/rental-contracts/electronic'
const actionButton = 'app-ui-button'
const primaryButton = actionButton + ' app-ui-button--primary'
const consent = 'Tôi xác nhận đã đọc, hiểu và đồng ý với toàn bộ nội dung và các điều khoản của hợp đồng thuê thiết bị.'
const labels = {
  WAITING_TENANT: 'Cần bổ sung thông tin bên thuê', WAITING_TENANT_REVIEW: 'Chờ duyệt thông tin', TENANT_RETURNED: 'Cần chỉnh sửa thông tin',
  WAITING_DOCUMENT: 'Chờ phát hành hợp đồng', WAITING_SIGNATURE: 'Chờ xác nhận hợp đồng',
  WAITING_INSTALLATION: 'Chờ lắp đặt', INSTALLING: 'Đang triển khai', WAITING_ACCEPTANCE: 'Chờ nghiệm thu',
  ACCEPTANCE_DISPUTED: 'Chờ xử lý phản ánh nghiệm thu', WAITING_BALANCE: 'Chờ thanh toán tiền thuê còn lại',
  ACTIVATION_REQUIRED: 'Cần xử lý kích hoạt', ACTIVE: 'Đang hiệu lực', EXPIRED: 'Hết hạn',
  CANCELLED_AWAITING_RETRIEVAL: 'Đã hủy',
}
const termsFields = {
  company: 'Tên doanh nghiệp', address: 'Địa chỉ', taxId: 'Mã số thuế',
  representative: 'Người đại diện', contact: 'Thông tin liên hệ', terms: 'Điều khoản hợp đồng đã được phê duyệt',
}

const rentalDate = new Intl.DateTimeFormat('vi-VN', { dateStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh' })
const dateOnly = value => value ? rentalDate.format(new Date(value)) : '—'

function EquipmentGroup({ title, group, survey, period, status, admin }) {
  const count = group.devices.reduce((total, { snapshot }) => total + snapshot.quantity, 0)
  return <details className="rental-equipment-group">
    <summary>
      <strong>{title}</strong>
      <span>{[survey?.crop, survey?.declaredAreaHa != null && survey.declaredAreaHa + ' ha', count + ' thiết bị'].filter(Boolean).join(' · ')}</span>
      <span>{status} · {group.rentalMonths} tháng · {formatVnd(group.rentalTotalVnd)}</span>
      {period && <span>{dateOnly(period.startsAt)} – {dateOnly(period.endsAt)}</span>}
    </summary>
    <DataTable vietnamese caption={'Thiết bị · ' + title}
      rows={group.devices.map(({ snapshot, termTotalVnd }, index) => ({ ...snapshot, termTotalVnd, id: index }))}
      columns={[
        { key: 'productName', header: 'Thiết bị', render: (value, device) => value || device.sku || '—' },
        ...(group.devices.some(({ snapshot }) => ['UAV', 'UAV_GATEWAY'].includes(snapshot.deploymentRole)) ? [{
          key: 'deploymentRole', header: 'Vai trò', render: role => ({ UAV: 'UAV', UAV_GATEWAY: 'Bộ thu trên thiết bị bay' })[role] ?? '—',
        }] : []),
        ...(admin ? [{ key: 'sku', header: 'SKU' }] : []),
        { key: 'quantity', header: 'Số lượng', align: 'end' },
        { key: 'monthlyRentVnd', header: 'Đơn giá/tháng', align: 'end', render: formatVnd },
        { key: 'months', header: 'Thời hạn', render: () => group.rentalMonths + ' tháng' },
        { key: 'termTotalVnd', header: 'Thành tiền', align: 'end', render: value => value == null ? '—' : formatVnd(value) },
        { key: 'status', header: 'Trạng thái', render: () => status },
      ]} />
    {group.cropFlex && <dl className="rental-finance">
      <div><dt>CropFlex {group.cropFlex.packageCode}</dt><dd>Phí {formatVnd(group.cropFlex.enrollmentFeeVnd)}</dd></div>
      <div><dt>Hạn mức hỗ trợ</dt><dd>{formatVnd(group.cropFlex.supportLimitVnd)}</dd></div>
    </dl>}
    {period && <p>Thời hạn từ {displayVietnameseTime(period.startsAt)} đến {displayVietnameseTime(period.endsAt)}</p>}
    {period?.maintenanceDates?.length > 0 && <p>Bảo trì dự kiến {period.maintenanceDates.map(displayVietnameseTime).join(' · ')}</p>}
  </details>
}

function ContractProgress({ row }) {
  const signed = Boolean(row.document?.acceptedAt)
  const cancelled = row.status === 'CANCELLED_AWAITING_RETRIEVAL'
  const installationComplete = Boolean(row.acceptanceId || ['WAITING_ACCEPTANCE', 'ACCEPTANCE_DISPUTED'].includes(row.status))
  const steps = [
    ['Đặt cọc', Boolean(row.requestId || row.document)], ['Bổ sung thông tin', Boolean(row.document || ['WAITING_TENANT_REVIEW', 'WAITING_DOCUMENT'].includes(row.status))],
    ['Quản trị viên kiểm tra', Boolean(row.document || row.status === 'WAITING_DOCUMENT')], ['Ký hợp đồng', signed],
    ['Lắp đặt', installationComplete], ['Nghiệm thu', Boolean(row.acceptanceId)],
    [row.acceptanceId && row.balanceVnd === 0 ? 'Không cần thanh toán thêm' : 'Thanh toán đợt 2',
      Boolean(row.balanceVerifiedAt || row.acceptanceId && row.balanceVnd === 0)],
    ['Kích hoạt hợp đồng', Boolean(row.activatedAt)],
  ]
  const current = steps.findIndex(([, complete]) => !complete)
  return <>
    <ol aria-label="Tiến trình hợp đồng" className="rental-stepper rental-stepper--lifecycle">
      {steps.map(([label, complete], index) => <li key={index} data-complete={complete}
        aria-current={!cancelled && index === current ? 'step' : undefined}>
        <span aria-hidden="true">{complete ? '✓' : index + 1}</span>{label}
      </li>)}
    </ol>
    {cancelled && <p role="status">Quy trình thuê đã dừng.</p>}
  </>
}

export function ElectronicRentalList() {
  const { can } = useAuth()
  const [page, setPage] = useState(1)
  const [showTerms, setShowTerms] = useState(false)
  const { loading, error, data } = useApiQuery(root, signal => api.request(root, { signal }))
  const pageSize = 10
  const count = data?.length ?? 0
  return <SectionCard title="Hợp đồng điện tử" actions={can(P.RENTALS_MANAGE) && <button type="button" onClick={() => setShowTerms(true)}>Cấu hình điều khoản</button>}>
    {showTerms && <TermsDialog close={() => setShowTerms(false)} />}
    <DataTable vietnamese caption="Hợp đồng điện tử" rowKey="id" loading={loading} error={error?.message}
      rows={data?.slice((page - 1) * pageSize, page * pageSize) ?? []} columns={[
        { key: 'id', header: 'Mã hợp đồng', render: id => 'HĐ-' + id },
        { key: 'snapshot', header: 'Trang trại', render: x => x.farmName },
        { key: 'zones', header: 'Số khu vực', render: (_, row) => row.snapshot.zones.length },
        { key: 'months', header: 'Thời hạn', render: (_, row) => Math.max(...row.snapshot.zones.map(x => x.rentalMonths)) + ' tháng' },
        { key: 'total', header: 'Tổng giá trị', render: (_, row) => formatVnd(row.rentalVnd + row.cropFlexVnd) },
        { key: 'paid', header: 'Đã thanh toán', render: (_, row) => formatVnd(row.depositVnd + row.cropFlexVnd + (row.balanceVerifiedAt ? row.balanceVnd : 0)) },
        { key: 'balanceVnd', header: 'Còn phải thanh toán', render: (value, row) => formatVnd(row.balanceVerifiedAt ? 0 : value) },
        { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={labels[value]} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => {
          const due = row.admin && row.zonePeriods?.filter(term => zoneRenewalStatus(term.endsAt) !== 'Còn hạn')
          const detail = path + '/' + row.id
          return <div className="rental-document-actions">
            <Link className="app-ui-button" to={detail}>Xem chi tiết</Link>
            {due?.length > 0 && <Link to={detail + '?renewZone=' + due[0].zoneId}>{due.length} Khu vực cần theo dõi</Link>}
          </div>
        } },
      ]} footer={count > pageSize && <TablePagination page={page} totalItems={count} totalPages={Math.ceil(count / pageSize)}
        pageSize={pageSize} onPageChange={setPage} label="Phân trang hợp đồng" itemLabel="hợp đồng" />} />
  </SectionCard>
}

function TermsDialog({ close }) {
  const query = useApiQuery(root + '/terms', signal => api.request(root + '/terms', { signal }))
  const [edits, setEdits] = useState({})
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const fields = Object.fromEntries(Object.keys(termsFields).map(key => [key, edits[key] ?? query.data?.[key] ?? '']))
  async function save(event) {
    event.preventDefault()
    setBusy(true); setError(''); setCancelError('')
    try {
      await api.request(root + '/terms', { method: 'POST', body: fields })
      close()
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title="Cấu hình hợp đồng" onClose={close} closeLabel="Đóng" closeDisabled={busy}>
    <ApiState vietnamese {...query} />
    <form className="management-form" onSubmit={save}>
      <p>{query.data?.id ? 'Phiên bản hiện hành: ' + query.data.id : 'Chưa có cấu hình.'} Mỗi lượt lưu tạo một phiên bản mới.</p>
      {Object.entries(termsFields).map(([key, label]) => {
        const props = { required: true, value: fields[key], maxLength: key === 'terms' ? 32000 : 300,
          onChange: event => setEdits({ ...edits, [key]: event.target.value }) }
        return <label key={key}>{label}{key === 'terms' ? <textarea rows={9} {...props} /> : <input {...props} />}</label>
      })}
      {error && <p role="alert">{error}</p>}
      <button type="submit" disabled={busy || query.loading || Boolean(query.error)}>Lưu phiên bản điều khoản</button>
    </form>
  </ManagementDialog>
}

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
  const canRetry = row?.admin && row.canCheckout && !cancelled && !historical && !pay.loading && !pay.error &&
    ['LINK_CREATION_FAILED', 'FAILED', 'EXPIRED'].includes(stage)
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
        actions={<StatusBadge status={row.status} label={labels[row.status]} />}
        footer={!orderCode && row.requestId && can(P.INSTALLATIONS_VIEW) ? <Link className={primaryButton}
          to={'/app/installation-requests/' + row.requestId}>
          Chuyển đến yêu cầu lắp đặt <Icon name="arrowRight" size={16} />
        </Link> : null}>
        <p>HĐ-{row.id} · {row.snapshot.address}</p>
        <dl className="farm-detail-grid">
          <div><dt>Khách hàng</dt><dd>{row.snapshot.customerName}</dd></div>
          {row.snapshot.email && <div><dt>Email</dt><dd>{row.snapshot.email}</dd></div>}
          {row.document && <div><dt>Ngày phát hành</dt><dd>{displayVietnameseTime(row.document.publishedAt)}</dd></div>}
          {row.document?.acceptedAt && <div><dt>Ngày ký hợp đồng điện tử</dt><dd>{displayVietnameseTime(row.document.acceptedAt)}</dd></div>}
        </dl>
        <ContractProgress row={row} />
        {!orderCode && row.status === 'ACTIVE' && can(P.INCIDENTS_CREATE) &&
          <Link to={'/app/device-incidents/new?electronicRentalId=' + row.id}>Báo sự cố thiết bị thuê</Link>}
      </SectionCard>
      {(row.acceptanceId || current || row.canCancel) && <SectionCard title="Thanh toán đợt 2 · Tiền thuê còn lại">
        <ApiState vietnamese {...pay} />
        {historical && !current && !pay.loading && <p role="alert">Không tìm thấy giao dịch được chọn.</p>}
        {stage && !cancelled && <StatusBadge status={stage} label={rentalPaymentLabels[stage] ?? stage} />}
        {!cancelled && row.balanceVnd === 0 && <p role="status">{row.activatedAt ? 'Hợp đồng đã kích hoạt.' :
          'Số dư 0 ₫. Hệ thống đang xử lý kích hoạt.'}</p>}
        {!cancelled && row.balanceVerifiedAt && <p role="status">Đã ghi nhận {formatVnd(row.balanceVnd)}. Bạn không cần thanh toán lại.</p>}
        {!cancelled && !row.admin && ['EXPIRED', 'LINK_CREATION_FAILED', 'RECONCILIATION_REQUIRED'].includes(stage) &&
          <p>Vui lòng liên hệ quản trị viên để được hỗ trợ thanh toán.</p>}
        {current && <p className="rental-payment-reference">Giao dịch #{current.orderCode} · {formatVnd(current.amountVnd)}
          {current.paidAt && ' · ' + displayVietnameseTime(current.paidAt)}</p>}
        {expiresAt && current.checkoutUrl && <RentalPaymentLink link={{ ...current, expiresAt }} remaining={remaining} />}
        {remaining === 0 && <p role="status">Đã đến hạn. Đang tải trạng thái thanh toán mới nhất.</p>}
        <div className="app-ui-actions">
          {!cancelled && current && ['PENDING', 'CREATING', 'RECONCILIATION_REQUIRED'].includes(current.status) &&
            <button className={actionButton} type="button" disabled={busy}
              onClick={() => run('/payments/' + current.orderCode + '/reconcile')}>Kiểm tra thanh toán với PayOS</button>}
          {canRetry && <button className={actionButton} type="button" disabled={busy} onClick={() => run('/checkout')}>Cấp lại liên kết thanh toán</button>}
          {row.status === 'ACTIVATION_REQUIRED' && <button className={actionButton} type="button" disabled={busy} onClick={() => run('/activate')}>Thử kích hoạt lại</button>}
          {row.admin && row.canCancel && !historical && <button className={actionButton + ' app-ui-button--danger'} type="button" disabled={busy}
            onClick={() => { setCancelError(''); setCancelReason(''); setContactOutcome(''); setCancelOpen(true) }}>Hủy hợp đồng</button>}
        </div>
        {pay.data?.length > 0 && <details className="rental-equipment-group">
          <summary>Lịch sử giao dịch</summary>
          <ul>{pay.data.map(payment => <li key={payment.orderCode}>#{payment.orderCode} · {formatVnd(payment.amountVnd)} · {rentalPaymentLabels[payment.status] ?? 'Không xác định'}
            {payment.actualLinkExpiresAt && ' · Hạn link ' + displayVietnameseTime(payment.actualLinkExpiresAt)}</li>)}</ul>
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
        <ul>{versions.data.map(version => <li key={version.version}>
          Phiên bản {version.version} · {displayVietnameseTime(version.publishedAt)}
          {version.revokedAt && <p>Đã thu hồi {displayVietnameseTime(version.revokedAt)} · {version.reason}</p>}
          {version.acceptedAt && <p>Đã ký {displayVietnameseTime(version.acceptedAt)}</p>}
          <button type="button" onClick={() => file('/documents/' + version.version)}>Xem PDF</button>
        </li>)}</ul>
        {row.document && !row.document.acceptedAt && <form className="management-form" onSubmit={event => {
          event.preventDefault()
          run('/revoke', { version: row.document.version, reason: new FormData(event.currentTarget).get('reason') })
        }}>
          <label>Lý do thu hồi<textarea name="reason" required maxLength={1000} /></label>
          <button type="submit" disabled={busy}>Thu hồi PDF chưa ký</button>
        </form>}
      </SectionCard>}
      <SectionCard title="Giá trị hợp đồng">
        <p>{row.snapshot.customerName} · {row.snapshot.address}</p>
        <dl className="rental-finance">
          <div><dt>Tổng tiền thuê thiết bị</dt><dd>{formatVnd(row.rentalVnd)}</dd></div>
          <div><dt>Phí CropFlex</dt><dd>{formatVnd(row.cropFlexVnd)}</dd></div>
          <div className="rental-finance-total"><dt>Tổng giá trị hợp đồng</dt><dd>{formatVnd(row.rentalVnd + row.cropFlexVnd)}</dd></div>
          <div><dt>Đã thanh toán cọc</dt><dd>{formatVnd(row.depositVnd)}</dd></div>
          <div><dt>Đã thanh toán CropFlex</dt><dd>{formatVnd(row.cropFlexVnd)}</dd></div>
          <div className="rental-finance-total"><dt>{cancelled ? 'Tiền thuê chưa thanh toán khi hủy' : 'Tiền thuê còn lại'}</dt><dd>{formatVnd(row.balanceVerifiedAt ? 0 : row.balanceVnd)}</dd></div>
        </dl>
        {!cancelled && !row.acceptanceId && !row.balanceVerifiedAt && row.balanceVnd > 0 && <p>Thanh toán tiền thuê còn lại sau khi nghiệm thu lắp đặt.</p>}
        {row.acceptanceId && row.jobId && <Link to={'/app/installation-jobs/' + row.jobId + '/acceptance?round=' + row.acceptanceId}>Xem biên bản nghiệm thu</Link>}
        {row.activatedAt && <div className="rental-finance rental-activation-dates">
          <div><strong>Ngày kích hoạt hợp đồng</strong><p>{displayVietnameseTime(row.activatedAt)}</p></div>
          <div><strong>Hết hạn toàn nông trại</strong><p>{displayVietnameseTime(row.farmEndsAt)}</p></div>
          <div><strong>Bảo hành đến</strong><p>{displayVietnameseTime(row.warrantyEndsAt)}</p></div>
        </div>}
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
                <div><dt>Mã số thuế</dt><dd>{configuration.data.taxId}</dd></div>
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
          <p>Tiền thuê chưa thanh toán <strong>{formatVnd(row.balanceVnd)}</strong> · {rentalPaymentLabels[stage] ?? stage}</p>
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

function RentalRetrieval({ row, acceptance }) {
  const info = row.cancellation
  const groups = Map.groupBy(info?.serials ?? [], device => device.equipmentScope === 'FARM' ? 'FARM' : device.zoneId)
  return <SectionCard title="Đã hủy – Chờ thu hồi thiết bị">
    <p>Thiết bị đang chờ thu hồi tại {row.snapshot.farmName}.</p>
    {info && <>
      <h3>Thông tin hủy</h3>
      <dl className="rental-finance">
        <div><dt>Thời điểm hủy</dt><dd>{displayVietnameseTime(info.cancelledAt)}</dd></div>
        <div><dt>Kết quả liên hệ</dt><dd>{info.contactOutcome === 'DECLINED' ? 'Khách không còn nhu cầu thanh toán' : 'Không liên hệ được khách'}</dd></div>
        <div><dt>Lý do hủy</dt><dd className="rental-payment-reference">{info.reason}</dd></div>
      </dl>
      <h3>Thông tin tài chính</h3>
      <dl className="rental-finance">
        <div><dt>Tiền thuê chưa thanh toán</dt><dd>{formatVnd(row.balanceVnd)}</dd></div>
        <div><dt>Tiền cọc đã thu</dt><dd>{formatVnd(info.depositVnd)}</dd></div>
        {info.cropFlexVnd > 0 && <div><dt>Phí CropFlex đã thu</dt><dd>{formatVnd(info.cropFlexVnd)}</dd></div>}
      </dl>
      {info.forfeitureApplies && <p>Theo hợp đồng đã ký, các khoản cọc và phí CropFlex đã thu không được hoàn lại.</p>}
      {info.financialReviewRequired && <p role="status">Cần quản trị viên xử lý tài chính.</p>}
      <h3>Thông tin thu hồi</h3>
      <p>Phạm vi ghi lúc hủy · Yêu cầu #{info.retrievalRequestId} · {row.snapshot.farmName}</p>
      {[...groups].map(([zoneId, devices]) => <details key={zoneId ?? 'unknown'} className="rental-equipment-group">
        <summary>{zoneId === 'FARM' ? 'Thiết bị dùng chung cấp nông trại' :
          acceptance?.zones?.find(zone => zone.id === zoneId)?.name ?? 'Khu vực #' + (zoneId ?? '—')} · {devices.length} thiết bị</summary>
        <ul>{devices.map(device => {
          const name = acceptance?.devices?.find(item => item.serialId === device.stockSerialId)?.name
          return <li key={device.stockSerialId}>{name && <>{name} · </>}Số sê-ri <strong className="rental-payment-reference">{device.serial}</strong></li>
        })}</ul>
      </details>)}
    </>}
  </SectionCard>
}

const tenantFields = [
  ['name', 'Họ và tên', 'text', 150], ['identityNumber', 'CCCD', 'text', 12],
  ['phone', 'Số điện thoại', 'tel', 16], ['email', 'Email liên hệ', 'email', 255],
  ['address', 'Địa chỉ liên hệ', 'text', 500],
]
const tenantStatus = { DRAFT: 'Cần bổ sung', PENDING: 'Chờ quản trị viên kiểm tra', APPROVED: 'Đã duyệt', RETURNED: 'Cần chỉnh sửa' }

function TenantDetails({ profile, admin, locked, openDocument, run, busy }) {
  const [reason, setReason] = useState('')
  const [requestingCorrection, setRequestingCorrection] = useState(false)
  const edit = !admin && !locked && ['DRAFT', 'RETURNED'].includes(profile.status)
  return <>
    <p role="status">{tenantStatus[profile.status]}</p>
    {profile.status === 'RETURNED' && profile.reason && <aside className="rental-correction">
      <strong>Lý do yêu cầu chỉnh sửa</strong>
      <p>{profile.reason}</p>
      {!admin && <p>Cập nhật thông tin bên dưới rồi gửi lại để quản trị viên kiểm tra.</p>}
    </aside>}
    {edit ? <form className="management-form rental-tenant-form" onSubmit={event => {
      event.preventDefault()
      run('/tenant', Object.fromEntries(new FormData(event.currentTarget)))
    }}>
      {tenantFields.map(([name, label, type, maxLength]) => <label key={name} className={name === 'address' ? 'rental-tenant-address' : undefined}>{label}
        <input {...{ name, type, maxLength }} required defaultValue={profile.details[name]}
          inputMode={name === 'identityNumber' ? 'numeric' : undefined}
          pattern={name === 'identityNumber' ? '[0-9]{12}' : undefined} />
      </label>)}
      <div className="rental-tenant-address"><button className={primaryButton} type="submit" disabled={busy}>Gửi thông tin để kiểm tra</button></div>
    </form> : profile.status !== 'DRAFT' && <dl className="farm-detail-grid">
      {tenantFields.map(([name, label]) => <div key={name}><dt>{label}</dt><dd>{profile.details[name]}</dd></div>)}
    </dl>}
    {profile.status === 'APPROVED' && openDocument &&
      <button className={actionButton} type="button" onClick={openDocument}>Xem CCCD trên PDF đã phát hành</button>}
    {admin && profile.status === 'PENDING' && (requestingCorrection ? <form className="management-form" onSubmit={event => {
      event.preventDefault()
      if (!busy && reason.trim()) run('/tenant/review', { revision: profile.revision, approve: false, reason: reason.trim() })
    }}>
      <label>Lý do yêu cầu chỉnh sửa
        <textarea autoFocus required value={reason} maxLength={1000} disabled={busy} onChange={event => setReason(event.target.value)} />
      </label>
      <div className="app-ui-actions">
        <button className={actionButton} type="button" disabled={busy} onClick={() => { setReason(''); setRequestingCorrection(false) }}>Hủy</button>
        <button className={primaryButton} type="submit" disabled={busy || !reason.trim()}>Gửi yêu cầu chỉnh sửa</button>
      </div>
    </form> : <div className="app-ui-actions">
        <button className={primaryButton} type="button" disabled={busy} onClick={() => run('/tenant/review', { revision: profile.revision, approve: true })}>Duyệt thông tin</button>
        <button className={actionButton} type="button" disabled={busy} onClick={() => setRequestingCorrection(true)}>Yêu cầu chỉnh sửa</button>
    </div>)}
  </>
}
