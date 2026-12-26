import PaymentStatus from '../components/PaymentStatus'
import ApiState from '../../../shared/components/ApiState'
import Icon from '../../../shared/components/Icon'
import { PayOsDetailsDialog } from '../components/PayOsDetailsDialog.jsx'
import '../../consultations/styles/consultation-detail.css'
import '../styles/payments.css'
import { Link, useLocation, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { DataTable, FilterBar, PageHeader, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { paymentStatusLabels } from '../constants/paymentStatus.js'

export { paymentStatusLabels } from '../constants/paymentStatus.js'

const paymentTypes = { SITE_VISIT: 'Phí tư vấn tại vườn', RENTAL_DEPOSIT: 'Đặt cọc thuê thiết bị', RENTAL_BALANCE: 'Thanh toán tiền thuê còn lại',
  ZONE_EXPANSION_RENT: 'Thuê cho khu vực mới', CROP_CONVERSION: 'Quyết toán chuyển cây' }

const transactionStatuses = ['CREATING', 'PENDING', 'SUCCEEDED', 'FAILED', 'RECONCILIATION_REQUIRED', 'EXPIRED', 'CANCELLED']

const date = value => value ? displayVietnameseTime(value) : '—'

export default function PaymentsPage() {
  const [params, setParams] = useSearchParams()
  const { pathname, search: locationSearch } = useLocation()
  const search = params.get('search') ?? ''
  const paymentType = params.get('paymentType') ?? ''
  const status = params.get('status') ?? ''
  const page = Number(params.get('page')) || 1
  const query = useApiQuery('payments:' + params.toString(), signal =>
    api.request('/api/payments/payos', { query: { search, paymentType, status, page }, signal }), true, 5000)
  const pagination = query.data?.pagination

  function change(name, value) {
    const next = new URLSearchParams(params)
    if (name !== 'page') next.delete('page')
    if (value) next.set(name, value)
    else next.delete(name)
    setParams(next, { replace: true })
  }

  return <div className="app-ui app-ui-section-card payments-list" data-ui>
    <PageHeader title="Quản lý thanh toán" />
    <FilterBar label="Lọc giao dịch thanh toán">
      <label>Tìm kiếm<input type="search" value={search} maxLength={255}
        placeholder="Mã giao dịch, mã hồ sơ hoặc tên khách hàng" onChange={event => change('search', event.target.value)} /></label>
      <label>Loại thanh toán<select value={paymentType} onChange={event => change('paymentType', event.target.value)}>
        <option value="">Tất cả</option>
        {Object.entries(paymentTypes).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
      </select></label>
      <label>Trạng thái<select value={status} onChange={event => change('status', event.target.value)}>
        <option value="">Tất cả</option>
        {transactionStatuses.map(value => <option key={value} value={value}>{paymentStatusLabels[value]}</option>)}
      </select></label>
    </FilterBar>
    <DataTable vietnamese caption="Giao dịch thanh toán PayOS" rowKey="orderCode" loading={query.loading}
      error={query.error?.message} errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
      rows={query.data?.items ?? []} columns={[
        { key: 'consultationId', header: 'Hồ sơ tư vấn', render: value => <Link to={`/app/consultations/${value}`}>#{value}</Link> },
        { key: 'customerName', header: 'Khách hàng' },
        { key: 'paymentType', header: 'Loại thanh toán', render: value => paymentTypes[value] },
        { key: 'amountVnd', header: 'Số tiền', render: formatVnd },
        { key: 'status', header: 'Trạng thái', render: value => <PaymentStatus status={value} label={paymentStatusLabels[value]} /> },
        { key: 'createdAt', header: 'Ngày tạo', render: date },
        { key: 'paidAt', header: 'Ngày thanh toán', render: date },
        { key: 'action', header: 'Thao tác', align: 'center', render: (_, row) => <Link className="app-ui-button payment-detail-link"
          title="Xem chi tiết" aria-label={`Xem chi tiết giao dịch ${row.orderCode}`}
          state={{ paymentList: pathname + locationSearch }} to={row.paymentType === 'RENTAL_DEPOSIT'
            ? `/app/payments/rental-deposits/${row.consultationId}/${row.rentalProposalId}?orderCode=${row.orderCode}`
            : row.paymentType === 'RENTAL_BALANCE'
              ? `/app/payments/rental-balances/${row.electronicRentalId}/${row.orderCode}`
              : row.zoneExpansionId ? `/app/zone-expansions/${row.zoneExpansionId}`
                : row.cropConversionId ? `/app/crop-conversions/${row.cropConversionId}`
                : `/app/payments/site-visits/${row.consultationId}/${row.orderCode}`}><Icon name="eye" size={18} /></Link> },
      ]} footer={pagination && <TablePagination page={page} {...pagination} onPageChange={value => change('page', value)}
        disabled={query.loading} label="Phân trang giao dịch" itemLabel="giao dịch" />} />
  </div>
}

export function SiteVisitPaymentPage() {
  const { consultationId, orderCode } = useParams()
  const { state } = useLocation()
  const consultationPath = "/app/consultations/" + consultationId
  const payment = useApiQuery("site-visit:" + consultationId + ":" + orderCode, async signal => {
    const result = await api.request("/api/payments/payos", { query: { orderCode, paymentType: "SITE_VISIT", pageSize: 1 }, signal })
    return result.items.find(row => String(row.orderCode) === orderCode && String(row.consultationId) === consultationId && row.paymentType === "SITE_VISIT") ?? null
  }, /^\d+$/.test(orderCode))
  const row = payment.data
  return <div className="app-ui consultation-dashboard site-payment-page">
    <PageHeader title="Chi tiết thanh toán phí tư vấn tại vườn"
      breadcrumbs={[{ to: state?.paymentList ?? '/app/payments', label: 'Quản lý thanh toán', accessibleLabel: 'Quản lý thanh toán · Quay lại danh sách thanh toán' }]} />
    <ApiState vietnamese {...payment} />
    {row ? <section className="site-payment-card" aria-labelledby="site-payment-title">
      <header><span className="site-payment-icon"><Icon name="report" size={19} /></span>
        <div><small>Hồ sơ tư vấn #{consultationId}</small><h2 id="site-payment-title">Phí tư vấn tại vườn</h2></div>
        <Link className="app-ui-button" to={consultationPath + '?section=visit'}>Xem hồ sơ tư vấn <Icon name="arrow" size={14} /></Link>
      </header>
      <dl className="site-payment-fields site-payment-fields--three">
        <div><dt>Khách hàng</dt><dd>{row.customerName ?? "—"}</dd></div>
        <div><dt>Mã hồ sơ tư vấn</dt><dd>#{consultationId}</dd></div>
        <div><dt>Phương thức thanh toán</dt><dd>PayOS</dd></div>
      </dl>
      <PayOsDetailsDialog key={orderCode} attempt={row} admin inline />
    </section> : !payment.loading && !payment.error && <p role="alert">Không tìm thấy giao dịch phí tư vấn trong hồ sơ này.</p>}
  </div>
}
