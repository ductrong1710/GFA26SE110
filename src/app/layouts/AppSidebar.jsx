import { useLayoutEffect, useRef, useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { getCurrentNavigationItem, getNavigationForRole } from '../config/navigation'
import { useAuth } from '../providers/AuthContext'
import AppIcon from '../../shared/components/AppIcon'

const sections = [
  ['Cảm biến', 'sensor', ['sensors', 'sensor-data']],
  ['Thiết bị và UAV', 'drone', ['uav-services', 'devices', 'missions']],
  ['Quản lý lắp đặt', 'mission', ['installation-requests', 'installation-jobs', 'installation-reports', 'installation-acceptances']],
  ['Hợp đồng và thuê', 'report', ['rental-contracts', 'rental-supplements', 'rental-retrievals']],
  ['Dịch vụ và sự cố', 'clipboardList', ['service-jobs', 'maintenance-schedules', 'device-incidents']],
  ['Cây trồng', 'layers', ['crop-seasons', 'crop-support', 'crop-conversions']],
  ['Quản trị', 'userCog', ['users', 'inventory', 'site-visit-offices', 'service-pricing', 'settings']],
  ['Cấu hình hệ thống', 'settings', ['system/company', 'system/contract-terms']],
]

function groupNavigation(items) {
  const remaining = new Map(items.map(item => [item.path, item]))
  const groups = []
  for (const [title, icon, paths] of sections) {
    const children = paths.map(path => remaining.get('/app/' + path)).filter(Boolean)
    if (!children.length) continue
    children.forEach(item => remaining.delete(item.path))
    groups.push({ title, icon, children })
  }
  return { direct: [...remaining.values()], groups }
}

const searchKey = value => value.trim().toLowerCase().normalize('NFD').replace(/\p{M}/gu, '').replaceAll('đ', 'd')

export default function AppSidebar({ sidebarRef, mobile, open, onClose }) {
  const { activeRole, canAny } = useAuth()
  const navigation = getNavigationForRole(activeRole, canAny)
  const { pathname } = useLocation()

  return <aside ref={sidebarRef} id="app-sidebar" className={`app-sidebar${open ? ' is-open' : ''}`}
    inert={mobile && !open} role={mobile && open ? 'dialog' : undefined}
    aria-modal={mobile && open ? true : undefined} aria-label="Điều hướng không gian làm việc">
    <div className="app-sidebar-brand">
      <Link to="/app/dashboard" className="app-brand" onClick={onClose} aria-label="Tổng quan Smart Farm">
        <span className="app-brand-mark app-brand-mark-image" aria-hidden="true"><img src="/favicon.svg?v=4" alt="" /></span>
        <span>Smart Farm<small>MẠNG LƯỚI NÔNG TRẠI</small></span>
      </Link>
      <button type="button" className="app-icon-button app-sidebar-close" onClick={onClose} aria-label="Đóng thanh điều hướng"><AppIcon name="close" /></button>
    </div>
    <SidebarMenu key={`${activeRole}:${open}`} items={navigation} pathname={pathname} onClose={onClose} />
    <div className="app-sidebar-footer">
      <Link to="/" className="app-public-link">Về trang chủ <AppIcon name="arrow" size={16} /></Link>
    </div>
  </aside>
}

function SidebarMenu({ items, pathname, onClose }) {
  const current = getCurrentNavigationItem(items, pathname)
  const [query, setQuery] = useState('')
  const nav = useRef(null)
  const searchable = items.length > 10
  const { direct, groups } = searchable ? groupNavigation(items) : {
    direct: [...items.filter(item => item.group === 'Workspace'), ...items.filter(item => item.group !== 'Workspace')],
    groups: [],
  }
  const term = searchKey(query)
  const results = term ? items.filter(item => searchKey(item.label).includes(term)) : direct

  useLayoutEffect(() => {
    const menu = nav.current
    if (term) {
      menu.scrollTop = 0
      return
    }
    const selected = menu.querySelector('[aria-current="page"]')
    if (!selected) return
    const section = selected.closest('details')
    if (section) section.open = true
    const bounds = menu.getBoundingClientRect()
    const item = selected.getBoundingClientRect()
    if (item.top < bounds.top) menu.scrollTop += item.top - bounds.top
    else if (item.bottom > bounds.bottom) menu.scrollTop += item.bottom - bounds.bottom
  }, [term, pathname])

  const link = item => <li key={item.path}>
    <Link to={item.path} onClick={() => { setQuery(''); onClose?.() }} className="app-nav-link"
      aria-current={item.path === current?.path ? 'page' : undefined}>
      <AppIcon name={item.icon} size={19} /><span>{item.label}</span>
    </Link>
  </li>

  return <>
    {searchable && <label className="app-nav-search">
      <AppIcon name="search" size={18} />
      <input type="search" aria-label="Tìm trong menu" placeholder="Tìm trong menu" value={query}
        onChange={event => setQuery(event.target.value)}
        onKeyDown={event => {
          if (event.key === 'Escape' && query) {
            event.stopPropagation()
            event.preventDefault()
            setQuery('')
          }
        }} />
    </label>}
    <nav ref={nav} className="app-sidebar-nav" aria-label="Điều hướng chính">
      {term && !results.length && <p role="status">Không tìm thấy mục phù hợp.</p>}
      <ul>{results.map(link)}</ul>
      {!term && groups.length > 0 && <ul className="app-nav-sections">
        {groups.map(({ title, icon, children }) => {
          return <li key={title}><details className="app-nav-disclosure">
            <summary className="app-nav-link"><AppIcon name={icon} size={19} /><span>{title}</span><AppIcon name="down" size={17} /></summary>
            <ul>{children.map(link)}</ul>
          </details></li>
        })}
      </ul>}
    </nav>
  </>
}
