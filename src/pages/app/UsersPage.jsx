import { useState } from 'react'
import { useManagement } from '../../context/ManagementContext'
import { ROLE_LABELS, ROLES, USER_ASSIGNABLE_ROLES } from '../../config/roles'
import { displayTime } from '../../utils/display'
import { PageHeader, DataTable, StatusBadge, FilterBar, TablePagination } from '../../components/app/ui'
import ManagementDialog from '../../components/app/ManagementDialog'
import '../../styles/management.css'

function UserDialog({ mode, record, onSave, onClose }) {
  const [pending, setPending] = useState(false)
  const [values, setValues] = useState(() => ({ fullName: record?.fullName ?? '', email: record?.email ?? '', roles: record?.roles?.filter(role => USER_ASSIGNABLE_ROLES.includes(role)) ?? [ROLES.FARM_OWNER], status: mode === 'status' ? record.status === 'ACTIVE' ? 'INACTIVE' : 'ACTIVE' : record?.status ?? 'ACTIVE' }))
  const [error, setError] = useState('')
  const statusAction = values.status === 'ACTIVE' ? "Kích hoạt" : "Ngừng hoạt động"
  const title = mode === 'status' ? `${statusAction} tài khoản` : mode === 'edit' ? "Chỉnh sửa tài khoản" : "Thêm tài khoản"
  return <ManagementDialog title={title} onClose={onClose}>
    <form onSubmit={async (event) => { event.preventDefault(); setPending(true); try { await onSave(values) } catch (err) { setError(err.message) } finally { setPending(false) } }}>
      <div className="management-form">
        {mode === 'status' ? <p>{statusAction} <strong>{record.fullName}</strong>?</p> : <>
          {mode !== 'roles' && <><label>Tên<input value={values.fullName} required maxLength={120} onChange={(event) => setValues({ ...values, fullName: event.target.value })} /></label>
            <label>Email<input type="email" value={values.email} required maxLength={254} onChange={(event) => setValues({ ...values, email: event.target.value })} /></label></>}
          {mode === 'add' && <label>Mật khẩu ban đầu<input type="password" required minLength={6} autoComplete="new-password" value={values.password ?? ''} onChange={event => setValues({ ...values, password: event.target.value })} /></label>}
          {mode !== 'status' && <fieldset><legend>Vai trò</legend>{USER_ASSIGNABLE_ROLES.map((role) => <label key={role} className="management-check"><input type="radio" name="user-role" value={role} required checked={values.roles[0] === role} onChange={() => setValues({ ...values, roles: [role] })} />{ROLE_LABELS[role]}</label>)}</fieldset>}
        </>}
        {error && <p className="management-error" role="alert">{error}</p>}
      </div>
      <footer><button type="button" className="app-ui-button" onClick={onClose}>Hủy</button><button className="app-ui-button app-ui-button--primary" type="submit" disabled={pending}>{pending ? "Đang lưu…" : mode === 'status' ? statusAction : "Lưu"}</button></footer>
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
    <PageHeader eyebrow="QUẢN TRỊ" title="Tài khoản và phân quyền" description="Quản lý tài khoản và phân quyền trong hệ thống nông trại." actions={<button className="app-ui-button app-ui-button--primary" onClick={() => setDialog({ mode: 'add' })}>+ Thêm tài khoản</button>} />
    {loading && <p role="status">Đang tải tài khoản…</p>}
    {error && <p role="alert">{error.message} <button className="app-ui-button" onClick={reload}>Thử lại</button></p>}
    <FilterBar label="Tìm tài khoản"><label>Tìm tài khoản<input type="search" value={query} onChange={(event) => { setQuery(event.target.value); setPage(1) }} placeholder="Tên hoặc email" /></label></FilterBar>
    <DataTable caption="Tài khoản và vai trò" rows={visibleRows} columns={[
      { key: 'fullName', header: "Tên" }, { key: 'email', header: 'Email' },
      { key: 'roles', header: "Vai trò", render: (roles) => <div className="management-role-list">{roles.map((role) => <span key={role}>{role === ROLES.TECHNICIAN ? "Kỹ thuật viên" : ROLE_LABELS[role]}</span>)}</div> },
      { key: 'status', header: "Trạng thái", render: (status) => <StatusBadge status={status} /> },
      { key: 'createdAt', header: "Đã tạo", render: (at) => at ? <time dateTime={at}>{displayTime(at)}</time> : "Chưa ghi nhận" },
      { key: 'actions', header: "Thao tác", render: (_, record) => {
        const isAdministrator = record.roles.includes(ROLES.ADMINISTRATOR)
        return <div className="management-row-actions">
          <button onClick={() => setDialog({ mode: 'edit', record })} aria-label={`Chỉnh sửa ${record.fullName}`}>Chỉnh sửa</button>
          {!isAdministrator && <button onClick={() => setDialog({ mode: 'status', record })} aria-label={`${record.status === 'ACTIVE' ? "Ngừng hoạt động" : "Kích hoạt"} ${record.fullName}`}>{record.status === 'ACTIVE' ? "Ngừng hoạt động" : "Kích hoạt"}</button>}
        </div>
      } },
    ]} footer={rows.length > 0 && <TablePagination page={page} totalPages={totalPages} pageSize={pageSize} totalItems={rows.length}
      onPageChange={setPage} disabled={loading} label="Phân trang tài khoản" />} />
    {dialog && <UserDialog {...dialog} onSave={save} onClose={() => setDialog(null)} />}
  </div>
}
