import { useLocation } from 'react-router-dom'
import { ManagementContext } from './ManagementContext'
import { useApiQuery } from '../../shared/hooks/useApiQuery'
import { listAll } from '../../shared/api/resources'
import { api } from '../../shared/api'
import { normalizeUser, toBackendRoles } from '../../shared/api/roles'
import { ROLE_LABELS, USER_ASSIGNABLE_ROLES } from '../config/roles'
import { useAuth } from './AuthContext'
import { PERMISSIONS } from '../config/permissions'

export default function ApiManagementProvider({ children }) {
  const { pathname } = useLocation()
  const { user, activeRole, can } = useAuth()
  const users = useApiQuery(`users:${user?.id}:${activeRole}`, signal => listAll('/api/users', {}, signal), pathname === '/app/users' && can(PERMISSIONS.USERS_MANAGE))
  const management = { users: (users.data ?? []).map(user => ({ ...normalizeUser(user), status: user.isActive ? 'ACTIVE' : 'INACTIVE' })), alerts: [], activity: [], settings: { thresholds: [] } }
  const changeManagement = async ({ kind, id, mode, values, action, note }) => {
    if (kind === 'user') {
      if (!Array.isArray(values.roles) || values.roles.length !== 1) {
        throw new Error('Chọn một vai trò cho người dùng này.')
      }
      if (values.roles.some(role => !USER_ASSIGNABLE_ROLES.includes(role))) {
        const roles = new Intl.ListFormat('vi-VN').format(USER_ASSIGNABLE_ROLES.map(role => ROLE_LABELS[role]))
        throw new Error(`Trang này chỉ cho phép gán các vai trò sau: ${roles}.`)
      }
      if (!id) await api.post('/api/users', { email: values.email, fullName: values.fullName, roles: toBackendRoles(values.roles) })
      else if (mode === 'status') await api.patch(`/api/users/${id}/status`, { isActive: values.status === 'ACTIVE' })
      else await api.put(`/api/users/${id}`, { email: values.email, fullName: values.fullName, roles: toBackendRoles(values.roles) })
      users.reload()
    } else if (kind === 'alert') {
      const suffix = { ACKNOWLEDGED: 'acknowledge', CLOSED: 'close', NOTE: 'notes' }[action]
      if (!suffix) throw new Error('Thao tác này không được hỗ trợ cho cảnh báo.')
      await api.post(`/api/alerts/${id}/${suffix}`, { note })
    } else throw new Error('Hãy cấu hình ngưỡng cho từng kênh cảm biến.')
  }
  const state = pathname === '/app/users' ? users : {}
  return <ManagementContext.Provider value={{ management, changeManagement, loading: state.loading, error: state.error, reload: state.reload }}>{children}</ManagementContext.Provider>
}
