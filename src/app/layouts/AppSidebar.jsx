import { useEffect, useRef } from 'react'
import { Link, NavLink, useLocation } from 'react-router-dom'
import { getCurrentNavigationItem, getNavigationForRole } from '../config/navigation'
import { useAuth } from '../providers/AuthContext'
import AppIcon from '../../shared/components/AppIcon'

const groupLabels = {
  Workspace: 'KHÔNG GIAN LÀM VIỆC',
  Operations: 'VẬN HÀNH',
  Administration: 'QUẢN TRỊ',
  SystemConfiguration: 'CẤU HÌNH HỆ THỐNG',
}

export default function AppSidebar({ sidebarRef, mobile, open, onClose }) {
  const { activeRole, canAny } = useAuth()
  const navigation = getNavigationForRole(activeRole, canAny)
  const groups = [...new Set(navigation.map(({ group }) => group))]
  const { pathname } = useLocation()
  const current = getCurrentNavigationItem(navigation, pathname)

  return <aside ref={sidebarRef} id="app-sidebar" className={`app-sidebar${open ? ' is-open' : ''}`}
    inert={mobile && !open} role={mobile && open ? 'dialog' : undefined}
    aria-modal={mobile && open ? true : undefined} aria-label="Điều hướng không gian làm việc">
    <div className="app-sidebar-brand">
      <Link to="/app/dashboard" className="app-brand" onClick={onClose} aria-label="Tổng quan Smart Farm">
        <span className="app-brand-mark app-brand-mark-image" aria-hidden="true"><img src="/images/smartfarm-logo.png" alt="" /></span>
        <span>Smart Farm<small>MẠNG LƯỚI NÔNG TRẠI</small></span>
      </Link>
      <button type="button" className="app-icon-button app-sidebar-close" onClick={onClose} aria-label="Đóng thanh điều hướng"><AppIcon name="close" /></button>
    </div>
    <nav className="app-sidebar-nav" aria-label="Điều hướng chính">
      {groups.map((group) => <div className="app-nav-group" key={group}>
        {group === 'Administration' ? <details className="app-nav-disclosure" open>
          <summary className="app-nav-label"><span>{groupLabels[group]}</span><AppIcon name="down" size={14} /></summary>
          <ul>{navigation.filter((item) => item.group === group).map(({ path, label, icon }) => <li key={path}>
            <NavLink to={path} end={path === '/app/dashboard'} onClick={onClose}
              className={({ isActive }) => `app-nav-link${isActive ? ' is-active' : ''}`}>
              <AppIcon name={icon} /><span>{label}</span>
            </NavLink>
          </li>)}</ul>
        </details> : <>
          <p className="app-nav-label">{groupLabels[group]}</p>
          <ul>{navigation.filter(item => item.group === group).map((item, index, items) => {
            if (!item.section) return <NavigationLink key={item.path} {...{ item, onClose }} />
            if (items[index - 1]?.section === item.section) return null
            return <NavigationSection key={item.section} title={item.section} items={items.filter(row => row.section === item.section)}
              {...{ current, pathname, onClose }} />
          })}</ul>
        </>}
      </div>)}
    </nav>
    <div className="app-sidebar-footer">
      <div className="app-workspace-label"><span className="app-status-dot" /><span>Không gian nông trại</span></div>
      <Link to="/" className="app-public-link">Về trang chủ <AppIcon name="arrow" size={16} /></Link>
    </div>
  </aside>
}

function NavigationLink({ item, onClose, isCurrent }) {
  const content = <><AppIcon name={item.icon} /><span>{item.label}</span></>
  return <li>{isCurrent === undefined
    ? <NavLink to={item.path} end={item.path === '/app/dashboard'} onClick={onClose}
      className={({ isActive }) => `app-nav-link${isActive ? ' is-active' : ''}`}>{content}</NavLink>
    : <Link to={item.path} onClick={onClose} className={`app-nav-link${isCurrent ? ' is-active' : ''}`}
      aria-current={isCurrent ? 'page' : undefined}>{content}</Link>}</li>
}

function NavigationSection({ title, items, current, pathname, onClose }) {
  const disclosure = useRef(null)
  const active = current?.section === title
  useEffect(() => { if (active) disclosure.current.open = true }, [active, pathname])
  return <li><details className="app-nav-disclosure app-installation-nav" ref={disclosure}>
    <summary className="app-nav-link"><AppIcon name="mission" /><span>{title}</span><AppIcon name="down" size={14} /></summary>
    <ul>{items.map(item => <NavigationLink key={item.path} {...{ item, onClose }} isCurrent={current?.path === item.path} />)}</ul>
  </details></li>
}
