import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { showToast } from '../../../shared/utils/toast'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import PricingVersionHistory, { pricingChangeSummary, pricingDetailColumn } from '../components/PricingVersionHistory'
import TechnicalFees from '../components/TechnicalFees'
import RentalDepositPolicy from '../../rentals/components/RentalDepositPolicy'
import { DataTable, PageHeader, SectionCard } from '../../../shared/ui'
import '../../../shared/styles/management.css'

const endpoint = '/api/admin/travel-fee-policies'
const format = value => Number(value).toLocaleString('vi-VN')
const money = value => format(value) + ' đ'
const groups = [
  ['Mốc khoảng cách', [
    ['freeBelowKm', 'Ngưỡng kết thúc miễn phí (km)'],
    ['firstTierThroughKm', 'Ngưỡng kết thúc mức phí thứ nhất (km)'],
    ['baseThroughKm', 'Ngưỡng bắt đầu tính phí vượt (km)'],
  ]],
  ['Mức phí', [
    ['firstTierVnd', 'Mức phí thứ nhất (VNĐ)'],
    ['baseVnd', 'Mức phí thứ hai (VNĐ)'],
    ['extraVndPerKm', 'Đơn giá mỗi km vượt ngưỡng (VNĐ/km)'],
  ]],
]

function TariffTable({ tariff, caption }) {
  const [t1, t2, t3] = [tariff.freeBelowKm, tariff.firstTierThroughKm, tariff.baseThroughKm].map(format)
  const rows = [
    { id: 1, range: 'Dưới ' + t1 + ' km', fee: money(0) },
    { id: 2, range: 'Từ ' + t1 + ' đến ' + t2 + ' km', fee: money(tariff.firstTierVnd) },
    { id: 3, range: 'Trên ' + t2 + ' đến ' + t3 + ' km', fee: money(tariff.baseVnd) },
    { id: 4, range: 'Trên ' + t3 + ' km', fee: money(tariff.baseVnd) + ' + ' + money(tariff.extraVndPerKm) + '/km vượt' },
  ]
  return <DataTable vietnamese className="service-pricing-tariff" caption={caption} rows={rows} columns={[
    { key: 'range', header: 'Khoảng cách chiều đi' },
    { key: 'fee', header: 'Mức phí', align: 'end' },
  ]} />
}

function TariffEditor({ policy, latest, reload, close, saved }) {
  const [version, setVersion] = useState(policy.id)
  const [values, setValues] = useState(policy.tariff)
  const [reason, setReason] = useState('')
  const [confirming, setConfirming] = useState(false)
  const [pending, setPending] = useState(false)
  const [failure, setFailure] = useState(null)
  const fields = groups.flatMap(([, entries]) => entries.map(([key]) => key))
  const valid = fields.every(key => String(values[key]).trim() && Number.isFinite(Number(values[key]))) &&
    Number(values.freeBelowKm) > 0 && Number(values.firstTierThroughKm) > Number(values.freeBelowKm) &&
    Number(values.baseThroughKm) > Number(values.firstTierThroughKm) &&
    [values.firstTierVnd, values.baseVnd, values.extraVndPerKm].every(value => Number.isSafeInteger(Number(value)) && Number(value) >= 0) &&
    Number(values.baseVnd) >= Number(values.firstTierVnd)

  async function save() {
    if (pending || !valid || !reason.trim()) return
    setPending(true)
    setFailure(null)
    try {
      const result = await api.request(endpoint + '/current', { method: 'PUT', retry: false, toast: false, body: {
        expectedVersion: version, changeReason: reason.trim(),
        ...Object.fromEntries(fields.map(key => [key, Number(values[key])])),
      } })
      saved(result.id === version)
    } catch (error) {
      setFailure(error)
      setConfirming(false)
      if (error.status === 409) reload()
    } finally {
      setPending(false)
    }
  }

  const field = (group, index) => {
    const [key, label] = groups[group][1][index]
    return <input type="number" aria-label={label} required disabled={pending || confirming}
      min={key === 'freeBelowKm' ? '.001' : '0'} step={group === 0 ? '.001' : '1'}
      value={values[key]} onChange={event => setValues(previous => ({ ...previous, [key]: event.target.value }))} />
  }
  const threshold = value => value === '' ? '…' : format(value)

  return <ManagementDialog className="tariff-editor" title="Chỉnh sửa biểu phí" closeDisabled={pending} onClose={() => { if (!pending) close() }}>
    <form className="management-form" onSubmit={event => { event.preventDefault(); setConfirming(true) }}>
      <div className="tariff-fields">
        <strong>Mốc khoảng cách (km)</strong><strong>Mức phí (VNĐ)</strong>
        <div><span>Dưới</span>{field(0, 0)}</div><div>Miễn phí</div>
        <div><span>Từ {threshold(values.freeBelowKm)} đến</span>{field(0, 1)}</div><div>{field(1, 0)}</div>
        <div><span>Trên {threshold(values.firstTierThroughKm)} đến</span>{field(0, 2)}</div><div>{field(1, 1)}</div>
        <div>Trên {threshold(values.baseThroughKm)} km</div>
        <div><span>{values.baseVnd === '' ? '…' : money(values.baseVnd)} +</span>{field(1, 2)}<span>đ/km vượt</span></div>
      </div>
      <label>Lý do thay đổi biểu phí
        <textarea required maxLength={500} value={reason} disabled={pending || confirming} onChange={event => setReason(event.target.value)} />
      </label>
      {valid ? <TariffTable tariff={values} caption="Xem trước biểu phí" /> : <p>Nhập mốc tăng dần và mức phí hợp lệ để xem trước.</p>}
      {failure && <p role="alert">{failure.message}</p>}
      {failure?.status === 409 && latest && latest.id !== version &&
        <button type="button" className="app-ui-button" onClick={() => {
          setVersion(latest.id); setValues(latest.tariff); setFailure(null)
        }}>Tải lại biểu phí mới nhất</button>}
      {confirming && <p role="status">Biểu phí mới sẽ áp dụng cho các báo giá mới. Những đề xuất đã gửi và giao dịch thanh toán trước đó không bị thay đổi.</p>}
      <div className="management-actions">
        <button type="button" className="app-ui-button" disabled={pending} onClick={confirming ? () => setConfirming(false) : close}>
          {confirming ? 'Quay lại' : 'Hủy'}
        </button>
        {confirming ? <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending} onClick={save}>Xác nhận áp dụng</button>
          : <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!valid || !reason.trim()}>Lưu thay đổi</button>}
      </div>
    </form>
  </ManagementDialog>
}

function TravelFees() {
  const query = useApiQuery('travel-fee-policies', signal => api.request(endpoint, { signal }))
  const versions = query.data ?? []
  const active = versions[0]
  const historyFields = groups.flatMap(([, entries]) => entries.map(([id, label]) => ({ id, label: label.replace(/ \([^)]*\)$/, ''), unit: id === 'extraVndPerKm' ? 'VNĐ/km' : id.endsWith('Km') ? 'km' : 'VNĐ', read: version => version.tariff[id] })))
  const [editing, setEditing] = useState(null)
  const [detail, setDetail] = useState(null)
  return <>
    <SectionCard title="Biểu phí di chuyển" actions={active && <button type="button" className="app-ui-button app-ui-button--primary"
      onClick={() => setEditing(active)}>Chỉnh sửa biểu phí</button>}>
      {active && <>
        <p>{active.tariff.version} · {time(active.effectiveFrom)} · {active.updatedByName ?? 'Hệ thống'}</p>
        <TariffTable tariff={active.tariff} caption="Biểu phí đang áp dụng" />
        <p>Chỉ tính phí theo khoảng cách chiều đi. Thời gian chiều về được sử dụng để lập lịch và không phát sinh thêm phí.</p>
      </>}
    </SectionCard>
    <SectionCard title="Lịch sử thay đổi biểu phí">
      <DataTable vietnamese caption="Lịch sử thay đổi biểu phí" rows={versions} clientPageSize={10} loading={query.loading}
        error={query.error?.message} errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        columns={[
          { key: 'tariff', header: 'Phiên bản', render: tariff => tariff.version },
          { key: 'effectiveFrom', header: 'Thời điểm áp dụng', render: time },
          { key: 'updatedByName', header: 'Người cập nhật', render: name => name ?? 'Hệ thống' },
          { key: 'changeReason', header: 'Lý do thay đổi' },
          { key: 'changes', header: 'Nội dung thay đổi', render: (_, row) => pricingChangeSummary(versions, row, historyFields) },
          { key: 'status', header: 'Trạng thái', render: (_, row) => row.id === active.id ? 'Đang áp dụng' : 'Đã thay thế' },
          pricingDetailColumn(setDetail),
        ]} />
    </SectionCard>
    {editing && <TariffEditor policy={editing} latest={active} reload={query.reload} close={() => setEditing(null)}
      saved={unchanged => { setEditing(null); query.reload(); showToast('success', unchanged ? 'Biểu phí giữ nguyên' : 'Đã cập nhật biểu phí') }} />}
    {detail && <PricingVersionHistory versions={versions} version={detail} fields={historyFields}
      code={version => version.tariff.version} appliedAt={version => time(version.effectiveFrom)} activeId={active?.id}
      reload={query.reload} close={() => setDetail(null)} />}
  </>
}

export default function ServicePricingPage() {
  const [tab, setTab] = useState('travel')
  const [technicalOpened, setTechnicalOpened] = useState(false)
  const tabs = [['travel', 'Biểu phí di chuyển'], ['technical', 'Biểu phí kỹ thuật'], ['deposit', 'Đặt cọc thuê thiết bị']]
  function selectTab(value) {
    setTab(value)
    if (value === 'technical') setTechnicalOpened(true)
  }
  return <div className="management-page">
    <PageHeader title="Cấu hình giá dịch vụ" description="Quản lý biểu phí di chuyển và các chính sách giá dịch vụ của hệ thống." />
    <div role="tablist" aria-label="Biểu phí dịch vụ" className="service-pricing-tabs" onKeyDown={event => {
      if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return
      event.preventDefault()
      const currentIndex = tabs.findIndex(([key]) => key === tab)
      const nextIndex = event.key === 'Home' ? 0 : event.key === 'End' ? tabs.length - 1
        : (currentIndex + (event.key === 'ArrowRight' ? 1 : -1) + tabs.length) % tabs.length
      const next = tabs[nextIndex][0]
      selectTab(next)
      event.currentTarget.querySelector('#pricing-tab-' + next).focus()
    }}>
      {tabs.map(([key, label]) => <button key={key} type="button" role="tab" id={'pricing-tab-' + key}
        aria-controls={'pricing-panel-' + key} aria-selected={key === tab} tabIndex={key === tab ? 0 : -1}
        onClick={() => selectTab(key)}>{label}</button>)}
    </div>
    <div role="tabpanel" id="pricing-panel-travel" aria-labelledby="pricing-tab-travel" hidden={tab !== 'travel'}>
      <TravelFees />
    </div>
    <div role="tabpanel" id="pricing-panel-technical" aria-labelledby="pricing-tab-technical" hidden={tab !== 'technical'}>
      {technicalOpened && <TechnicalFees enabled={tab === 'technical'} />}
    </div>
    <div role="tabpanel" id="pricing-panel-deposit" aria-labelledby="pricing-tab-deposit" hidden={tab !== 'deposit'}>
      {tab === 'deposit' && <RentalDepositPolicy />}
    </div>
  </div>
}
