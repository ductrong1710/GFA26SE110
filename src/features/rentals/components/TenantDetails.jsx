import { useState } from 'react'
import { actionButton, primaryButton } from '../constants/electronicRental.js'

const tenantFields = [
  ['name', 'Họ và tên', 'text', 150], ['identityNumber', 'CCCD', 'text', 12],
  ['phone', 'Số điện thoại', 'tel', 16], ['email', 'Email liên hệ', 'email', 255],
  ['address', 'Địa chỉ liên hệ', 'text', 500],
]

const tenantStatus = { DRAFT: 'Cần bổ sung', PENDING: 'Chờ quản trị viên kiểm tra', APPROVED: 'Đã duyệt', RETURNED: 'Cần chỉnh sửa' }

export function TenantDetails({ profile, admin, locked, openDocument, run, busy }) {
  const [reason, setReason] = useState('')
  const [requestingCorrection, setRequestingCorrection] = useState(false)
  const edit = !admin && !locked && ['DRAFT', 'RETURNED'].includes(profile.status)
  return <>
    <p className="contract-tenant-state" data-state={profile.status} role="status">{tenantStatus[profile.status]}</p>
    {profile.status === 'RETURNED' && profile.reason && <aside className="rental-correction">
      <strong>Lý do yêu cầu chỉnh sửa</strong>
      <p>{profile.reason}</p>
      {!admin && <p>Cập nhật thông tin bên dưới rồi gửi lại để quản trị viên kiểm tra.</p>}
    </aside>}
    {edit ? <form className="management-form rental-tenant-form" onSubmit={event => {
      event.preventDefault()
      run('/tenant', Object.fromEntries(new FormData(event.currentTarget)))
    }}>
      {tenantFields.map(([name, label, type, maxLength]) => <label key={name} className={name === 'address' ? 'rental-tenant-address' : undefined}>{label}
        <input {...{ name, type, maxLength }} required defaultValue={profile.details[name]}
          inputMode={name === 'identityNumber' ? 'numeric' : undefined}
          pattern={name === 'identityNumber' ? '[0-9]{12}' : undefined} />
      </label>)}
      <div className="rental-tenant-address"><button className={primaryButton} type="submit" disabled={busy}>Gửi thông tin để kiểm tra</button></div>
    </form> : profile.status !== 'DRAFT' && <dl className="contract-facts">
      {tenantFields.map(([name, label]) => <div key={name}><dt>{label}</dt><dd>{profile.details[name]}</dd></div>)}
    </dl>}
    {profile.status === 'APPROVED' && openDocument &&
      <button className={actionButton} type="button" onClick={openDocument}>Xem CCCD trên PDF đã phát hành</button>}
    {admin && profile.status === 'PENDING' && (requestingCorrection ? <form className="management-form" onSubmit={event => {
      event.preventDefault()
      if (!busy && reason.trim()) run('/tenant/review', { revision: profile.revision, approve: false, reason: reason.trim() })
    }}>
      <label>Lý do yêu cầu chỉnh sửa
        <textarea autoFocus required value={reason} maxLength={1000} disabled={busy} onChange={event => setReason(event.target.value)} />
      </label>
      <div className="app-ui-actions">
        <button className={actionButton} type="button" disabled={busy} onClick={() => { setReason(''); setRequestingCorrection(false) }}>Hủy</button>
        <button className={primaryButton} type="submit" disabled={busy || !reason.trim()}>Gửi yêu cầu chỉnh sửa</button>
      </div>
    </form> : <div className="app-ui-actions">
        <button className={primaryButton} type="button" disabled={busy} onClick={() => run('/tenant/review', { revision: profile.revision, approve: true })}>Duyệt thông tin</button>
        <button className={actionButton} type="button" disabled={busy} onClick={() => setRequestingCorrection(true)}>Yêu cầu chỉnh sửa</button>
    </div>)}
  </>
}
