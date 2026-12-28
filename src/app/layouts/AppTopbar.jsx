import NotificationsPanel from '../../features/notifications/components/NotificationsPanel'
import { useNotifications } from '../../features/notifications/hooks/useNotifications'
import { useEffect, useRef, useState } from 'react'
import { Link, matchPath, useLocation, useNavigate } from 'react-router-dom'
import { appRoutes } from '../routes/appRoutes'
import { getCurrentNavigationItem, getNavigationForRole } from '../config/navigation'
import { PERMISSIONS as P } from '../config/permissions'
import { useAuth } from '../providers/AuthContext'
import AppIcon from '../../shared/components/AppIcon'

export default function AppTopbar({ menuButtonRef, drawerOpen, onOpenMenu }) {
  const { user, logout, activeRole, activeRoleLabel, canAny } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const [query, setQuery] = useState('')
  const [popover, setPopover] = useState(null)
  const notifications = useNotifications(user.id, activeRole, popover === 'notifications')
  const [lastLocationKey, setLastLocationKey] = useState(location.key)
  const [online, setOnline] = useState(() => navigator.onLine)
  const searchRef = useRef(null)
  const notificationRef = useRef(null)
  const accountRef = useRef(null)
  const navigation = getNavigationForRole(activeRole, canAny)
  const currentPage = getCurrentNavigationItem(navigation, location.pathname)
  const route = appRoutes.find(item => matchPath('/app/' + item.path, location.pathname) && canAny(item.permissions))
  const label = currentPage?.label ?? route?.title ?? 'Không gian làm việc'
  const results = navigation.filter(({ label }) => label.toLowerCase().includes(query.trim().toLowerCase()))
  const initials = user.fullName.trim().split(/\s+/).slice(-2).map((name) => name[0]).join('').toUpperCase()

  if (lastLocationKey !== location.key) {
    setLastLocationKey(location.key)
    setPopover(null)
  }

  useEffect(() => {
    const update = () => setOnline(navigator.onLine)
    window.addEventListener('online', update)
    window.addEventListener('offline', update)
    return () => { window.removeEventListener('online', update); window.removeEventListener('offline', update) }
  }, [])

  useEffect(() => {
    if (!popover) return
    const onPointerDown = (event) => {
      const trigger = popover === 'search' ? searchRef : popover === 'notifications' ? notificationRef : accountRef
      const container = trigger.current.closest('.app-search, .app-popover-anchor')
      if (!container.contains(event.target)) setPopover(null)
    }
    const onKeyDown = (event) => {
      if (event.key !== 'Escape') return
      setPopover(null)
      const trigger = popover === 'search' ? searchRef : popover === 'notifications' ? notificationRef : accountRef
      trigger.current?.focus()
    }
    document.addEventListener('pointerdown', onPointerDown)
    document.addEventListener('keydown', onKeyDown)
    return () => { document.removeEventListener('pointerdown', onPointerDown); document.removeEventListener('keydown', onKeyDown) }
  }, [popover])

  const handleLogout = async () => { await logout(); navigate('/dang-nhap', { replace: true }) }
  const submitSearch = (event) => {
    event.preventDefault()
    if (query.trim() && results.length) { navigate(results[0].path); setPopover(null); searchRef.current.blur() }
  }

  return <header className="app-topbar">
    <div className="app-topbar-context">
      <button ref={menuButtonRef} type="button" className="app-icon-button app-menu-toggle" onClick={onOpenMenu}
        aria-label="Mở thanh điều hướng" aria-controls="app-sidebar" aria-expanded={drawerOpen}><AppIcon name="menu" /></button>
      <div className="app-current-page" aria-label="Trang hiện tại">
        <span className="app-current-page-icon"><AppIcon name={currentPage?.icon ?? 'grid'} /></span>
        <h1>{label}</h1>
      </div>
    </div>
    <form className="app-search" role="search" onSubmit={submitSearch}>
      <AppIcon name="search" size={18} />
      <input ref={searchRef} type="search" value={query} onChange={(event) => { setQuery(event.target.value); setPopover('search') }}
        onFocus={() => setPopover('search')} placeholder="Tìm kiếm trang..." aria-label="Tìm kiếm trang trong không gian làm việc" autoComplete="off" />
      {popover === 'search' && query.trim() && <div className="app-popover app-search-results">
        <p className="app-popover-label">Các trang trong không gian làm việc</p>
        {results.length ? <ul>{results.map(({ path, label, icon }) => <li key={path}>
          <Link to={path} onClick={() => setPopover(null)}><AppIcon name={icon} size={20} />{label}</Link>
        </li>)}</ul> : <p className="app-empty-message" role="status">Không tìm thấy kết quả.</p>}
      </div>}
    </form>
    <div className="app-topbar-actions">
      <div className={`app-connection${online ? '' : ' is-offline'}`} role="status" aria-label="Trạng thái kết nối hệ thống">
        <span className="app-status-dot" />{!online ? 'Mất kết nối' : 'Tài khoản hệ thống'}
      </div>
      <div className="app-popover-anchor">
        <button ref={notificationRef} type="button" className="app-icon-button app-notification-trigger" aria-label={notifications.hasUnread ? "Thông báo, có thông báo chưa đọc" : "Thông báo"} aria-expanded={popover === 'notifications'}
          aria-controls="app-notifications" onClick={() => setPopover(popover === 'notifications' ? null : 'notifications')}><AppIcon name="alert" />{notifications.hasUnread && <span className="app-notification-dot" aria-hidden="true" />}</button>
        {popover === 'notifications' && <section id="app-notifications" className="app-popover app-notification-panel" aria-label="Thông báo">
          <NotificationsPanel notifications={notifications} canViewInstallations={canAny([P.INSTALLATIONS_VIEW])}
            canReviewReports={canAny([P.INSTALLATIONS_REVIEW])} canViewAlerts={canAny([P.ALERTS_VIEW, P.ALERTS_VIEW_RELATED])}
            canWorkOnJobs={canAny([P.INSTALLATIONS_WORK]) && canAny([P.INSTALLATION_JOBS_VIEW])}
            canViewAcceptance={canAny([P.INSTALLATION_ACCEPTANCE_VIEW])} />
        </section>}
      </div>
      <div className="app-popover-anchor app-account-anchor">
        <button ref={accountRef} type="button" className="app-account-button" title="Tài khoản · Đổi mật khẩu · Đăng xuất" aria-label={`Tài khoản ${user.fullName}, ${activeRoleLabel}`} aria-expanded={popover === 'account'} aria-controls="app-account-panel"
          onClick={() => setPopover(popover === 'account' ? null : 'account')}>
          <span className="app-avatar" aria-hidden="true">{initials}</span>
          <span className="app-user-copy"><strong>{user.fullName}</strong><small>{activeRoleLabel}</small></span>
          <AppIcon name="down" size={15} />
        </button>
        {popover === 'account' && <section id="app-account-panel" className="app-popover app-account-panel" aria-label="Tài khoản của bạn">
          <p className="app-popover-label">Tài khoản của bạn</p><strong>{user.fullName}</strong><p>{user.email}</p><p>{activeRoleLabel}</p>
          {canAny([P.SETTINGS_MANAGE]) && <Link to="/app/settings" onClick={() => setPopover(null)}>Nội dung trang chủ</Link>}
          <Link to="/doi-mat-khau"><AppIcon name="lock" size={17} />Đổi mật khẩu</Link>
          <button type="button" onClick={handleLogout}><AppIcon name="logout" size={17} />Đăng xuất</button>
        </section>}
      </div>
    </div>
  </header>
}
