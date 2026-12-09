import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { showToast } from '../../../shared/utils/toast'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import PricingVersionHistory, { pricingChangeSummary } from '../../service-jobs/components/PricingVersionHistory'
import { DataTable, SectionCard } from '../../../shared/ui'

const endpoint = '/api/admin/rental-deposit-policies'
const money = value => Number(value).toLocaleString('vi-VN') + ' đ'

function DepositEditor({ policy, latest, reload, close, saved }) {
  const [version, setVersion] = useState(policy.id)
  const [rate, setRate] = useState(String(policy.rateBps / 100))
  const [reason, setReason] = useState('')
  const [pending, setPending] = useState(false)
  const [failure, setFailure] = useState(null)
  const valid = Number.isFinite(Number(rate)) && Number(rate) > 0 && Number(rate) <= 100 && reason.trim().length > 0 && reason.trim().length <= 500
  const rental = 165000
  const cropFlex = 16500
  const deposit = Math.round(rental * Number(rate || 0) / 100)

  async function save() {
    if (pending || !valid) return
    setPending(true)
    setFailure(null)
    try {
      const result = await api.request(endpoint + '/current', { method: 'PUT', retry: false, toast: false,
        body: { expectedVersion: version, rateBps: Math.round(Number(rate) * 100), changeReason: reason.trim() } })
      saved(result.id === version)
    } catch (error) {
      setFailure(error)
      if (error.status === 409) reload()
    } finally { setPending(false) }
  }

  return <ManagementDialog title="Chỉnh sửa tỷ lệ đặt cọc" closeDisabled={pending} onClose={close}>
    <form className="management-form" noValidate onSubmit={event => { event.preventDefault(); save() }}>
      <label>Tỷ lệ đặt cọc (%)
        <input type="number" required min="0.01" max="100" step="0.01" value={rate}
          onChange={event => setRate(event.target.value)} disabled={pending} />
      </label>
      <p>Phí đăng ký CropFlex được thu 100% cùng tiền đặt cọc.</p>
      <dl className="technical-fee-preview">
        <div><dt>Ví dụ tiền thuê</dt><dd>{money(rental)}</dd></div>
        <div><dt>Tỷ lệ đặt cọc</dt><dd>{Number(rate || 0).toLocaleString('vi-VN')}%</dd></div>
        <div><dt>Phí CropFlex Standard</dt><dd>{money(cropFlex)}</dd></div>
        <div><dt>Đặt cọc</dt><dd>{money(deposit)}</dd></div>
        <div><dt>Thanh toán lần đầu</dt><dd>{money(deposit + cropFlex)}</dd></div>
        <div><dt>Còn lại</dt><dd>{money(rental - deposit)}</dd></div>
        <div><dt>Hạn mức hỗ trợ CropFlex</dt><dd>{money(49500)} (không thu)</dd></div>
      </dl>
      <label>Lý do thay đổi *
        <textarea required maxLength={500} value={reason} disabled={pending} onChange={event => setReason(event.target.value)} />
      </label>
      {failure && <p role="alert">{failure.message}</p>}
      {failure?.status === 409 && latest && latest.id !== version && <button type="button" className="app-ui-button"
        onClick={() => { setVersion(latest.id); setRate(String(latest.rateBps / 100)); setFailure(null) }}>Dùng phiên bản mới nhất</button>}
      <div className="management-actions">
        <button type="button" className="app-ui-button" disabled={pending} onClick={close}>Hủy</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!valid || pending}>Lưu cấu hình</button>
      </div>
    </form>
  </ManagementDialog>
}

export default function RentalDepositPolicy() {
  const query = useApiQuery('rental-deposit-policies', signal => api.request(endpoint, { signal }))
  const versions = query.data ?? []
  const active = versions[0]
  const [editing, setEditing] = useState(null)
  const [detail, setDetail] = useState(null)
  const fields = [{ id: 'rateBps', label: 'Tỷ lệ đặt cọc', unit: '%', scale: 100, read: row => row.rateBps }]
  return <>
    <SectionCard title="Chính sách đặt cọc hiện hành" actions={active && <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => setEditing(active)}>Chỉnh sửa tỷ lệ đặt cọc</button>}>
      {active && <><p>{active.versionCode} · {time(active.effectiveAt)} · {active.updatedByName ?? 'Hệ thống'}</p>
        <p>Tỷ lệ đặt cọc: <strong>{(active.rateBps / 100).toLocaleString('vi-VN')}%</strong></p>
        <p>Phí đăng ký CropFlex được thu 100% cùng tiền đặt cọc.</p></>}
    </SectionCard>
    <SectionCard title="Lịch sử phiên bản đặt cọc">
      <DataTable vietnamese rows={versions} clientPageSize={10} loading={query.loading} error={query.error?.message}
        errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        columns={[
          { key: 'versionCode', header: 'Phiên bản' },
          { key: 'effectiveAt', header: 'Thời điểm áp dụng', render: time },
          { key: 'updatedByName', header: 'Người cập nhật', render: name => name ?? 'Hệ thống' },
          { key: 'changeReason', header: 'Lý do thay đổi' },
          { key: 'changes', header: 'Nội dung thay đổi', render: (_, row) => pricingChangeSummary(versions, row, fields) },
          { key: 'status', header: 'Trạng thái', render: (_, row) => row.id === active?.id ? 'Đang áp dụng' : 'Đã thay thế' },
          { key: 'actions', header: 'Thao tác', render: (_, row) => <button type="button" className="app-ui-button" onClick={() => setDetail(row)}>Xem chi tiết</button> },
        ]} />
    </SectionCard>
    {editing && <DepositEditor policy={editing} latest={active} reload={query.reload} close={() => setEditing(null)}
      saved={unchanged => { setEditing(null); query.reload(); showToast('success', unchanged ? 'Tỷ lệ đặt cọc giữ nguyên' : 'Đã cập nhật tỷ lệ đặt cọc') }} />}
    {detail && <PricingVersionHistory versions={versions} version={detail} fields={fields} code={row => row.versionCode}
      appliedAt={row => time(row.effectiveAt)} activeId={active?.id} reload={query.reload} close={() => setDetail(null)} />}
  </>
}
