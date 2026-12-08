import { useState } from 'react'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { ROLE_LABELS } from '../../config/roles'
import { normalizeUser } from '../../services/api/roles'
import { useApiQuery } from '../../services/api/useApiQuery'
import { listAll } from '../../services/api/resources'
import { api } from '../../services/api'
import ApiState from './ApiState'
import { SectionCard, DataTable } from './ui'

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
    try { await action(); query.reload(); await onChanged?.() } catch (e) { setError(e.message) } finally { setPending(false) }
  }
  return <SectionCard title="Trạng thái và quyền truy cập nông trại" description={admin ? 'Quản trị viên gán tài khoản vào nông trại và thu hồi quyền truy cập khi thành viên không còn phụ trách.' : 'Xem trạng thái hoạt động và tài khoản được cấp quyền truy cập nông trại.'}>
    {error && <p role="alert">{error}</p>}
    {can(PERMISSIONS.FARMS_MANAGE) && <button className="app-ui-button" disabled={pending} onClick={() => mutate(() => api.patch(`/api/farms/${farm.id}/status`, { isActive: !farm.isActive }))}>{farm.isActive ? 'Ngừng hoạt động' : 'Kích hoạt'} Nông trại</button>}
    {admin && <><ApiState {...query} /><form className="farm-access-form" onSubmit={e => { e.preventDefault(); mutate(() => api.post(`/api/farms/${farm.id}/members`, { userId: Number(selected) })) }}><label>Thêm tài khoản được truy cập<select required value={selected} onChange={e => setSelected(e.target.value)}><option value="">Chọn tài khoản</option>{(query.data?.users ?? []).filter(u => !query.data.members.some(m => m.userId === u.id)).map(u => <option key={u.id} value={u.id}>{u.fullName} · {u.email}</option>)}</select></label><button className="app-ui-button app-ui-button--primary" disabled={pending || !selected}>Cấp quyền truy cập</button></form><DataTable vietnamese caption="Tài khoản được cấp quyền vào nông trại" rows={(query.data?.members ?? []).map(m => ({ ...m, id: m.userId }))} columns={[{ key: 'fullName', header: 'Tên' }, { key: 'email', header: 'Email' }, { key: 'roles', header: 'Vai trò', render: roles => normalizeUser({ roles }).roles.map(role => ROLE_LABELS[role]).join(', ') || 'Không xác định' }, { key: 'remove', header: 'Quyền truy cập', render: (_, m) => <button className="app-ui-button farm-access-revoke" disabled={pending} onClick={() => mutate(() => api.request(`/api/farms/${farm.id}/members/${m.userId}`, { method: 'DELETE' }))}>Thu hồi quyền</button> }]} /></>}
  </SectionCard>
}
