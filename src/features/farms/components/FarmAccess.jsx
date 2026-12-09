import { useEffect, useRef, useState } from 'react'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { ROLE_LABELS } from '../../../app/config/roles'
import { normalizeUser } from '../../../shared/api/roles'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { listAll } from '../../../shared/api/resources'
import ApiState from '../../../shared/components/ApiState'
import { SectionCard, DataTable, StatusBadge } from '../../../shared/ui'

export default function FarmAccess({ farm, onChanged }) {
  const { user, activeRole, can } = useAuth()
  const [selected, setSelected] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const admin = can(PERMISSIONS.USERS_MANAGE)
  const query = useApiQuery(`members:${user.id}:${activeRole}:${farm.id}`, async signal => {
    const [members, users] = await Promise.all([listAll(`/api/farms/${farm.id}/members`, {}, signal), listAll('/api/users', {}, signal)])
    return { members, users }
  }, admin)
  const mutate = async action => {
    setPending(true); setError('')
    try { await action(); setSelected(''); query.reload(); await onChanged?.() } catch (e) { setError(e.message) } finally { setPending(false) }
  }
  return <SectionCard title={admin ? 'Quyền truy cập nông trại' : 'Trạng thái nông trại'} description={admin ? 'Trạng thái Farm và hợp đồng được hệ thống cập nhật theo nghiệm thu, thanh toán và kích hoạt. Admin quản lý tài khoản được phép truy cập tại đây.' : 'Nông trại và quyền thuê được hệ thống cập nhật khi hoàn tất nghiệm thu, thanh toán và kích hoạt hợp đồng.'}>
    {error && <p role="alert">{error}</p>}
    <div className="farm-status-summary"><span>Trạng thái hiện tại</span><StatusBadge status={farm.isActive ? 'SUCCESS' : 'INFO'} label={farm.isActive ? 'Đang hoạt động' : 'Chưa kích hoạt'} /></div>
    {admin && <><ApiState {...query} /><form className="farm-access-form" onSubmit={e => { e.preventDefault(); mutate(() => api.post(`/api/farms/${farm.id}/members`, { userId: Number(selected) })) }}><label>Thêm tài khoản được truy cập<MemberPicker users={(query.data?.users ?? []).filter(u => !query.data?.members.some(m => m.userId === u.id))} selected={selected} onChange={setSelected} disabled={pending || query.loading} /></label><button className="app-ui-button app-ui-button--primary" disabled={pending || !selected}>Cấp quyền truy cập</button></form><DataTable vietnamese caption="Tài khoản được cấp quyền vào nông trại" rows={(query.data?.members ?? []).map(m => ({ ...m, id: m.userId }))} columns={[{ key: 'fullName', header: 'Tên' }, { key: 'email', header: 'Email' }, { key: 'roles', header: 'Vai trò', render: roles => normalizeUser({ roles }).roles.map(role => ROLE_LABELS[role]).join(', ') || 'Không xác định' }, { key: 'remove', header: 'Quyền truy cập', render: (_, m) => <button className="app-ui-button farm-access-revoke" disabled={pending} onClick={() => mutate(() => api.request(`/api/farms/${farm.id}/members/${m.userId}`, { method: 'DELETE' }))}>Thu hồi quyền</button> }]} /></>}
  </SectionCard>
}

function MemberPicker({ users, selected, onChange, disabled }) {
  const [open, setOpen] = useState(false)
  const [activeIndex, setActiveIndex] = useState(-1)
  const root = useRef(null)
  const selectedUser = users.find(user => String(user.id) === selected)
  useEffect(() => {
    if (!open) return
    const closeOutside = event => { if (!root.current?.contains(event.target)) setOpen(false) }
    const closeEscape = event => { if (event.key === 'Escape') setOpen(false) }
    document.addEventListener('pointerdown', closeOutside)
    document.addEventListener('keydown', closeEscape)
    return () => { document.removeEventListener('pointerdown', closeOutside); document.removeEventListener('keydown', closeEscape) }
  }, [open])
  const move = direction => {
    setOpen(true)
    setActiveIndex(index => Math.max(0, Math.min(users.length - 1, index < 0 ? (direction > 0 ? 0 : users.length - 1) : index + direction)))
  }
  return <div className="farm-member-picker" ref={root}>
    <button type="button" className="farm-member-picker__trigger" role="combobox" aria-label="Chọn tài khoản được truy cập" aria-haspopup="listbox" aria-expanded={open} disabled={disabled || users.length === 0}
      onClick={() => { setOpen(value => !value); setActiveIndex(Math.max(0, users.findIndex(user => String(user.id) === selected))) }}
      onKeyDown={event => {
        if (event.key === 'ArrowDown') { event.preventDefault(); move(1) }
        else if (event.key === 'ArrowUp') { event.preventDefault(); move(-1) }
        else if (event.key === 'Enter' && open && users[activeIndex]) { event.preventDefault(); onChange(String(users[activeIndex].id)); setOpen(false) }
        else if (event.key === 'Escape') setOpen(false)
      }}>
      <span>{selectedUser ? `${selectedUser.fullName} · ${selectedUser.email}` : users.length ? 'Chọn tài khoản' : 'Không còn tài khoản để cấp quyền'}</span><span className="farm-member-picker__chevron" aria-hidden="true" />
    </button>
    {open && <div className="farm-member-picker__menu" role="listbox" aria-label="Tài khoản có thể cấp quyền">
      {users.map((user, index) => <button type="button" role="option" aria-selected={String(user.id) === selected} key={user.id}
        className={index === activeIndex ? 'is-active' : ''} onMouseEnter={() => setActiveIndex(index)} onClick={() => { onChange(String(user.id)); setOpen(false) }}>
        <strong>{user.fullName}</strong><small>{user.email}</small>
      </button>)}
    </div>}
  </div>
}
