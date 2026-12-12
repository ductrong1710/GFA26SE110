import { useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { SectionCard, StatusBadge } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import { endpoint, statuses, planStatuses, estimateStatuses, declineCategories } from '../constants/cropConversion.js'
import { PlanPrice, PlanItems, EstimateDetails } from './ConversionPlanPrice.jsx'

export function ConversionDecisions({ detail, reload }) {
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
        {result.snapshot.supportUsedVnd > 0 && <div><dt>{result.completedAt ? 'Hỗ trợ đã sử dụng' : 'Hỗ trợ dự kiến ghi nhận'}</dt><dd>{formatVnd(result.snapshot.supportUsedVnd)}</dd></div>}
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
      {estimate.snapshot.plan.price.cost.supportAmount > 0 && <p>Hạn mức CropFlex giữ theo báo giá {formatVnd(
        estimate.status === 'Offered' || estimate.status === 'Accepted' ? estimate.snapshot.plan.price.cost.supportAmount : 0)}</p>}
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
