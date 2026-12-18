import { useCallback, useEffect, useRef, useState } from 'react'
import { Outlet, useLocation } from 'react-router-dom'
import { BreadcrumbTarget } from '../../shared/components/Breadcrumb'
import AppSidebar from './AppSidebar'
import AppTopbar from './AppTopbar'
import AppPageBoundary from '../routes/AppPageBoundary'
import { useFarmWorkspace } from '../../features/farms/hooks/useFarmWorkspace'
import ApiState from '../../shared/components/ApiState'
import { useAuth } from '../providers/AuthContext'
import { ROLES } from '../config/roles'
import { PERMISSIONS } from '../config/permissions'
import './styles/app-shell.css'
import '../../shared/styles/app-tokens.css'

const mobileQuery = '(max-width: 1023px)'
const rentalSettingsPaths = new Set(['/app/system/company', '/app/system/contract-terms'])
const rentalSettingsBoundaryKey = '/app/system/rental-settings'

export default function AppShell() {
  const { activeRole, can } = useAuth()
  const real = useFarmWorkspace(can(PERMISSIONS.FARMS_VIEW))
  const farmWorkspace = real.farmWorkspace
  const farms = farmWorkspace.farms
  const [mobile, setMobile] = useState(() => window.matchMedia(mobileQuery).matches)
  const [drawerOpen, setDrawerOpen] = useState(false)
  const [farmId, setFarmId] = useState(null)
  const [breadcrumbTarget, setBreadcrumbTarget] = useState(null)
  const sidebarRef = useRef(null)
  const menuButtonRef = useRef(null)
  const mainRef = useRef(null)
  const location = useLocation()
  const previousPathnameRef = useRef(location.pathname)
  const [lastLocationKey, setLastLocationKey] = useState(location.key)
  // Reset transient drawer state on navigation without remounting the shell.
  if (lastLocationKey !== location.key) {
    setLastLocationKey(location.key)
    setDrawerOpen(false)
  }
  const closeDrawer = useCallback(() => setDrawerOpen(false), [])
  const currentFarm = farms.find((farm) => farm.id === farmId) ?? farms[0] ?? { id: '', name: 'Chưa có nông trại' }
  const changeFarmRecord = real.changeFarmRecord
  const showDrawer = mobile && drawerOpen

  useEffect(() => {
    const media = window.matchMedia(mobileQuery)
    const handleChange = () => { setMobile(media.matches); setDrawerOpen(false) }
    media.addEventListener('change', handleChange)
    return () => media.removeEventListener('change', handleChange)
  }, [])

  useEffect(() => {
    const previous = previousPathnameRef.current
    const keepSettingsPosition = rentalSettingsPaths.has(previous) && rentalSettingsPaths.has(location.pathname)
    if (!keepSettingsPosition) mainRef.current?.scrollTo({ top: 0, left: 0, behavior: 'instant' })
    previousPathnameRef.current = location.pathname
  }, [location.key])

  useEffect(() => {
    if (!showDrawer) return
    const sidebar = sidebarRef.current
    const menuButton = menuButtonRef.current
    const getFocusable = () => [...sidebar.querySelectorAll('a[href], button:not([disabled])')]
      .filter((element) => element.getClientRects().length > 0)
    sidebar.querySelector('.app-sidebar-close').focus()
    const handleKeyDown = (event) => {
      if (event.key === 'Escape') { event.preventDefault(); closeDrawer() }
      if (event.key !== 'Tab') return
      const focusable = getFocusable()
      const first = focusable[0]
      const last = focusable[focusable.length - 1]
      if (!sidebar.contains(document.activeElement)) { event.preventDefault(); first?.focus() }
      else if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus() }
      else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus() }
    }
    document.addEventListener('keydown', handleKeyDown)
    return () => {
      document.removeEventListener('keydown', handleKeyDown)
      if (window.matchMedia(mobileQuery).matches) menuButton?.focus()
    }
  }, [showDrawer, closeDrawer])

  return <div className="app-shell">
    <a className="app-skip-link" href="#app-main" inert={showDrawer}>Chuyển đến nội dung chính</a>
    <AppSidebar sidebarRef={sidebarRef} mobile={mobile} open={showDrawer} onClose={closeDrawer} />
    {showDrawer && <button type="button" className="app-sidebar-backdrop" tabIndex={-1} aria-label="Đóng lớp phủ điều hướng" onClick={closeDrawer} />}
    <div className="app-workspace" inert={showDrawer}>
      {import.meta.env.MODE === 'installation-sandbox' && <div role="status"
        style={{ background: '#fff1c2', color: '#684415', textAlign: 'center', padding: '6px 12px', fontWeight: 600 }}>
        MF01 · Dữ liệu thử nghiệm · PostgreSQL riêng
        {activeRole === ROLES.TECHNICIAN && <> · <a href="/sandbox-job">Mở công việc mẫu</a></>}
      </div>}
      <AppTopbar menuButtonRef={menuButtonRef} drawerOpen={showDrawer} onOpenMenu={() => setDrawerOpen(true)} />
      <div className="app-breadcrumb-slot" ref={setBreadcrumbTarget} />
      <main ref={mainRef} id="app-main" className="app-main" tabIndex={-1}>
        <ApiState key={real.key} loading={real.loading} error={real.error} reload={real.reload} />
        <AppPageBoundary key={`${rentalSettingsPaths.has(location.pathname) ? rentalSettingsBoundaryKey : location.pathname}:${activeRole}`}>
          <BreadcrumbTarget.Provider value={breadcrumbTarget}>
            <Outlet context={{ currentFarm, selectFarm: setFarmId, farmWorkspace, changeFarmRecord }} />
          </BreadcrumbTarget.Provider>
        </AppPageBoundary>
      </main>
    </div>
  </div>
}
