import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { technicalFee } from '../utils/technicalFee'
import { showToast } from '../../../shared/utils/toast'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import PricingVersionHistory, { pricingChangeSummary } from './PricingVersionHistory'
import { DataTable, SectionCard } from '../../../shared/ui'

const endpoint = '/api/admin/technical-fee-policies'
const items = [
  ['removalUnitPriceVnd', 'Tháo thiết bị', 'Thiết bị', 'thiết bị', 2],
  ['installationUnitPriceVnd', 'Lắp đặt thiết bị', 'Thiết bị', 'thiết bị', 3],
  ['relocationUnitPriceVnd', 'Di dời thiết bị', 'Thiết bị', 'thiết bị', 1],
  ['configurationUnitPriceVnd', 'Cấu hình thiết bị', 'Khu vực', 'Khu vực', 1],
]
const money = value => value.toLocaleString('vi-VN') + ' VNĐ'

function RatesTable({ rates, previous, caption }) {
  const rows = items.map(([id, name, unit]) => ({
    id, name, unit, current: money(previous ? previous[id] : rates[id]),
    changed: previous && rates[id] !== previous[id] ? money(rates[id]) : '—',
  }))
  return <DataTable vietnamese className="technical-fee-rates" caption={caption} rows={rows} columns={[
    { key: 'name', header: 'Hạng mục' },
    { key: 'unit', header: 'Đơn vị tính' },
    { key: 'current', header: previous ? 'Đơn giá cũ' : 'Đơn giá', align: 'end' },
    ...(previous ? [{ key: 'changed', header: 'Đơn giá mới', align: 'end' }] : []),
  ]} />
}

function example(rates) {
  try { return technicalFee(items.map(([key]) => rates[key]), items.map(item => item[4])) }
  catch (error) {
    if (!(error instanceof RangeError)) throw error
    return null
  }
}

function TechnicalFeeEditor({ policy, latest, reload, close, saved }) {
  const [baseline, setBaseline] = useState(policy)
  const [values, setValues] = useState(policy.rates)
  const [reason, setReason] = useState('')
  const [confirming, setConfirming] = useState(false)
  const [discarding, setDiscarding] = useState(false)
  const [pending, setPending] = useState(false)
  const [failure, setFailure] = useState(null)
  const [fieldErrors, setFieldErrors] = useState({})
  const changed = reason !== '' || items.some(([key]) => String(values[key]) !== String(baseline.rates[key]))
  const errors = Object.fromEntries(items.flatMap(([key]) => /^\d+$/.test(String(values[key])) &&
    Number.isSafeInteger(Number(values[key])) ? [] : [[key, 'Nhập số nguyên VNĐ không âm trong giới hạn hệ thống.']]))
  const valid = Object.keys(errors).length === 0
  const rates = Object.fromEntries(items.map(([key]) => [key, Number(values[key])]))
  const originalTotal = example(baseline.rates)
  const nextTotal = valid ? example(rates) : null
  const blocked = pending || confirming || discarding
  const canSave = valid && reason.trim().length > 0 && reason.trim().length <= 500 && failure?.status !== 409
  function cancel() {
    if (!pending) changed ? setDiscarding(true) : close()
  }
  async function save() {
    if (pending || !canSave) return
    setPending(true)
    setFailure(null)
    setFieldErrors({})
    try {
      const result = await api.request(endpoint + '/current', {
        method: 'PUT', retry: false, toast: false,
        body: { expectedVersion: baseline.id, ...rates, changeReason: reason.trim() },
      })
      saved(result.id === baseline.id)
    } catch (error) {
      setFailure(error)
      setConfirming(false)
      const fields = Array.isArray(error.errors) ? error.errors : []
      setFieldErrors(Object.fromEntries(fields.map(field => [field.field ?? field.propertyName, field.message])))
      if (error.status === 409) reload()
    } finally { setPending(false) }
  }

  return <ManagementDialog title="Chỉnh sửa biểu phí kỹ thuật" onClose={cancel} closeDisabled={pending}>
    <form className="management-form" noValidate onSubmit={event => {
      event.preventDefault()
      if (canSave && !blocked) setConfirming(true)
    }}>
      <fieldset disabled={blocked}><legend>Đơn giá</legend>
        {items.map(([key, name, , labelUnit]) => {
          const error = errors[key] || fieldErrors[key]
          return <label key={key}>Phí {name.toLocaleLowerCase('vi-VN')} (VNĐ/{labelUnit})
            <input type="text" inputMode="numeric" required value={values[key]} aria-invalid={Boolean(error)}
              aria-describedby={error ? key + '-error' : undefined} onChange={event => {
                setValues(previous => ({ ...previous, [key]: event.target.value }))
                setFieldErrors(previous => ({ ...previous, [key]: undefined }))
              }} />
            {error && <span id={key + '-error'} className="management-error">{error}</span>}
          </label>
        })}
      </fieldset>
      <label>Lý do thay đổi *
        <textarea required maxLength={500} value={reason} disabled={blocked}
          onChange={event => {
            setReason(event.target.value)
            setFieldErrors(previous => ({ ...previous, changeReason: undefined }))
          }} />
        {fieldErrors.changeReason && <span className="management-error">{fieldErrors.changeReason}</span>}
      </label>
      {valid && <>
        <RatesTable caption="Xem trước biểu phí kỹ thuật" rates={rates} previous={baseline.rates} />
        <p>Ví dụ tháo 2 thiết bị, lắp 3 thiết bị, di dời 1 thiết bị và cấu hình 1 khu vực.</p>
        <dl className="technical-fee-preview">
          <div><dt>Tổng phí hiện hành</dt><dd>{originalTotal === null ? 'Vượt giới hạn' : money(originalTotal)}</dd></div>
          <div><dt>Tổng phí xem trước</dt><dd>{nextTotal === null ? 'Vượt giới hạn' : money(nextTotal)}</dd></div>
          {originalTotal !== null && nextTotal !== null && <div><dt>Chênh lệch</dt><dd>{money(nextTotal - originalTotal)}</dd></div>}
        </dl>
      </>}
      {failure && <p role="alert">{failure.message}</p>}
      {failure?.status === 409 && <>
        {latest && latest.id !== baseline.id ? <>
          <strong>Phiên bản hiện hành {latest.versionCode}</strong>
          <RatesTable rates={latest.rates} caption="Biểu phí kỹ thuật mới nhất" />
          <button className="app-ui-button" type="button" onClick={() => {
            setBaseline(latest)
            setFailure(null)
          }}>Dùng phiên bản mới để đối chiếu</button>
        </> : <button className="app-ui-button" type="button" onClick={reload}>Tải biểu phí mới nhất</button>}
      </>}
      {confirming && <p role="status">Biểu phí mới có hiệu lực sau khi lưu. Những phiên bản trước được giữ trong lịch sử.</p>}
      {discarding && <p role="status">Hủy các thay đổi chưa lưu?</p>}
      <div className="management-actions">
        {discarding ? <>
          <button type="button" className="app-ui-button" onClick={() => setDiscarding(false)}>Tiếp tục chỉnh sửa</button>
          <button type="button" className="app-ui-button" onClick={close}>Bỏ thay đổi</button>
        </> : <>
          <button type="button" className="app-ui-button" disabled={pending}
            onClick={confirming ? () => setConfirming(false) : cancel}>{confirming ? 'Quay lại' : 'Hủy'}</button>
          {confirming ? <button type="button" className="app-ui-button app-ui-button--primary"
            disabled={pending} onClick={save}>Xác nhận áp dụng</button>
            : <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!canSave}>Lưu thay đổi</button>}
        </>}
      </div>
    </form>
  </ManagementDialog>
}

export default function TechnicalFees({ enabled }) {
  const query = useApiQuery('technical-fee-policies', signal => api.request(endpoint, { signal }), enabled)
  const versions = query.data ?? []
  const active = versions[0]
  const historyFields = items.map(([id, label, unit]) => ({ id, label, unit: 'VNĐ/' + unit, read: version => version.rates[id] }))
  const [editing, setEditing] = useState(null)
  const [detail, setDetail] = useState(null)
  return <>
    <SectionCard title="Biểu phí kỹ thuật hiện hành" actions={active && <button type="button"
      className="app-ui-button app-ui-button--primary" onClick={() => setEditing(active)}>Chỉnh sửa biểu phí kỹ thuật</button>}>
      {active && <>
        <p>{active.versionCode} · {time(active.effectiveAt)}</p>
        <RatesTable rates={active.rates} caption="Biểu phí kỹ thuật đang áp dụng" />
      </>}
      <ul>
        <li>Miễn phí kỹ thuật và di chuyển KTV khi thuê, lắp đặt thiết bị lần đầu.</li>
        <li>Áp dụng cho công việc thực tế phát sinh khi chuyển đổi cây trồng.</li>
        <li>Phí di dời đã bao gồm tháo và lắp lại cùng thiết bị.</li>
        <li>Phí cấu hình tính một lần trên mỗi khu vực trong cùng yêu cầu.</li>
      </ul>
    </SectionCard>
    <SectionCard title="Lịch sử biểu phí kỹ thuật">
      <DataTable vietnamese caption="Lịch sử biểu phí kỹ thuật" rows={versions} clientPageSize={10}
        loading={query.loading} error={query.error?.message}
        errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        columns={[
          { key: 'versionCode', header: 'Phiên bản' },
          { key: 'effectiveAt', header: 'Thời điểm áp dụng', render: time },
          { key: 'updatedByName', header: 'Người cập nhật', render: name => name ?? 'Hệ thống' },
          { key: 'changeReason', header: 'Lý do thay đổi' },
          { key: 'changes', header: 'Nội dung thay đổi', render: (_, row) => pricingChangeSummary(versions, row, historyFields) },
          { key: 'status', header: 'Trạng thái', render: (_, row) => row.id === active.id ? 'Đang áp dụng' : 'Đã thay thế' },
          { key: 'actions', header: 'Thao tác', render: (_, row) => <button type="button" className="app-ui-button"
            onClick={() => setDetail(row)}>Xem chi tiết</button> },
        ]} />
    </SectionCard>
    {editing && <TechnicalFeeEditor policy={editing} latest={active} reload={query.reload} close={() => setEditing(null)}
      saved={unchanged => {
        setEditing(null)
        query.reload()
        showToast('success', unchanged ? 'Biểu phí kỹ thuật giữ nguyên' : 'Đã cập nhật biểu phí kỹ thuật')
      }} />}
    {detail && <PricingVersionHistory versions={versions} version={detail} fields={historyFields}
      code={version => version.versionCode} appliedAt={version => time(version.effectiveAt)} activeId={active?.id}
      reload={query.reload} close={() => setDetail(null)} />}
  </>
}
