import { useState } from 'react'
import ApiState from '../../../shared/components/ApiState'
import { DataTable, SectionCard } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { formatVnd } from '../../../shared/utils/display'
import { endpoint, planStatuses, actions } from '../constants/cropConversion.js'
import { PlanPrice, PlanItems } from './ConversionPlanPrice.jsx'

export function DeviceList({ devices }) {
  return <DataTable vietnamese caption="Thiết bị đang thuê" rowKey="setupId" rows={devices}
    columns={[{ key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
      { key: 'monthlyRentVnd', header: 'Đơn giá tháng', render: value => value == null ? 'Chưa đối chiếu được' : formatVnd(value) }]} />
}

export function PlanEditor({ detail, reload }) {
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
