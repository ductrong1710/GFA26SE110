import DetailAction from '../../../shared/ui/DetailAction'
import { useRef, useState } from 'react'
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ApiState from '../../../shared/components/ApiState'
import ConsultationDraftGuard from '../components/ConsultationDraftGuard'
import { DataTable, EmptyState, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime } from '../../../shared/utils/display'
import '../../../shared/styles/management.css'
import '../styles/consultation-detail.css'

const path = '/app/my-consultations'
const endpoint = '/api/consultations/my'
const requestRoot = { to: '/app/requests', label: 'Gửi yêu cầu' }
function ownerParents(state) {
  const search = state?.ownerListSearch
  return [requestRoot, { to: path + (search?.startsWith('?') ? search : ''), label: 'Lịch sử tư vấn' }]
}
const waiting = 'Đang chờ tiếp nhận'
const labels = { NEW: waiting, PENDING_ACCEPTANCE: waiting, NEEDS_REASSIGNMENT: waiting,
  IN_PROGRESS: 'Đang tư vấn', COMPLETED: 'Hoàn thành', CANCELLED: 'Đã hủy' }
const channel = { ONLINE: 'Trực tuyến', ON_SITE: 'Tại vườn' }
const badge = value => <StatusBadge status={value} tone={labels[value] === waiting ? 'warning' : undefined} label={labels[value] ?? value} />

const preview = value => <span className="owner-consultation-preview" title={value}>{value || '—'}</span>

export function OwnerConsultationsPage() {
  const [params, setParams] = useSearchParams()
  const { search } = useLocation()
  const page = Math.max(1, Number.parseInt(params.get('page'), 10) || 1)
  const setPage = page => setParams(page > 1 ? { page } : {}, { replace: true })
  const query = useApiQuery('owner-consultations:' + page, signal => api.request(endpoint, { query: { page, pageSize: 20 }, signal }))
  const pagination = query.data?.pagination
  return <>
    <Breadcrumb parents={[requestRoot]} current="Lịch sử tư vấn" />
    <SectionCard aria-label="Lịch sử tư vấn" actions={
      <Link className="app-ui-button app-ui-button--primary" to={path + '/new'} state={{ ownerListSearch: search }}>Tạo yêu cầu</Link>
    }>
      <DataTable vietnamese caption="Yêu cầu đã gửi" rows={query.data?.items ?? []} loading={query.loading}
        error={query.error?.message} errorAction={<button className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        emptyState={<EmptyState title="Bạn chưa gửi yêu cầu tư vấn nào" />}
        footer={pagination?.totalItems > 0 && <TablePagination {...pagination} onPageChange={setPage}
          disabled={query.loading} label="Phân trang yêu cầu tư vấn" />}
        columns={[
          { key: 'id', header: 'Mã yêu cầu', render: id => <Link to={path + '/' + id} state={{ ownerListSearch: search }}>#{id}</Link> },
          { key: 'farmLocation', header: 'Vị trí vườn', render: preview },
          { key: 'serviceNeed', header: 'Nhu cầu tư vấn', render: (value, row) => preview(value || row.content) },
          { key: 'preferredChannel', header: 'Hình thức', render: value => channel[value] ?? '—' },
          { key: 'createdAt', header: 'Ngày gửi', render: displayVietnameseTime },
          { key: 'status', header: 'Trạng thái', render: badge },
          { key: 'action', header: 'Thao tác', render: (_, row) => <DetailAction to={path + '/' + row.id} state={{ ownerListSearch: search }} /> },
        ]} />
    </SectionCard>
  </>
}

export function OwnerConsultationDetail() {
  const { id } = useParams()
  const { state } = useLocation()
  const query = useApiQuery('owner-consultation:' + id, signal => api.request(endpoint + '/' + encodeURIComponent(id), { signal }))
  const row = query.data
  return <>
    <Breadcrumb parents={ownerParents(state)} current={`Chi tiết tư vấn #${id}`} />
    <SectionCard className="owner-consultation-detail" title="Nội dung đã gửi"
      description={row && 'Gửi lúc ' + displayVietnameseTime(row.createdAt)} actions={row && badge(row.status)}>
      <ApiState vietnamese {...query} />
      {row && <dl className="owner-consultation-facts">
        <div><dt>Vị trí vườn</dt><dd>{row.farmLocation || '—'}</dd></div>
        <div><dt>Cây trồng</dt><dd>{row.cropType || '—'}</dd></div>
        <div><dt>Diện tích</dt><dd>{row.farmArea == null ? '—' : row.farmArea.toLocaleString('vi-VN') + ' ha'}</dd></div>
        <div className="owner-consultation-service"><dt>Dịch vụ cần tư vấn</dt><dd>{row.serviceNeed || '—'}</dd></div>
        <div><dt>Hình thức mong muốn</dt><dd>{channel[row.preferredChannel] ?? '—'}</dd></div>
        <div className="owner-consultation-content"><dt>Mô tả nhu cầu</dt><dd>{row.content || '—'}</dd></div>
      </dl>}
    </SectionCard>
  </>
}

export function NewGardenConsultation() {
  const contact = useApiQuery('new-garden-contact', signal => api.request(endpoint + '/new-garden/contact', { signal }))
  return <div className="app-ui-stack">
    <Breadcrumb parents={[{ to: "/app/requests", label: "Gửi yêu cầu" }]} current="Tư vấn vườn mới" />
    <PageHeader title="Tạo yêu cầu tư vấn cho vườn mới" description="Dùng cho vườn mới. Hồ sơ tư vấn chưa tạo nông trại hoặc khu vực." />
    <ApiState vietnamese {...contact} />
    {contact.data && <GardenForm contact={contact.data} />}
  </div>
}

function GardenForm({ contact }) {
  const { state } = useLocation()
  const dirty = useRef(false)
  const navigate = useNavigate()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  async function submit(event) {
    event.preventDefault()
    if (pending) return
    const values = Object.fromEntries(new FormData(event.currentTarget))
    setPending(true)
    setError('')
    try {
      const result = await api.request(endpoint + '/new-garden', { method: 'POST', retry: false,
        body: { ...values, farmArea: Number(values.farmArea) } })
      dirty.current = false
      navigate(path + '/' + result.id, { replace: true, state })
    } catch (failure) {
      setError(failure.message)
    } finally {
      setPending(false)
    }
  }
  return <SectionCard title="Thông tin liên hệ và vườn mới">
    <ConsultationDraftGuard isDirty={() => dirty.current} title="Yêu cầu chưa gửi" />
    <form className="management-form owner-consultation-form" onSubmit={submit} onChange={() => { dirty.current = true }}>
      <fieldset disabled={pending}>
        <label>Họ tên<input value={contact.fullName} readOnly /></label>
        <label>Email<input value={contact.email} readOnly /></label>
        <label>Số điện thoại<input name="phone" type="tel" autoComplete="tel" required maxLength={30}
          defaultValue={contact.phone ?? ''} pattern="\+?(?:[ \(\)\-]*[0-9]){7,15}[ \(\)\-]*" /></label>
        <label>Hình thức tư vấn<select name="preferredChannel" required defaultValue="">
          <option value="">Chọn hình thức</option><option value="ONLINE">Trực tuyến</option><option value="ON_SITE">Tại vườn</option>
        </select></label>
        <label>Vị trí vườn<input name="farmLocation" required maxLength={500} /></label>
        <label>Diện tích (ha)<input name="farmArea" type="number" min="0.0001" max="100000000" step="0.0001" required /></label>
        <label>Cây trồng<input name="cropType" required maxLength={500} /></label>
        <label>Dịch vụ cần tư vấn<input name="serviceNeed" required maxLength={500} /></label>
        <label className="owner-consultation-form__wide">Mô tả nhu cầu<textarea name="content" rows={4} required maxLength={4000} /></label>
      </fieldset>
      {error && <p role="alert" className="management-error">{error}</p>}
      <div className="consultation-filters">
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending}>{pending ? 'Đang gửi…' : 'Gửi yêu cầu'}</button>
      </div>
    </form>
  </SectionCard>
}
