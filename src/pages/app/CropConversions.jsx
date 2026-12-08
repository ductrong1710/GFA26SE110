import { useImperativeHandle, useMemo, useRef, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import ApiState from '../../components/app/ApiState'
import ManagementDialog from '../../components/app/ManagementDialog'
import FarmZoneMap from '../../components/app/FarmZoneMap'
import Breadcrumb from '../../components/Breadcrumb'
import { DataTable, PageHeader, SectionCard, StatusBadge } from '../../components/app/ui'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime, formatVnd } from '../../utils/display'

const endpoint = '/api/crop-conversions'
const statuses = { Consulting: 'Đang tư vấn và khảo sát', Planning: 'Chờ phương án thiết bị',
  PlanReview: 'Chờ duyệt phương án', EstimateOffered: 'Chờ xác nhận báo giá dự kiến', EstimateExpired: 'Báo giá đã hết hạn',
  EstimateDeclined: 'Khách từ chối – Chờ xử lý', Reconsulting: 'Đang tư vấn lại',
  ReadyForFieldWork: 'Chờ xử lý công tác', ReadyWithoutFieldWork: 'Chờ quản trị viên ghi nhận kết quả',
  AwaitingOwnerResult: 'Chờ chủ vườn xác nhận kết quả',
  AwaitingSettlement: 'Chờ quản trị viên chốt quyết toán', AwaitingPayment: 'Chờ thanh toán chuyển cây',
  Completed: 'Đã hoàn tất', Cancelled: 'Đã hủy', Exception: 'Cần xử lý ngoại lệ' }
const planStatuses = { Draft: 'Bản nháp', Submitted: 'Chờ duyệt', Returned: 'Cần chỉnh sửa', Approved: 'Đã duyệt' }
const estimateStatuses = { Offered: 'Chờ xác nhận', Accepted: 'Đã xác nhận', Expired: 'Đã hết hạn', Cancelled: 'Đã hủy', Declined: 'Đã từ chối' }
const declineCategories = { NO_DEMAND: 'Không còn nhu cầu chuyển đổi cây trồng', COST: 'Chi phí chuyển đổi chưa hợp lý',
  EQUIPMENT: 'Phương án thiết bị chưa phù hợp', OTHER: 'Lý do khác' }
const responseActions = { Closed: 'Đã đóng hồ sơ', Reissued: 'Đã phát hành báo giá mới', Reconsult: 'Đã yêu cầu tư vấn lại' }
const packages = { BASIC: 'Basic', STANDARD: 'Standard', PREMIUM: 'Premium' }
const actions = ['Giữ nguyên', 'Điều chỉnh vị trí', 'Thu hồi', 'Thay thế', 'Bổ sung']
const date = value => value?.split('-').reverse().join('/') || 'Chưa đề nghị'
export const cropConversionPath = id => '/app/crop-conversions' + (id ? '/' + id : '')

export function useCropConversion(id) {
  const path = endpoint + '/' + id
  return useApiQuery(path, signal => api.request(path, { signal }), Boolean(id))
}

export function CropConversionZoneAction({ zoneId }) {
  const path = endpoint + '/zones/' + zoneId
  const result = useApiQuery(path, signal => api.request(path + '/eligibility', { signal, toast: false }), Boolean(zoneId))
  const [open, setOpen] = useState(false)
  const scope = result.data
  if (!scope) return null
  if (scope.openRequestId) return <Link className="app-ui-button" to={cropConversionPath(scope.openRequestId)}>Xem yêu cầu chuyển đổi</Link>
  if (scope.hasConflictingRequest) return <span>Khu vực đang có yêu cầu thay đổi thiết bị khác.</span>
  return <>
    <button className="app-ui-button" type="button" onClick={() => setOpen(true)}>Chuyển đổi cây trồng</button>
    {open && <RequestDialog path={path} scope={scope} close={() => setOpen(false)} />}
  </>
}

function RequestDialog({ path, scope, close }) {
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const balance = scope.cropFlex
  async function submit(event) {
    event.preventDefault()
    if (busy) return
    const data = Object.fromEntries(new FormData(event.currentTarget))
    setBusy(true)
    setError('')
    try {
      const id = await api.request(path, { method: 'POST', retry: false, toast: false,
        body: { crop: data.crop, requestedDate: data.requestedDate || null, notes: data.notes } })
      navigate(cropConversionPath(id))
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title="Chuyển đổi cây trồng" closeLabel="Đóng" onClose={close} closeDisabled={busy}>
    <p>{scope.farm} · {scope.zone} · HĐ-{scope.rentalId}</p>
    <p>Cây trồng hiện tại {scope.crop || 'chưa ghi nhận'} · Hết hạn {displayVietnameseTime(scope.endsAt)}</p>
    <CropFlexLimit balance={balance} />
    <DeviceList devices={scope.devices} />
    <form className="management-form" onSubmit={submit}>
      <label>Cây trồng muốn chuyển đổi<input name="crop" required maxLength={150} /></label>
      <label>Ngày mong muốn chuyển đổi<input name="requestedDate" type="date" /></label>
      <label>Nhu cầu hoặc ghi chú<textarea name="notes" maxLength={2000} /></label>
      {error && <p role="alert">{error}</p>}
      <button className="app-ui-button app-ui-button--primary" type="submit" disabled={busy}>
        {busy ? 'Đang gửi…' : 'Gửi yêu cầu'}
      </button>
    </form>
  </ManagementDialog>
}

function CropFlexLimit({ balance }) {
  return <dl className="farm-detail-grid">
    <div><dt>Gói CropFlex</dt><dd>{packages[balance.package] ?? 'Không mua'}</dd></div>
    <div><dt>Hạn mức ban đầu</dt><dd>{formatVnd(balance.limitVnd)}</dd></div>
    <div><dt>Đã sử dụng</dt><dd>{formatVnd(balance.usedVnd)}</dd></div>
    <div><dt>Đang giữ</dt><dd>{formatVnd(balance.heldVnd)}</dd></div>
    <div><dt>Còn khả dụng</dt><dd>{formatVnd(balance.availableVnd)}</dd></div>
  </dl>
}

function DeviceList({ devices }) {
  return <DataTable vietnamese caption="Thiết bị đang thuê" rowKey="setupId" rows={devices}
    columns={[{ key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
      { key: 'monthlyRentVnd', header: 'Đơn giá tháng', render: value => value == null ? 'Chưa đối chiếu được' : formatVnd(value) }]} />
}

function PlanEditor({ detail, reload }) {
  const devices = detail.devices
  const plan = detail.plan
  const saved = plan?.snapshot.input
  const path = endpoint + '/' + detail.request.id
  const catalog = useApiQuery('crop-conversion-catalog',
    signal => api.request('/api/consultations/rental-catalog', { signal }))
  const offices = useApiQuery('crop-conversion-offices:' + detail.request.consultationId,
    async signal => (await api.request('/api/consultations/' + detail.request.consultationId + '/site-visit', { signal })).offices)
  const [lines, setLines] = useState(() => [
    ...devices.map(device => saved?.lines.find(line => line.setupId === device.setupId) ?? { setupId: device.setupId, action: 0 }),
    ...(saved?.lines.filter(line => line.setupId == null) ?? []),
  ])
  const [completionDate, setCompletionDate] = useState(saved?.completionDate ?? detail.request.requestedDate ?? '')
  const [officeCode, setOfficeCode] = useState(saved?.officeCode ?? '')
  const [configureZone, setConfigureZone] = useState(saved?.configureZone ?? false)
  const [notes, setNotes] = useState(saved?.notes ?? '')
  const [price, setPrice] = useState(plan?.snapshot.price ?? null)
  const [dirty, setDirty] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const tripRequired = configureZone || lines.some(line => line.action !== 0)
  function edited() { setDirty(true); setPrice(null) }
  function update(index, values) {
    setLines(previous => previous.map((line, i) => i === index ? { ...line, ...values } : line))
    edited()
  }
  async function onSubmit(event) {
    event.preventDefault()
    const action = event.nativeEvent.submitter?.value ?? 'preview'
    setBusy(true)
    setError('')
    try {
      const input = { completionDate, officeCode: tripRequired ? officeCode : null, configureZone, notes,
          lines: lines.map(line => ({ ...line, productId: line.action >= 3 ? Number(line.productId) : null,
            quantity: line.action === 3 ? 1 : line.action === 4 ? Number(line.quantity) : 0 })) }
      if (action === 'preview') {
        setPrice(await api.request(path + '/preview', { method: 'POST', retry: false, toast: false, body: input }))
      } else if (action === 'save') {
        await api.request(path + '/plan', { method: 'PUT', retry: false, toast: false, body: { expectedVersion: plan?.version ?? 0, input } })
        reload()
      } else if (plan?.status === 'Draft' && !dirty) {
        await api.request(path + '/plan/' + plan.version + '/submit', { method: 'POST', retry: false, toast: false })
        reload()
      }
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  const before = devices.length
  const after = lines.filter(line => line.action <= 1 || line.action === 3).length +
    lines.filter(line => line.action === 4).reduce((count, line) => count + Number(line.quantity || 0), 0)
  return <SectionCard title="Phương án chuyển đổi thiết bị">
    {plan && <p role="status">Phiên bản {plan.version} · {planStatuses[plan.status]}{plan.reviewReason && ' · ' + plan.reviewReason}</p>}
    <p>{detail.request.previousCrop} → {detail.request.requestedCrop} · {before} thiết bị trước chuyển đổi · {after} thiết bị dự kiến sau chuyển đổi</p>
    <ApiState vietnamese {...catalog} /><ApiState vietnamese {...offices} />
    <form className="management-form" onSubmit={onSubmit} onChange={edited}>
      <fieldset disabled={busy}>
        <div className="farm-detail-grid">
          <label>Ngày dự kiến hoàn thành<input type="date" required value={completionDate} onChange={e => setCompletionDate(e.target.value)} /></label>
          {tripRequired && <label>Trụ sở xuất phát<select required value={officeCode} onChange={e => setOfficeCode(e.target.value)}>
            <option value="">Chọn trụ sở</option>
            {offices.data?.map(office => <option value={office.code} key={office.code}>{office.label}</option>)}
          </select></label>}
          <label><input type="checkbox" checked={configureZone} onChange={e => setConfigureZone(e.target.checked)} /> Cấu hình và kiểm thử tại khu vực</label>
        </div>
        {lines.map((line, index) => {
          const device = devices[index]
          const priorProduct = plan?.snapshot.items.find(item => item.newDevice?.productId === Number(line.productId))?.newDevice
          const catalogHasProduct = catalog.data?.some(item => (item.publicContentId ?? item.id) === Number(line.productId))
          return <fieldset key={device?.setupId ?? 'addition-' + index}>
            <legend>{device ? (device.name + ' · ' + device.serial) : 'Thiết bị bổ sung'}</legend>
            <div className="farm-detail-grid">
              {device && <label>Thao tác<select value={line.action} onChange={e => update(index, { action: Number(e.target.value), productId: '' })}>
                {actions.slice(0, 4).map((label, value) => <option key={label} value={value}>{label}</option>)}
              </select></label>}
              {line.action >= 3 && <label>Thiết bị mới<select required value={line.productId ?? ''} onChange={e => update(index, { productId: e.target.value })}>
                <option value="">Chọn thiết bị</option>
                {priorProduct && !catalogHasProduct && <option value={priorProduct.productId}>{priorProduct.name} · {priorProduct.sku} · Hiện ngoài danh mục khả dụng</option>}
                {catalog.data?.map(item => <option key={item.id} value={item.publicContentId ?? item.id}>{item.title}</option>)}
              </select></label>}
              {!device && <>
                <label>Số lượng<input type="number" min="1" max="10000" step="1" required value={line.quantity} onChange={e => update(index, { quantity: e.target.value })} /></label>
                <button type="button" className="app-ui-button" onClick={() => { setLines(lines.filter((_, i) => i !== index)); edited() }}>Bỏ dòng bổ sung</button>
              </>}
              <label>Lý do<input maxLength={2000} value={line.reason ?? ''} onChange={e => update(index, { reason: e.target.value })} /></label>
            </div>
          </fieldset>
        })}
        <button type="button" className="app-ui-button" onClick={() => {
          setLines([...lines, { action: 4, productId: '', quantity: 1 }]); edited()
        }}>Thêm thiết bị bổ sung</button>{' '}
        <label>Ghi chú phương án<textarea maxLength={2000} value={notes} onChange={e => setNotes(e.target.value)} /></label>
        <button type="submit" value="preview" className="app-ui-button">Xem trước chi phí</button>{' '}
        <button type="submit" value="save" className="app-ui-button">Lưu nháp</button>{' '}
        <button type="submit" value="submit" className="app-ui-button app-ui-button--primary" disabled={plan?.status !== 'Draft' || dirty}>Gửi quản trị viên duyệt</button>
      </fieldset>
      {busy && <p role="status">Đang xử lý…</p>}
      {error && <p role="alert">{error}</p>}
      {price && <PlanPrice price={price} />}
    </form>
    {plan && !dirty && <PlanItems snapshot={plan.snapshot} />}
  </SectionCard>
}

function PlanPrice({ price, final = false }) {
  return <dl className="farm-detail-grid" aria-live="polite">
        <div><dt>Giá trị thuê cũ</dt><dd>{formatVnd(price.oldRentalVnd)}</dd></div>
        <div><dt>Giá trị thuê mới</dt><dd>{formatVnd(price.newRentalVnd)}</dd></div>
        <div><dt>Chênh lệch</dt><dd>{formatVnd(price.cost.rentalDifference)}</dd></div>
        <div><dt>Phí di chuyển</dt><dd>{formatVnd(price.roadFeeVnd)}</dd></div>
        <div><dt>Phí kỹ thuật</dt><dd>{formatVnd(price.technicalFeeVnd)}</dd></div>
        <div><dt>CropFlex hỗ trợ</dt><dd>{formatVnd(price.cost.supportAmount)}</dd></div>
        {!final && <div><dt>Khách dự kiến thanh toán</dt><dd>{formatVnd(price.cost.customerPayable)}</dd></div>}
        {!final && <div><dt>Hạn mức dự kiến còn lại</dt><dd>{formatVnd(price.cost.remainingSupportLimit)}</dd></div>}
      </dl>
}

function PlanItems({ snapshot }) {
  return <>
    <p>{snapshot.previousCrop} → {snapshot.requestedCrop} · {snapshot.countBefore} thiết bị trước chuyển đổi · {snapshot.countAfter} thiết bị sau chuyển đổi</p>
    <p>Dự kiến hoàn thành {date(snapshot.input.completionDate)} · Kết thúc kỳ thuê {displayVietnameseTime(snapshot.zoneEndsAt)}</p>
    {snapshot.input.notes && <p>{snapshot.input.notes}</p>}
    <DataTable vietnamese caption="Thiết bị trước và sau chuyển đổi" rows={snapshot.items.map((item, index) => ({ ...item, id: index }))}
      columns={[
        { key: 'before', header: 'Trước chuyển đổi', render: device => device ?
          `${device.name} · ${device.sku} · ${device.serial} · ${formatVnd(device.monthlyRentVnd)}/tháng` : '—' },
        { key: 'action', header: 'Thao tác', render: action => actions[action] },
        { key: 'newDevice', header: 'Sau chuyển đổi', render: (device, item) => device ?
          `${item.quantity} × ${device.name} · ${device.sku} · ${formatVnd(device.monthlyRentVnd)}/tháng`
          : item.before && item.action <= 1 ? `${item.before.serial} · ${formatVnd(item.before.monthlyRentVnd)}/tháng` : '—' },
        { key: 'reason', header: 'Lý do' },
      ]} />
    <p>Hạn mức khả dụng trước báo giá {formatVnd(snapshot.availableBeforeVnd)} · Gói {packages[snapshot.enrollment?.packageCode] ?? 'Không mua'}</p>
    {snapshot.road && <p>Di chuyển một chiều từ {snapshot.road.office} · {(snapshot.road.distanceMeters / 1000).toLocaleString('vi-VN')} km · Bảng giá {snapshot.road.tariff.version}</p>}
  </>
}

function ConversionDecisions({ detail, reload }) {
  const { request, plan, estimate, result, canReviewPlan, canConfirmEstimate, canCancel, canResolveDecline,
    canPublishResult, canConfirmResult, canReissueSettlement, canResumeExecution } = detail
  const [dialog, setDialog] = useState(null)
  const [agreed, setAgreed] = useState(false)
  const [reason, setReason] = useState('')
  const [category, setCategory] = useState('')
  const [completionDate, setCompletionDate] = useState('')
  const [reissuePrice, setReissuePrice] = useState(null)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const renewal = request.status === 'EstimateExpired' || canResolveDecline
  async function apply(suffix, body) {
    setBusy(true)
    setError('')
    try {
      await api.request(endpoint + '/' + request.id + suffix, { method: 'POST', body, retry: false, toast: false })
      setDialog(null)
      setAgreed(false)
      reload()
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  function open(kind) {
    setError(''); setReason(''); setCategory('')
    setReissuePrice(null)
    setCompletionDate(estimate?.snapshot.plan.input.completionDate ?? '')
    setDialog(kind)
  }
  const reissueInput = () => ({ version: plan.version, approve: true, estimateVersion: estimate.version, completionDate })
  async function previewReissue() {
    setBusy(true)
    setError('')
    try {
      setReissuePrice(await api.request(endpoint + '/' + request.id + '/estimate/reissue-preview',
        { method: 'POST', body: reissueInput(), retry: false, toast: false }))
    } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  function submitDialog(event) {
    event.preventDefault()
    if (dialog === 'return') void apply('/plan/review', { version: plan.version, approve: false, reason })
    if (dialog === 'cancel') void apply('/cancel', { reason, expectedStatus: request.status, estimateVersion: estimate?.version })
    if (dialog === 'decline') void apply('/estimate/decline', { version: estimate.version, sha256: estimate.sha256, category, reason })
    if (dialog === 'reconsult') void apply('/estimate/reconsult', { version: estimate.version, note: reason })
    if (dialog === 'renew' && reissuePrice) void apply('/plan/review', { ...reissueInput(), expectedPrice: reissuePrice })
    if (dialog === 'result') void apply('/result', { version: estimate.version, sha256: estimate.sha256,
      note: reason.trim(), expectedResultVersion: result?.version })
    if (dialog === 'resume') void apply('/execution/resume', { estimateVersion: estimate.version, note: reason.trim() })
  }
  const dialogTitle = { return: 'Trả lại phương án', cancel: canResolveDecline ? 'Đóng hồ sơ' : 'Hủy yêu cầu chuyển đổi',
    decline: 'Từ chối báo giá', reconsult: 'Yêu cầu tư vấn lại', renew: 'Phát hành báo giá mới',
    resume: 'Tiếp tục công tác chuyển đổi', result: request.status === 'AwaitingSettlement' ? 'Chốt quyết toán chuyển đổi'
      : canReissueSettlement ? 'Phát hành lại quyết toán' : 'Ghi nhận kết quả chuyển đổi' }[dialog]
  return <>
    {canResumeExecution && <SectionCard title="Xử lý ngoại lệ">
      <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy} onClick={() => open('resume')}>Tiếp tục xử lý</button>
    </SectionCard>}
    {(result || canPublishResult) && <SectionCard title="Kết quả chuyển đổi cây trồng">
      {result && <dl className="farm-detail-grid">
        <div><dt>Phiên bản quyết toán</dt><dd>{result.version}</dd></div>
        <div><dt>Cây trồng sau chuyển đổi</dt><dd>{result.snapshot.requestedCrop}</dd></div>
        <div><dt>Kết quả thực hiện</dt><dd>{result.snapshot.note}</dd></div>
        <div><dt>Phải thanh toán</dt><dd>{formatVnd(result.snapshot.customerPayableVnd)}</dd></div>
        <div><dt>{result.completedAt ? 'Hỗ trợ đã sử dụng' : 'Hỗ trợ dự kiến ghi nhận'}</dt><dd>{formatVnd(result.snapshot.supportUsedVnd)}</dd></div>
        {result.completedAt && <div><dt>Có hiệu lực từ</dt><dd>{displayVietnameseTime(result.completedAt)}</dd></div>}
      </dl>}
      {result?.snapshot.price && <PlanPrice price={result.snapshot.price} final />}
      {result?.snapshot.rentalDecreaseVnd > 0 &&
        <p>Chênh lệch tiền thuê giảm cần đối chiếu {formatVnd(result.snapshot.rentalDecreaseVnd)}.</p>}
      {result?.snapshot.devices?.length > 0 && <ul>{result.snapshot.devices.map(device =>
        <li key={device.stockSerialId}>{device.name} · {device.sku} · số sê-ri {device.serial}</li>)}</ul>}
      {result?.snapshot.actions?.length > 0 && <ul>{result.snapshot.actions.map(action =>
        <li key={action.setupId}>Thiết bị #{action.setupId} · {action.note}
          {action.latitude != null && ' · ' + action.latitude + ', ' + action.longitude}</li>)}</ul>}
      {canPublishResult && <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy}
        onClick={() => open('result')}>{request.status === 'AwaitingSettlement' ? 'Chốt quyết toán chuyển đổi' : 'Ghi nhận kết quả chuyển đổi'}</button>}
      {canReissueSettlement && <button type="button" className="app-ui-button" disabled={busy}
        onClick={() => open('result')}>Phát hành lại quyết toán</button>}
      {result && canConfirmResult && <form className="management-form" onSubmit={event => {
        event.preventDefault()
        if (agreed) void apply('/result/confirm', { version: result.version, sha256: result.sha256, agreed })
      }}>
        <label className="management-check"><input type="checkbox" checked={agreed} onChange={e => setAgreed(e.target.checked)} />
          Tôi đồng ý với kết quả chuyển đổi đã ghi nhận.</label>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy || !agreed}>Xác nhận kết quả</button>
      </form>}
    </SectionCard>}
    {plan && !detail.canEditPlan && <SectionCard title={'Phương án chuyển đổi · Phiên bản ' + plan.version}>
      <StatusBadge status={plan.status} label={planStatuses[plan.status]} />
      {plan.reviewReason && <p>{plan.reviewReason}</p>}
      <PlanItems snapshot={plan.snapshot} />
      <PlanPrice price={plan.snapshot.price} />
      {canReviewPlan && <div>
        <button className="app-ui-button app-ui-button--primary" type="button" disabled={busy}
          onClick={() => renewal ? open('renew') : apply('/plan/review', { version: plan.version, approve: true })}>
          {canResolveDecline ? 'Báo giá lại' : renewal ? 'Phát hành báo giá mới' : 'Duyệt và phát hành báo giá'}</button>{' '}
        <button className="app-ui-button" type="button" disabled={busy} onClick={() => open(canResolveDecline ? 'reconsult' : 'return')}>
          {canResolveDecline ? 'Yêu cầu tư vấn lại' : 'Trả lại AE'}</button>
      </div>}
    </SectionCard>}
    {estimate && <SectionCard title={'Báo giá dự kiến · Phiên bản ' + estimate.version}>
      <EstimateDetails estimate={estimate} />
      <p>Hạn mức CropFlex giữ theo báo giá {formatVnd(estimate.status === 'Offered' || estimate.status === 'Accepted'
        ? estimate.snapshot.plan.price.cost.supportAmount : 0)}</p>
      {estimate.installationRequestId && <p>Hồ sơ thực hiện #{estimate.installationRequestId} · {statuses[request.status]}</p>}
      {canConfirmEstimate && <><form className="management-form" onSubmit={event => {
        event.preventDefault()
        if (agreed) void apply('/estimate/confirm', { version: estimate.version, sha256: estimate.sha256, agreed })
      }}>
        <label className="management-check"><input type="checkbox" checked={agreed} onChange={e => setAgreed(e.target.checked)} />
          {estimate.snapshot.consent}</label>
        <button className="app-ui-button app-ui-button--primary" type="submit" disabled={!agreed || busy}>Xác nhận báo giá dự kiến</button>
      </form>
      <button className="app-ui-button" type="button" disabled={busy} onClick={() => open('decline')}>Từ chối báo giá</button></>}
    </SectionCard>}
    {canCancel && <button className="app-ui-button" type="button" disabled={busy} onClick={() => open('cancel')}>
      {canResolveDecline ? 'Đóng hồ sơ' : 'Hủy yêu cầu'}</button>}
    {detail.estimateHistory?.length > 1 && <SectionCard title="Lịch sử báo giá">
      {detail.estimateHistory.filter(item => item.version !== estimate?.version).map(item =>
        <details key={item.version}><summary>Phiên bản {item.version} · {estimateStatuses[item.status]}</summary><EstimateDetails estimate={item} /></details>)}
    </SectionCard>}
    {detail.planHistory?.length > 1 && <SectionCard title="Lịch sử phương án">
      {detail.planHistory.filter(item => item.version !== plan?.version).map(item =>
        <details key={item.version}><summary>Phiên bản {item.version} · {planStatuses[item.status]}</summary>
          {item.reviewReason && <p>{item.reviewReason}</p>}<PlanItems snapshot={item.snapshot} /><PlanPrice price={item.snapshot.price} />
        </details>)}
    </SectionCard>}
    {!dialog && busy && <p role="status">Đang xử lý…</p>}
    {!dialog && error && <p role="alert">{error}</p>}
    {dialog && <ManagementDialog title={dialogTitle}
      closeLabel="Đóng" closeDisabled={busy} onClose={() => { if (!busy) setDialog(null) }}>
      <form className="management-form" onSubmit={submitDialog}>
        {dialog === 'decline' && <label>Nhóm lý do<select required value={category} onChange={e => setCategory(e.target.value)}>
          <option value="">Chọn nhóm lý do</option>
          {Object.entries(declineCategories).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
        </select></label>}
        {dialog === 'renew' ? <>
          <label>Ngày dự kiến hoàn tất<input type="date" required value={completionDate} disabled={busy}
            onChange={e => { setCompletionDate(e.target.value); setReissuePrice(null) }} /></label>
          <button type="button" className="app-ui-button" disabled={busy || !completionDate} onClick={previewReissue}>Tính lại chi phí</button>
          {reissuePrice && <PlanPrice price={reissuePrice} />}
        </>
          : <label>{dialog === 'decline' ? 'Giải thích chi tiết' : dialog === 'reconsult' ? 'Nội dung cần tư vấn lại'
            : dialog === 'result' ? 'Kết quả thực hiện' : 'Lý do'}
            <textarea required maxLength={2000} value={reason} onChange={e => setReason(e.target.value)} /></label>}
        {error && <p role="alert">{error}</p>}
        <button type="submit" className="app-ui-button app-ui-button--primary"
          disabled={busy || (dialog === 'renew' ? !reissuePrice : !reason.trim()) || dialog === 'decline' && !category}>
          {busy ? 'Đang xử lý…' : dialog === 'return' ? 'Trả lại AE'
            : dialog === 'cancel' ? (canResolveDecline ? 'Xác nhận đóng hồ sơ' : 'Xác nhận hủy') : dialogTitle}
        </button>
      </form>
    </ManagementDialog>}
  </>
}

const paymentLabels = { CREATING: 'Đang tạo giao dịch', PENDING: 'Chờ thanh toán', SUCCEEDED: 'Đã thanh toán',
  FAILED: 'Giao dịch đã đóng', RECONCILIATION_REQUIRED: 'Cần đối soát' }

function CropSettlementPayments({ detail, reload }) {
  const path = endpoint + '/' + detail.request.id
  const payments = useApiQuery(path + '/payments', signal => api.request(path + '/payments', { signal }), true, 5000)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const current = payments.data?.[0]
  const canCreate = detail.canPay && payments.data && (!current || current.status === 'FAILED')
  async function update(suffix) {
    setBusy(true); setError('')
    try {
      await api.request(path + '/payments/' + suffix, { method: 'POST', retry: false, toast: false })
    } catch (e) { setError(e.message) }
    finally { setBusy(false); payments.reload(); reload() }
  }
  async function download(version) {
    setError('')
    try {
      const pdf = await api.request(path + '/settlements/' + version + '/pdf', { responseType: 'blob' })
      const url = URL.createObjectURL(pdf)
      const link = document.createElement('a')
      link.href = url
      link.download = 'chuyen-cay-' + detail.request.id + '-v' + version + '.pdf'
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (e) { setError(e.message) }
  }
  return <SectionCard title="Thanh toán và chứng từ">
    {error && <p role="alert">{error}</p>}
    <ApiState vietnamese {...payments} />
    {canCreate && <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy}
      onClick={() => update('checkout')}>Tạo giao dịch PayOS</button>}
    {detail.canPay && current?.status === 'PENDING' && current.checkoutUrl &&
      <a className="app-ui-button app-ui-button--primary" href={current.checkoutUrl} target="_blank" rel="noreferrer">Thanh toán qua PayOS</a>}
    {current && ['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'].includes(current.status) &&
      <button type="button" className="app-ui-button" disabled={busy}
        onClick={() => update(current.orderCode + '/reconcile')}>Kiểm tra giao dịch</button>}
    {current && <dl className="farm-detail-grid">
      <div><dt>Mã giao dịch</dt><dd>{current.orderCode}</dd></div>
      <div><dt>Số tiền</dt><dd>{formatVnd(current.amountVnd)}</dd></div>
      <div><dt>Trạng thái thanh toán</dt><dd>{paymentLabels[current.status] ?? 'Không xác định'}</dd></div>
    </dl>}
    {payments.data?.length > 1 && <details>
      <summary>Giao dịch trước</summary>
      <ul>{payments.data.slice(1).map(row => <li key={row.orderCode}>
        {row.orderCode} · {formatVnd(row.amountVnd)} · {paymentLabels[row.status] ?? 'Không xác định'}
      </li>)}</ul>
    </details>}
    {detail.result?.snapshot.customerPayableVnd === 0 && <p>Số tiền phải trả 0 VNĐ.</p>}
    {(detail.settlementHistory ?? []).map(row => <p key={row.version}>
      Phiên bản {row.version} · {displayVietnameseTime(row.publishedAt)} · {formatVnd(row.snapshot.customerPayableVnd)}
      {row.acceptedAt && ' · Đã xác nhận'}
      {row.pdfSha256 && <> · <button type="button" className="app-ui-button" onClick={() => download(row.version)}>Tải chứng từ PDF</button></>}
    </p>)}
  </SectionCard>
}

function EstimateDetails({ estimate }) {
  return <>
    <StatusBadge status={estimate.status} label={estimateStatuses[estimate.status]} />
    <p>Phương án phiên bản {estimate.snapshot.planVersion} · Xác nhận trước {displayVietnameseTime(estimate.snapshot.expiresAt)}</p>
    {estimate.acceptedAt && <p>Đã xác nhận lúc {displayVietnameseTime(estimate.acceptedAt)}</p>}
    {estimate.declineCategory && <p>{declineCategories[estimate.declineCategory]} · {displayVietnameseTime(estimate.declinedAt)}</p>}
    {estimate.closeReason && <p>{estimate.closeReason}</p>}
    {estimate.responseAction && <p>{responseActions[estimate.responseAction]} · {displayVietnameseTime(estimate.responseAt)}</p>}
    {estimate.responseNote && <p>{estimate.responseNote}</p>}
    <PlanItems snapshot={estimate.snapshot.plan} />
    <PlanPrice price={estimate.snapshot.plan.price} />
  </>
}

function Boundaries({ detail }) {
  const row = detail.request
  const farm = useMemo(() => ({ name: row.farm, boundary: detail.farmBoundary }), [row.farm, detail.farmBoundary])
  const zones = useMemo(() => [{ id: row.zoneId, name: row.zone, boundary: detail.zoneBoundary }],
    [row.zoneId, row.zone, detail.zoneBoundary])
  const nodes = useMemo(() => detail.devices.map(item => ({ ...item, zoneId: row.zoneId })), [detail.devices, row.zoneId])
  if (!detail.farmBoundary && !detail.zoneBoundary) return <p>Chưa ghi nhận ranh giới vận hành.</p>
  return <FarmZoneMap farm={farm} zones={zones} nodes={nodes} selectedZoneId={row.zoneId} acceptance />
}

export function CropConversionSurveyEditor({ detail, row, draft, editorHandle, processingVersion, channel, canSubmit, onSubmitted }) {
  const [saved, setSaved] = useState(draft)
  const [dirty, setDirty] = useState(false)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const formRef = useRef(null)
  const saving = useRef(false)
  const path = '/api/consultations/' + row.id + '/online-report'
  const original = draft?.content
  const originalZone = original?.zones?.[0]
  useImperativeHandle(editorHandle, () => ({ dirty, busy, saveDraft: () => save(false) }))
  async function save(send) {
    if (saving.current || !formRef.current) return false
    saving.current = true
    const fields = Object.fromEntries(new FormData(formRef.current))
    const source = fields.verification
    const content = {
      ...original, farmName: detail.request.farm, address: row.farmLocation || detail.request.farm,
      areaUnit: 'ha', verification: source, crop: detail.request.requestedCrop,
      description: fields.farmCondition, monitoringNeeds: fields.monitoring, draftEditor: null,
      zones: [{ ...originalZone, key: saved?.content?.zones[0]?.key ?? crypto.randomUUID(),
        name: detail.request.zone, crop: detail.request.requestedCrop, power: fields.power,
        powerNotes: fields.powerNotes, terrain: fields.terrain, growth: fields.growth,
        description: fields.zoneCondition, cropCondition: fields.cropCondition, notes: fields.notes,
        verification: source, monitoring: [], deviceRecommendations: [] }],
    }
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const next = await api.request(path + '/draft', { method: 'PUT', retry: false, toast: false,
        body: { expectedVersion: saved?.version ?? 0, expectedProcessingVersion: processingVersion, content } })
      setSaved(next)
      setDirty(false)
      if (send) {
        await api.request(path + '/submit', { method: 'POST', retry: false, toast: false,
          body: { expectedVersion: next.version, expectedProcessingVersion: processingVersion } })
        onSubmitted()
      } else setNotice('Đã lưu bản nháp.')
      return true
    } catch (e) {
      setError(e.message)
      return false
    } finally {
      saving.current = false
      setBusy(false)
    }
  }
  return <SectionCard title="Khảo sát chuyển đổi cây trồng">
    <p>{detail.request.farm} · {detail.request.zone} · {detail.request.previousCrop} → {detail.request.requestedCrop}</p>
    <Boundaries detail={detail} />
    <form className="management-form" ref={formRef} onSubmit={event => {
      event.preventDefault()
      void save(event.nativeEvent.submitter?.value === 'send')
    }} onChange={() => setDirty(true)}>
      <div className="farm-detail-grid">
        <label>Nguồn thông tin<select name="verification" defaultValue={original?.verification ?? 'CUSTOMER'}>
          <option value="CUSTOMER">Khách hàng cung cấp</option>
          <option value="ESTIMATED">Dự kiến</option>
          <option value="UNVERIFIED">Chưa xác minh</option>
          {channel === 'ON_SITE' && <option value="ON_SITE_OBSERVED">Quan sát tại vườn</option>}
        </select></label>
        <label>Tình trạng trang trại<textarea name="farmCondition" required defaultValue={original?.description} /></label>
        <label>Nhu cầu giám sát<textarea name="monitoring" required defaultValue={original?.monitoringNeeds} /></label>
        <label>Giai đoạn cây trồng mới<input name="growth" required defaultValue={originalZone?.growth} /></label>
        <label>Mô tả khu vực<textarea name="zoneCondition" required defaultValue={originalZone?.description} /></label>
        <label>Tình trạng canh tác<textarea name="cropCondition" required defaultValue={originalZone?.cropCondition} /></label>
        <label>Nguồn điện<select name="power" defaultValue={originalZone?.power ?? 'UNKNOWN'}>
          <option value="UNKNOWN">Chưa ghi nhận</option><option value="GRID">Có điện lưới</option><option value="NO_GRID">Không có điện lưới</option>
        </select></label>
        <label>Ghi chú nguồn điện<input name="powerNotes" defaultValue={originalZone?.powerNotes} /></label>
        <label>Địa hình<input name="terrain" defaultValue={originalZone?.terrain} /></label>
        <label>Ghi chú kỹ thuật<textarea name="notes" required defaultValue={originalZone?.notes} /></label>
      </div>
      {notice && <p role="status">{notice}</p>}
      {error && <p role="alert">{error}</p>}
      <div>
        <button type="submit" className="app-ui-button" value="draft" formNoValidate disabled={busy}>Lưu bản nháp</button>{' '}
        <button type="submit" className="app-ui-button app-ui-button--primary" value="send" disabled={busy || !canSubmit}>Gửi quản trị viên duyệt</button>
      </div>
    </form>
  </SectionCard>
}

export function RentalCropConversionLinks({ contractId }) {
  const query = useApiQuery('contract-crop-conversions:' + contractId,
    signal => api.request(endpoint, { signal, query: { electronicRentalId: contractId } }), Boolean(contractId))
  if (!query.data?.length && !query.error) return null
  return <SectionCard title="Chuyển đổi cây trồng của hợp đồng">
    <ApiState vietnamese {...query} />
    <ul>{(query.data ?? []).map(row => <li key={row.id}>
      <Link to={cropConversionPath(row.id)}>Chuyển cây #{row.id} · {row.zone}</Link>
      {' · '}{row.requestedCrop} · {statuses[row.status] ?? 'Không xác định'}
    </li>)}</ul>
  </SectionCard>
}

export default function CropConversionsPage() {
  const { id } = useParams()
  const { can } = useAuth()
  const path = endpoint + (id ? '/' + id : '')
  const result = useApiQuery(path, signal => api.request(path, { signal }), true, id ? 5000 : undefined)
  const detail = id ? result.data : null
  const row = detail?.request
  const columns = [
    { key: 'id', header: 'Mã yêu cầu', render: value => <Link to={cropConversionPath(value)}>#{value}</Link> },
    { key: 'farm', header: 'Trang trại' },
    { key: 'zone', header: 'Khu vực' },
    { key: 'requestedCrop', header: 'Cây trồng mới' },
    { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={statuses[value]} /> },
  ]
  return <div className="app-ui">
    {id && <Breadcrumb parents={[{ to: cropConversionPath(), label: 'Chuyển đổi cây trồng' }]} current={'Yêu cầu #' + id} />}
    <PageHeader title={id ? 'Chi tiết chuyển đổi cây trồng #' + id : 'Chuyển đổi cây trồng'} />
    <ApiState vietnamese {...result} />
    {row && <SectionCard title={row.farm + ' · ' + row.zone} actions={<StatusBadge status={row.status} label={statuses[row.status]} />}>
      <dl className="farm-detail-grid">
        <div><dt>Cây trồng trước chuyển đổi</dt><dd>{row.previousCrop}</dd></div>
        <div><dt>Cây trồng đề nghị</dt><dd>{row.requestedCrop}</dd></div>
        {row.requestedDate && <div><dt>Ngày chuyển đổi đề nghị</dt><dd>{date(row.requestedDate)}</dd></div>}
        {row.notes && <div><dt>Ghi chú</dt><dd>{row.notes}</dd></div>}
        {row.cancellationReason && <div><dt>Lý do hủy</dt><dd>{row.cancellationReason}</dd></div>}
        {detail.executionDeadlineAt && row.status !== 'Exception' &&
          <div><dt>Hạn xử lý</dt><dd>{displayVietnameseTime(detail.executionDeadlineAt)}</dd></div>}
      </dl>
      {detail.executionIssue && <p role="alert">{detail.executionIssue}</p>}
      {!!row.electronicRentalId && can(PERMISSIONS.RENTALS_VIEW) &&
        <p><Link to={'/app/rental-contracts/electronic/' + row.electronicRentalId}>Hợp đồng điện tử HĐ-{row.electronicRentalId}</Link></p>}
      {can(PERMISSIONS.CONSULTATIONS_VIEW) && <Link to={'/app/consultations/' + row.consultationId}>Xem hồ sơ tư vấn #{row.consultationId}</Link>}
      {detail.engineerName && <p>AE phụ trách · {detail.engineerName}</p>}
      {detail.reconsultationNote && <p>Nội dung tư vấn lại · {detail.reconsultationNote}</p>}
      {detail.approvedSurveyReportId && <p><Link to={`/app/consultations/${row.consultationId}/survey/${detail.approvedSurveyReportId}`}>Xem báo cáo khảo sát đã duyệt</Link></p>}
      {detail.canSchedule && <p><Link className="app-ui-button app-ui-button--primary"
        to={'/app/installation-requests/' + detail.estimate.installationRequestId}>Lập lịch và phân công KTV</Link></p>}
      {detail.installationJobId && can(PERMISSIONS.INSTALLATIONS_REVIEW) && <p>
        <Link to={'/app/installation-jobs/' + detail.installationJobId}>Theo dõi công tác KTV</Link></p>}
      {detail.installationJobId && can(PERMISSIONS.INSTALLATIONS_CONFIRM) && detail.canOpenAcceptance && <p>
        <Link to={'/app/installation-jobs/' + detail.installationJobId + '/acceptance'}>Mở trang nghiệm thu</Link></p>}
    </SectionCard>}
    {detail && <>
      {(detail.result || detail.canPublishResult) && <ConversionDecisions key={row.id + ':' + row.status}
        detail={detail} reload={result.reload} />}
      {detail.result && (can(PERMISSIONS.INSTALLATIONS_CONFIRM) || can(PERMISSIONS.INSTALLATIONS_REVIEW)) &&
        <CropSettlementPayments detail={detail} reload={result.reload} />}
      <SectionCard title="Ranh giới đang vận hành"><Boundaries detail={detail} /></SectionCard>
      <SectionCard title="Thiết bị đang thuê"><DeviceList devices={detail.devices} /></SectionCard>
      <SectionCard title="Quyền lợi và lịch sử CropFlex">
        <CropFlexLimit balance={detail.cropFlex} />
        <DataTable vietnamese caption="Lịch sử CropFlex" rows={detail.history} rowKey={item => item.requestId + ':' + item.quoteVersion}
          columns={[{ key: 'requestId', header: 'Yêu cầu' }, { key: 'quoteVersion', header: 'Phiên bản' },
            { key: 'amountVnd', header: 'Số tiền', render: value => formatVnd(value) },
            { key: 'releasedAmountVnd', header: 'Phần đã giải phóng', render: value => value ? formatVnd(value) : '—' },
            { key: 'status', header: 'Trạng thái', render: value => ({ Held: 'Đang giữ', Released: 'Đã giải phóng', Consumed: 'Đã sử dụng' })[value] }]} />
      </SectionCard>
      {detail.canEditPlan && <PlanEditor key={row.id + ':' + (detail.plan?.version ?? 0)} detail={detail} reload={result.reload} />}
      {!detail.result && !detail.canPublishResult && <ConversionDecisions key={row.id + ':' + (detail.estimate?.version ?? 0)}
        detail={detail} reload={result.reload} />}
    </>}
    {!id && result.data && <DataTable vietnamese caption="Yêu cầu chuyển đổi cây trồng" clientPageSize={10} columns={columns} rows={result.data} />}
  </div>
}
