import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { showToast } from '../../../shared/utils/toast'
import { cropFlexEnrollment, readCropFlexTerms } from '../utils/cropFlex'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import PricingVersionHistory, { pricingChangeSummary } from '../../service-jobs/components/PricingVersionHistory'
import { DataTable, SectionCard } from '../../../shared/ui'

const endpoint = '/api/admin/crop-flex-policies'
const tiers = ['basic', 'standard', 'premium']
const fields = [
  ['packageRateBps', 'Tỷ lệ phí đăng ký', '%'],
  ['supportRateBps', 'Tỷ lệ hỗ trợ chi phí chuyển đổi', '%'],
  ['supportMultiplier', 'Hệ số hạn mức hỗ trợ', 'lần'],
]
const name = tier => 'CropFlex ' + tier[0].toUpperCase() + tier.slice(1)
const percent = value => (value / 100).toLocaleString('vi-VN', { maximumFractionDigits: 2 })
const format = (key, value) => key === 'supportMultiplier' ? value + ' lần' : percent(value) + '%'
const money = value => value.toLocaleString('vi-VN') + ' VNĐ'

function PackagesTable({ packages, caption }) {
  return <DataTable vietnamese className="crop-flex-table" caption={caption}
    rows={tiers.map(id => ({ id, name: name(id), ...packages[id] }))} columns={[
      { key: 'name', header: 'Gói dịch vụ' },
      ...fields.map(([key, header]) => ({ key, header, align: 'end', render: value => format(key, value) })),
    ]} />
}

function Preview({ packages, rental, caption }) {
  let rows
  try { rows = tiers.map(id => ({ id, name: name(id), ...cropFlexEnrollment(rental, packages[id]) })) }
  catch (error) {
    if (!(error instanceof RangeError)) throw error
    return <p role="status">{caption} vượt giới hạn tiền tệ. Hãy thử tổng tiền thuê nhỏ hơn.</p>
  }
  return <DataTable vietnamese className="crop-flex-table" caption={caption} rows={rows} columns={[
    { key: 'name', header: 'Gói dịch vụ' },
    { key: 'packageFee', header: 'Phí đăng ký', align: 'end', render: money },
    { key: 'supportLimit', header: 'Hạn mức hỗ trợ', align: 'end', render: money },
    { key: 'zoneTotal', header: 'Tổng tiền thuê và phí', align: 'end', render: money },
  ]} />
}

function PolicyEditor({ policy, latest, reload, close, saved }) {
  const [baseline, setBaseline] = useState(policy)
  const [draft, setDraft] = useState(() => Object.fromEntries(tiers.map(tier => [tier,
    Object.fromEntries(fields.map(([key]) => [key, key === 'supportMultiplier' ? String(policy.packages[tier][key]) : percent(policy.packages[tier][key])]))
  ])))
  const [reason, setReason] = useState('')
  const [rentalText, setRentalText] = useState('6000000')
  const [confirming, setConfirming] = useState(false)
  const [discarding, setDiscarding] = useState(false)
  const [pending, setPending] = useState(false)
  const [failure, setFailure] = useState(null)
  const packages = Object.fromEntries(tiers.map(tier => [tier, readCropFlexTerms(draft[tier])]))
  const errors = {}
  for (const tier of tiers) {
    const terms = packages[tier]
    for (const [key] of fields) {
      const max = key === 'supportMultiplier' ? 2147483647 : 10000
      if (!Number.isInteger(terms[key]) || terms[key] < 1 || terms[key] > max) {
        errors[tier + '.' + key] = key === 'supportMultiplier'
          ? 'Nhập hệ số nguyên dương trong giới hạn hệ thống.'
          : 'Nhập tỷ lệ lớn hơn 0, tối đa 100% và tối đa hai chữ số thập phân.'
      }
    }
  }
  for (const [key] of fields) {
    const [basic, standard, premium] = tiers.map(tier => packages[tier][key])
    const multiplier = key === 'supportMultiplier'
    if (!(multiplier ? basic <= standard && standard <= premium : basic < standard && standard < premium)) {
      errors[key] = multiplier ? 'Hệ số không được giảm từ Basic đến Premium.' : 'Tỷ lệ phải tăng dần từ Basic đến Premium.'
    }
  }
  const changes = tiers.flatMap(tier => fields.flatMap(([key, label]) => {
    const before = baseline.packages[tier][key]
    const after = packages[tier][key]
    return before === after ? [] : [name(tier) + ' · ' + label + ' · ' + format(key, before) + ' → ' + format(key, after)]
  }))
  const valid = Object.keys(errors).length === 0
  const rental = Number(rentalText)
  const validRental = /^\d+$/.test(rentalText) && Number.isSafeInteger(rental)
  const blocked = pending || confirming || discarding
  const canSave = valid && reason.trim().length > 0 && reason.trim().length <= 500 && failure?.status !== 409
  function cancel() {
    if (!pending) changes.length || reason ? setDiscarding(true) : close()
  }
  async function save() {
    if (pending || !canSave) return
    setPending(true)
    setFailure(null)
    try {
      const result = await api.request(endpoint + '/current', {
        method: 'PUT', retry: false, toast: false,
        body: { expectedVersion: baseline.id, ...packages, changeReason: reason.trim() },
      })
      saved(result.id === baseline.id)
    } catch (error) {
      setFailure(error)
      setConfirming(false)
      if (error.status === 409) reload()
    } finally { setPending(false) }
  }

  return <ManagementDialog title="Cập nhật chính sách CropFlex" closeLabel="Đóng hộp thoại"
    className="crop-flex-dialog" closeDisabled={pending} onClose={cancel}>
    <form className="management-form" noValidate onSubmit={event => {
      event.preventDefault()
      if (canSave && !blocked) setConfirming(true)
    }}>
      {tiers.map(tier => <fieldset key={tier} disabled={blocked}><legend>{name(tier)}</legend>
        {fields.map(([key, label, unit]) => {
          const id = tier + '.' + key
          const error = errors[id] || errors[key]
          return <label key={key}>{label} ({unit})
            <input type="text" inputMode={unit === '%' ? 'decimal' : 'numeric'} required value={draft[tier][key]}
              aria-invalid={Boolean(error)} aria-describedby={error ? id + '-error' : undefined}
              onChange={event => setDraft(previous => ({ ...previous, [tier]: { ...previous[tier], [key]: event.target.value } }))} />
            {error && <span className="management-error" id={id + '-error'}>{error}</span>}
          </label>
        })}
      </fieldset>)}
      <label>Lý do thay đổi *
        <textarea required maxLength={500} disabled={blocked} value={reason} onChange={event => setReason(event.target.value)} />
        {reason && !reason.trim() && <span className="management-error">Nhập lý do thay đổi.</span>}
      </label>
      <label>Tổng tiền thuê thiết bị giả định (VNĐ)
        <input type="text" inputMode="numeric" value={rentalText} disabled={blocked} aria-invalid={!validRental}
          onChange={event => setRentalText(event.target.value)} />
        {!validRental && <span className="management-error">Nhập số nguyên VNĐ không âm trong giới hạn hệ thống.</span>}
      </label>
      {validRental && <>
        <h3>Chính sách hiện hành</h3>
        <Preview packages={baseline.packages} rental={rental} caption="Kết quả theo chính sách hiện hành" />
        <h3>Chính sách đang chỉnh sửa</h3>
        {valid && <Preview packages={packages} rental={rental} caption="Kết quả theo chính sách đang chỉnh sửa" />}
      </>}
      {failure && <p role="alert">{failure.message}</p>}
      {failure?.status === 409 && (latest && latest.id !== baseline.id ? <>
        <strong>Phiên bản hiện hành {latest.versionCode}</strong>
        <PackagesTable packages={latest.packages} caption="Chính sách CropFlex mới nhất" />
        <button type="button" className="app-ui-button" onClick={() => {
          setBaseline(latest)
          setFailure(null)
        }}>Dùng phiên bản mới để đối chiếu</button>
      </> : <button type="button" className="app-ui-button" onClick={reload}>Tải chính sách mới nhất</button>)}
      {confirming && <>
        <p role="status">Chính sách mới áp dụng cho đăng ký mới. Quyền lợi đã xác nhận của khách hàng cũ được giữ nguyên.</p>
        {changes.length > 0 ? <ul className="crop-flex-notes">{changes.map(change => <li key={change}>{change}</li>)}</ul>
          : <p>Chín thông số giữ nguyên.</p>}
      </>}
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

export default function CropFlexPolicies() {
  const query = useApiQuery('crop-flex-policies', signal => api.request(endpoint, { signal }))
  const versions = query.data ?? []
  const active = versions[0]
  const historyFields = tiers.flatMap(tier => fields.map(([key, label, unit]) => ({ id: tier + key, label: name(tier) + ' · ' + label, unit, scale: unit === '%' ? 100 : 1, differenceUnit: unit === '%' ? 'điểm phần trăm' : 'lần phí gói', read: version => version.packages[tier][key] })))
  const [editing, setEditing] = useState(null)
  const [detail, setDetail] = useState(null)

  return <>
    <SectionCard title="Chính sách CropFlex hiện hành" actions={active && <button type="button"
      className="app-ui-button app-ui-button--primary" onClick={() => setEditing(active)}>Cập nhật chính sách</button>}>
      {active && <>
        <p>{active.versionCode} · {time(active.effectiveAt)} · {active.updatedByName ?? 'Hệ thống'}</p>
        <PackagesTable packages={active.packages} caption="Cấu hình gói CropFlex" />
      </>}
      <p>Phí đăng ký tính trên tổng tiền thuê thiết bị cả kỳ của khu vực. Hạn mức hỗ trợ bằng phí đăng ký nhân hệ số và không phải khoản thanh toán.</p>
    </SectionCard>
    <SectionCard title="Lịch sử chính sách CropFlex">
      <DataTable vietnamese caption="Lịch sử chính sách CropFlex" rows={versions} clientPageSize={10}
        loading={query.loading} error={query.error?.message}
        errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        columns={[
          { key: 'versionCode', header: 'Mã phiên bản' },
          { key: 'effectiveAt', header: 'Thời điểm hiệu lực', render: time },
          { key: 'updatedByName', header: 'Người cập nhật', render: name => name ?? 'Hệ thống' },
          { key: 'changeReason', header: 'Lý do thay đổi' },
          { key: 'changes', header: 'Nội dung thay đổi', render: (_, row) => pricingChangeSummary(versions, row, historyFields) },
          { key: 'status', header: 'Trạng thái', render: (_, row) => row.id === active.id ? 'Đang áp dụng' : 'Đã thay thế' },
          { key: 'actions', header: 'Thao tác', render: (_, row) => <button type="button" className="app-ui-button"
            onClick={() => setDetail(row)}>Xem chi tiết</button> },
        ]} />
    </SectionCard>
    {editing && <PolicyEditor policy={editing} latest={active} reload={query.reload} close={() => setEditing(null)}
      saved={unchanged => {
        setEditing(null)
        query.reload()
        showToast('success', unchanged ? 'Chính sách CropFlex giữ nguyên' : 'Đã cập nhật chính sách CropFlex')
      }} />}
    {detail && <PricingVersionHistory versions={versions} version={detail} fields={historyFields}
      code={version => version.versionCode} appliedAt={version => time(version.effectiveAt)} activeId={active?.id}
      reload={query.reload} close={() => setDetail(null)} />}
  </>
}
