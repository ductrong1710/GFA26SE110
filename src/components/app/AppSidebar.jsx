import { Link, useLocation } from 'react-router-dom'
import { getCurrentNavigationItem, getNavigationForRole } from '../../config/navigation'
import { useAuth } from '../../context/AuthContext'
import AppIcon from './AppIcon'
import BrandMark from '../BrandMark'

export default function AppSidebar({ sidebarRef, mobile, open, onClose }) {
  const { activeRole, canAny } = useAuth()
  const navigation = getNavigationForRole(activeRole, canAny)
  const { pathname } = useLocation()
  const currentPath = getCurrentNavigationItem(navigation, pathname)?.path
  const groups = [...new Set(navigation.map(({ group }) => group))]

  function groupLinks(group) {
    return <ul>{navigation.filter((item) => item.group === group).map(({ path, label, icon }) => <li key={path}>
            <Link to={path} aria-current={path === currentPath ? 'page' : undefined} onClick={onClose}
              className={`app-nav-link${path === currentPath ? ' is-active' : ''}`}>
              <AppIcon name={icon} /><span>{label}</span>
            </Link>
          </li>)}</ul>
  }

  return <aside ref={sidebarRef} id="app-sidebar" className={`app-sidebar${open ? ' is-open' : ''}`}
    inert={mobile && !open} role={mobile && open ? 'dialog' : undefined}
    aria-modal={mobile && open ? true : undefined} aria-label="Điều hướng hệ thống">
    <div className="app-sidebar-brand">
      <Link to="/app/dashboard" className="app-brand" onClick={onClose} aria-label="Tổng quan Smart Farm">
        <BrandMark />
        <span className="app-brand-copy"><strong>Smart Farm</strong><small>Kết nối nông trại</small></span>
      </Link>
      <button type="button" className="app-icon-button app-sidebar-close" onClick={onClose} aria-label="Đóng menu"><AppIcon name="close" /></button>
    </div>
    <nav className="app-sidebar-nav" aria-label="Menu chính">
      {groups.map((group) => <div className="app-nav-group" key={group}>
        {group === "Quản trị" ? <details className="app-nav-disclosure" open>
          <summary className="app-nav-label"><span>{group}</span><AppIcon name="down" size={14} /></summary>
          {groupLinks(group)}
        </details> : <>
          <p className="app-nav-label">{group}</p>
          {groupLinks(group)}
        </>}
      </div>)}
    </nav>
    <div className="app-sidebar-footer">
      <div className="app-workspace-label"><span className="app-status-dot" /><span>Quản lý nông trại</span></div>
      <Link to="/" className="app-public-link">Về trang chủ <AppIcon name="arrow" size={16} /></Link>
    </div>
  </aside>
}
