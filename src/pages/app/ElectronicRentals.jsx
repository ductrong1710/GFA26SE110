import { useEffect, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { QRCode } from 'antd'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import ManagementDialog from '../../components/app/ManagementDialog'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayVietnameseTime, formatVnd } from '../../utils/display'
import { paymentStatusLabels } from './PaymentsPage'
import { ZoneExpansionLinks } from './ZoneExpansion'
import { RentalSupplementLinks } from './RentalSupplements'

const root = '/api/electronic-rentals'
const path = '/app/rental-contracts/electronic'
const consent = 'Tôi xác nhận đã đọc, hiểu và đồng ý với toàn bộ nội dung và điều khoản của hợp đồng thuê thiết bị.'
const labels = {
  WAITING_DOCUMENT: 'Chờ phát hành hợp đồng', WAITING_SIGNATURE: 'Chờ xác nhận hợp đồng',
  WAITING_INSTALLATION: 'Chờ lắp đặt', INSTALLING: 'Đang triển khai', WAITING_ACCEPTANCE: 'Chờ nghiệm thu',
  ACCEPTANCE_DISPUTED: 'Chờ xử lý phản ánh nghiệm thu', WAITING_BALANCE: 'Chờ thanh toán tiền thuê còn lại',
  ACTIVATION_REQUIRED: 'Cần xử lý kích hoạt', ACTIVE: 'Đang hiệu lực', EXPIRED: 'Hết hạn',
}
const termsFields = {
  company: 'Tên doanh nghiệp', address: 'Địa chỉ', taxId: 'Mã số thuế',
  representative: 'Người đại diện', contact: 'Thông tin liên hệ', terms: 'Điều khoản hợp đồng đã được phê duyệt',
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
        { key: 'action', header: 'Thao tác', render: (_, row) => <Link className="app-ui-button" to={path + '/' + row.id}>Xem chi tiết</Link> },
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
    setBusy(true); setError('')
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

function LinkCountdown({ expiresAt }) {
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const seconds = Math.max(0, Math.ceil((Date.parse(expiresAt) - now) / 1000))
  const time = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60]
    .map(value => String(value).padStart(2, '0')).join(':')
  return <p>{seconds ? 'Còn lại ' + time : 'Đã đến hạn. Đang chờ xác minh trạng thái thanh toán.'}</p>
}

export default function ElectronicRentalDetailPage() {
  const { contractId, orderCode } = useParams()
  const { state } = useLocation()
  const endpoint = root + '/' + contractId
  const [confirmed, setConfirmed] = useState(false)
  const [dialog, setDialog] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [preview, setPreview] = useState(null)
  const query = useApiQuery(endpoint, signal => api.request(endpoint, { signal }))
  const pay = useApiQuery(endpoint + '/payments', signal => api.request(endpoint + '/payments', { signal }), Boolean(query.data), 5000)
  const row = query.data
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview) }, [preview])
  useEffect(() => {
    if (pay.data?.some(x => x.status === 'SUCCEEDED') && row?.status === 'WAITING_BALANCE') query.reload()
  }, [pay.data, row?.status, query.reload])
  async function run(action, body) {
    setBusy(true); setError('')
    try {
      await api.request(endpoint + action, { method: 'POST', body })
      query.reload(); pay.reload(); setDialog(false)
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  async function file(action, name) {
    setError('')
    try {
      const url = URL.createObjectURL(await api.request(endpoint + action, { responseType: 'blob' }))
      if (!name) { setPreview(url); return }
      const link = document.createElement('a')
      link.href = url
      link.download = name
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (err) { setError(err.message) }
  }
  const current = orderCode ? pay.data?.find(x => String(x.orderCode) === orderCode) : pay.data?.[0]
  const pdfPath = row?.document && '/documents/' + row.document.version
  return <div className="app-ui" data-ui>
    <PageHeader title={orderCode ? 'Chi tiết thanh toán tiền thuê' : 'Chi tiết hợp đồng HĐ-' + contractId}
      breadcrumbs={[orderCode ? { to: state?.paymentList ?? '/app/payments', label: 'Quản lý thanh toán' }
        : { to: '/app/rental-contracts', label: 'Hợp đồng thuê' }]}
      actions={orderCode && <Link to={path + '/' + contractId}>Xem hợp đồng HĐ-{contractId}</Link>} />
    <ApiState vietnamese {...query} />
    {error && <p role="alert">{error}</p>}
    {row && <>
      <SectionCard title={row.snapshot.farmName} actions={<StatusBadge status={row.status} label={labels[row.status]} />}>
        <p>{row.snapshot.customerName} · {row.snapshot.address}</p>
        <dl className="consultation-dashboard__facts">
          <div><dt>Tổng giá trị hợp đồng</dt><dd>{formatVnd(row.rentalVnd + row.cropFlexVnd)}</dd></div>
          <div><dt>Đã thanh toán cọc</dt><dd>{formatVnd(row.depositVnd)}</dd></div>
          <div><dt>Đã thanh toán CropFlex</dt><dd>{formatVnd(row.cropFlexVnd)}</dd></div>
          <div><dt>Tiền thuê còn lại</dt><dd>{formatVnd(row.balanceVerifiedAt ? 0 : row.balanceVnd)}</dd></div>
        </dl>
        {row.acceptanceId && <Link to={'/app/installation-jobs/' + row.jobId + '/acceptance?round=' + row.acceptanceId}>Xem biên bản nghiệm thu</Link>}
        {row.activatedAt && <p>Kích hoạt lúc {displayVietnameseTime(row.activatedAt)} · Bảo hành đến {displayVietnameseTime(row.warrantyEndsAt)}</p>}
        {row.document?.acceptedAt && !row.activatedAt && !row.acceptanceId &&
          <p>{row.jobId ? 'Đã xác nhận hợp đồng · Đang chờ hoàn tất lắp đặt' : 'Đã xác nhận hợp đồng · Đang chờ phân công kỹ thuật viên'}</p>}
      </SectionCard>
      {row.snapshot.farmEquipment && <SectionCard title="Thiết bị dùng chung cấp Farm">
        <p>{row.snapshot.farmEquipment.rentalMonths} tháng · {formatVnd(row.snapshot.farmEquipment.rentalTotalVnd)} tiền thuê</p>
        <ul>{row.snapshot.farmEquipment.devices.map(({ snapshot: device }, index) =>
          <li key={device.sku + ':' + index}>{device.productName} ({device.sku}) × {device.quantity} · {formatVnd(device.monthlyRentVnd)}/tháng/thiết bị</li>)}</ul>
      </SectionCard>}
      {row.snapshot.zones.map(zone => {
        const survey = row.snapshot.surveyZones.find(x => x.key === zone.sourceZoneKey)
        const period = row.zonePeriods?.find(x => x.surveyZoneId === zone.surveyZoneId)
        return <SectionCard key={zone.surveyZoneId} title={zone.name}>
          <p>{zone.rentalMonths} tháng · {formatVnd(zone.rentalTotalVnd)} tiền thuê{survey?.crop && ' · ' + survey.crop}{survey?.declaredAreaHa != null && ' · ' + survey.declaredAreaHa + ' ha'}</p>
          <ul>{zone.devices.map(({ snapshot: d }, index) => <li key={d.sku + ':' + index}>{d.productName} ({d.sku}) × {d.quantity} · {formatVnd(d.monthlyRentVnd)}/tháng/thiết bị</li>)}</ul>
          {zone.cropFlex && <p>CropFlex {zone.cropFlex.packageCode} · Phí {formatVnd(zone.cropFlex.enrollmentFeeVnd)} · Hạn mức {formatVnd(zone.cropFlex.supportLimitVnd)}</p>}
          {period && <p>Thời hạn từ {displayVietnameseTime(period.startsAt)} đến {displayVietnameseTime(period.endsAt)}</p>}
          {period?.maintenanceDates.length > 0 && <p>Bảo dưỡng dự kiến {period.maintenanceDates.map(displayVietnameseTime).join(' · ')}</p>}
        </SectionCard>
      })}
      {row.activatedAt && <><RentalSupplementLinks contractId={row.id} /><ZoneExpansionLinks contractId={row.id} /></>}
      <SectionCard title="Tài liệu hợp đồng">
        {pdfPath ? <>
          <p>Hợp đồng thuê thiết bị IoT.pdf · HĐ-{contractId} · Phiên bản {row.document.version}</p>
          <button type="button" onClick={() => file(pdfPath)}>Xem hợp đồng</button>{' '}
          <button type="button" onClick={() => file(pdfPath, 'hop-dong-' + contractId + '.pdf')}>Tải PDF</button>
          {row.document.acceptedAt && <p>Đã xác nhận lúc {displayVietnameseTime(row.document.acceptedAt)} · <button type="button" onClick={() => file(pdfPath + '?confirmation=true')}>Xem xác nhận điện tử</button></p>}
          {row.activatedAt && <button type="button" onClick={() => file('/activation-document')}>Xem xác nhận kích hoạt</button>}
        </> : row.admin ? <>
          <p>{!row.requestId ? 'Cần xác nhận hồ sơ đã thanh toán để liên kết chủ trang trại.' : !row.canPublish ? 'Cần hoàn thiện cấu hình doanh nghiệp và điều khoản.' : 'Có thể phát hành bản PDF để khách hàng xác nhận.'}</p>
          {row.canPublish && <button type="button" disabled={busy} onClick={() => run('/publish')}>Phát hành hợp đồng</button>}
        </> : <p>Hợp đồng đang chờ phát hành.</p>}
        {row.canConfirm && <div className="management-form">
          <label><input type="checkbox" checked={confirmed} onChange={e => setConfirmed(e.target.checked)} /> {consent}</label>
          <button type="button" disabled={!confirmed || busy} onClick={() => setDialog(true)}>Xác nhận hợp đồng</button>
        </div>}
      </SectionCard>
      {(row.acceptanceId || current) && <SectionCard title="Thanh toán tiền thuê còn lại">
        <ApiState vietnamese {...pay} />
        {current && <>
          <p>Giao dịch #{current.orderCode} · {formatVnd(current.amountVnd)} · {paymentStatusLabels[current.status]}</p>
          {current.paymentLinkId && <p>Mã link PayOS {current.paymentLinkId}</p>}
          {current.paidAt && <p>Thanh toán lúc {displayVietnameseTime(current.paidAt)}{current.providerReference && ' · Tham chiếu ' + current.providerReference}</p>}
          {current.status === 'PENDING' && <>
            {current.qrCode && <QRCode value={current.qrCode} size={176} />}
            <p>Hiệu lực đến {displayVietnameseTime(current.expiresAt)}</p>
            <LinkCountdown expiresAt={current.expiresAt} />
            {current.checkoutUrl && <a href={current.checkoutUrl} target="_blank" rel="noreferrer">Mở trang thanh toán</a>}
          </>}
          {['PENDING', 'CREATING', 'RECONCILIATION_REQUIRED'].includes(current.status) &&
            <button type="button" disabled={busy} onClick={() => run('/payments/' + current.orderCode + '/reconcile')}>Kiểm tra thanh toán với PayOS</button>}
        </>}
        {row.canCheckout && !pay.loading && !pay.error &&
          (!current || ['EXPIRED', 'FAILED'].includes(current.status)) && <button type="button" disabled={busy} onClick={() => run('/checkout')}>Tạo link thanh toán</button>}
        {row.status === 'ACTIVATION_REQUIRED' && <button type="button" disabled={busy} onClick={() => run('/activate')}>Thử kích hoạt lại</button>}
        {pay.data?.length > 0 && <ul>{pay.data.map(payment => <li key={payment.orderCode}>#{payment.orderCode} · {formatVnd(payment.amountVnd)} · {paymentStatusLabels[payment.status]}</li>)}</ul>}
      </SectionCard>}
    </>}
    {preview && <ManagementDialog title="Tài liệu hợp đồng" closeLabel="Đóng" onClose={() => setPreview(null)}>
      <iframe title="Bản PDF hợp đồng" src={preview} width="100%" height="600" />
    </ManagementDialog>}
    {dialog && <ManagementDialog title="Xác nhận hợp đồng" closeLabel="Đóng" onClose={() => setDialog(false)} closeDisabled={busy}>
      <p>Bạn đồng ý với phiên bản {row.document.version} của hợp đồng HĐ-{contractId}?</p>
      {error && <p role="alert">{error}</p>}
      <button type="button" disabled={busy || !confirmed} onClick={() => run('/confirm', {
        version: row.document.version, sha256: row.document.sha256, agreed: confirmed,
      })}>Đồng ý và xác nhận</button>
    </ManagementDialog>}
  </div>
}
