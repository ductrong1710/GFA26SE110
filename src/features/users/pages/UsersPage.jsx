import { useState } from 'react'
import { useManagement } from '../../../app/providers/ManagementContext'
import { ROLE_LABELS, ROLES, USER_ASSIGNABLE_ROLES } from '../../../app/config/roles'
import { displayTime } from '../../../shared/utils/display'
import { PageHeader, DataTable, StatusBadge, FilterBar, TablePagination } from '../../../shared/ui'
import Icon from '../../../shared/components/Icon'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import '../../../shared/styles/management.css'

function UserDialog({ mode, record, onSave, onClose }) {
  const [pending, setPending] = useState(false)
  const [values, setValues] = useState(() => ({ fullName: record?.fullName ?? '', email: record?.email ?? '', roles: record?.roles?.filter(role => USER_ASSIGNABLE_ROLES.includes(role)) ?? [ROLES.FARM_OWNER], status: mode === 'status' ? record.status === 'ACTIVE' ? 'INACTIVE' : 'ACTIVE' : record?.status ?? 'ACTIVE' }))
  const [error, setError] = useState('')
  const statusAction = values.status === 'ACTIVE' ? 'Kích hoạt' : 'Ngừng hoạt động'
  const title = mode === 'status' ? `${statusAction} người dùng` : mode === 'edit' ? 'Chỉnh sửa người dùng' : 'Thêm người dùng'
  return <ManagementDialog title={title} onClose={onClose}>
    <form onSubmit={async (event) => { event.preventDefault(); setPending(true); try { await onSave(values) } catch (err) { setError(err.message) } finally { setPending(false) } }}>
      <div className="management-form">
        {mode === 'status' ? <p>{statusAction} <strong>{record.fullName}</strong>?</p> : <>
          {mode !== 'roles' && <><label>Tên<input value={values.fullName} required maxLength={120} onChange={(event) => setValues({ ...values, fullName: event.target.value })} /></label>
            <label>Email<input type="email" value={values.email} required maxLength={254} onChange={(event) => setValues({ ...values, email: event.target.value })} /></label></>}
          {mode === 'add' && <p>Liên kết thiết lập mật khẩu sẽ được gửi đến email của người dùng.</p>}
          {mode !== 'status' && <fieldset><legend>Vai trò</legend>{USER_ASSIGNABLE_ROLES.map((role) => <label key={role} className="management-check"><input type="radio" name="user-role" value={role} required checked={values.roles[0] === role} onChange={() => setValues({ ...values, roles: [role] })} />{ROLE_LABELS[role]}</label>)}</fieldset>}
        </>}
        {error && <p className="management-error" role="alert">{error}</p>}
      </div>
      <footer><button type="button" className="app-ui-button" onClick={onClose}>Hủy</button><button className="app-ui-button app-ui-button--primary" type="submit" disabled={pending}>{pending ? 'Đang lưu…' : mode === 'status' ? statusAction : 'Lưu'}</button></footer>
    </form>
  </ManagementDialog>
}

export default function UsersPage() {
  const { management, changeManagement, loading, error, reload } = useManagement()
  const [dialog, setDialog] = useState(null)
  const [query, setQuery] = useState('')
  const [page, setPage] = useState(1)
  const users = management.users.filter(user => !user.roles.includes(ROLES.ADMINISTRATOR))
  const rows = users.filter((user) => `${user.fullName} ${user.email}`.toLowerCase().includes(query.trim().toLowerCase()))
  const pageSize = 10
  const totalPages = Math.max(1, Math.ceil(rows.length / pageSize))
  const visibleRows = rows.slice((page - 1) * pageSize, page * pageSize)
  const save = async (values) => { await changeManagement({ kind: 'user', id: dialog.record?.id, mode: dialog.mode, values }); setDialog(null) }
  return <div className="app-ui management-page">
    <PageHeader eyebrow="QUẢN TRỊ" title="Người dùng và vai trò" description="Quản lý tài khoản và phân quyền người dùng trong hệ thống." actions={<button className="app-ui-button app-ui-button--primary" onClick={() => setDialog({ mode: 'add' })}>+ Thêm người dùng</button>} />
    {loading && <p role="status">Đang tải danh sách người dùng…</p>}
    {error && <p role="alert">{error.message} <button className="app-ui-button" onClick={reload}>Thử lại</button></p>}
    <FilterBar label="Tìm người dùng"><label>Tìm người dùng<input type="search" value={query} onChange={(event) => { setQuery(event.target.value); setPage(1) }} placeholder="Tên hoặc email" /></label></FilterBar>
    <DataTable caption="Người dùng và vai trò" rows={visibleRows} columns={[
      { key: 'fullName', header: 'Tên' }, { key: 'email', header: 'Email' },
      { key: 'roles', header: 'Vai trò', render: (roles) => <div className="management-role-list">{roles.map((role) => <span key={role}>{role === ROLES.TECHNICIAN ? 'Kỹ thuật viên' : ROLE_LABELS[role]}</span>)}</div> },
      { key: 'status', header: 'Trạng thái', render: (status) => <StatusBadge status={status} /> },
      { key: 'createdAt', header: 'Ngày tạo', render: (at) => at ? <time dateTime={at}>{displayTime(at)}</time> : 'Chưa ghi nhận' },
      { key: 'actions', header: 'Thao tác', align: 'center', render: (_, record) => {
        const isAdministrator = record.roles.includes(ROLES.ADMINISTRATOR)
        const isActive = record.status === 'ACTIVE'
        const statusAction = isActive ? 'Ngừng hoạt động' : 'Kích hoạt'
        return <div className="user-row-actions">
          <button type="button" className="app-ui-button" title="Chỉnh sửa" aria-label={`Chỉnh sửa ${record.fullName}`}
            onClick={() => setDialog({ mode: 'edit', record })}>
            <Icon name="pencil" size={18} />
          </button>
          {!isAdministrator && <button type="button" className="app-ui-button" data-tone={isActive ? 'danger' : 'success'}
            title={statusAction} aria-label={`${statusAction} ${record.fullName}`} onClick={() => setDialog({ mode: 'status', record })}>
            <Icon name={isActive ? 'lock' : 'userCheck'} size={18} />
          </button>}
        </div>
      } },
    ]} footer={rows.length > 0 && <TablePagination page={page} totalPages={totalPages} pageSize={pageSize} totalItems={rows.length}
      onPageChange={setPage} disabled={loading} label="Phân trang danh sách người dùng" />} />
    {dialog && <UserDialog {...dialog} onSave={save} onClose={() => setDialog(null)} />}
  </div>
}
