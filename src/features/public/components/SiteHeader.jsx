import { useAuth } from '../../../app/providers/AuthContext'
import { ROLES } from '../../../app/config/roles'
import { Button, ConfigProvider, Drawer, Flex, Layout, Menu } from 'antd'
import { Link, useHref, useLinkClickHandler, useLocation, useNavigate } from 'react-router-dom'
import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import Icon from '../../../shared/components/Icon'
import '../styles/site-header.css'

const links = [
  { label: 'Nền tảng', href: '#platform' },
  { label: 'Thiết bị và dịch vụ', href: '#rental' },
  { label: 'Tư vấn', href: '/tu-van' },
  { label: 'Cách hoạt động', href: '#how-it-works' },
  { label: 'Về Smart Farm', href: '#about' },
]

const siteHeaderTheme = {
  token: { colorPrimary: '#07503F', fontFamily: 'inherit' },
  components: {
    Layout: { headerBg: 'transparent', headerHeight: 'auto', headerPadding: '0' },
    Button: {
      controlHeight: 44,
      defaultBg: '#07503F',
      defaultBorderColor: '#F1EFDF',
      defaultColor: '#FFFFFF',
      defaultHoverBg: '#346655',
      defaultHoverBorderColor: '#B8C9A9',
      defaultHoverColor: '#FFFFFF',
      defaultActiveBg: '#07503F',
      defaultActiveBorderColor: '#B8C9A9',
      defaultActiveColor: '#FFFFFF',
      defaultShadow: 'none',
      fontWeight: 600,
    },
    Drawer: { colorBgElevated: '#F1EFDF', colorText: '#07503F' },
    Menu: { itemBg: 'transparent', itemColor: '#07503F', itemHoverBg: '#B8C9A9', itemHeight: 48 },
  },
}

function SiteWordmark({ to }) {
  return <Link className="wordmark" to={to} aria-label="Smart Farm trang chủ"><span className="wordmark-mark" aria-hidden="true"><i /><i /><i /></span>Smart Farm</Link>
}

export default function SiteHeader({ homepage = false }) {
  const [open, setOpen] = useState(false)
  const headerRef = useRef(null)
  const { pathname, hash } = useLocation()
  const currentLink = homepage ? hash : pathname
  const selectedHref = links.find(({ href }) => href === currentLink)?.href
    ?? (homepage ? links[0].href : /^\/thiet-bi(?:\/|$)/.test(pathname) ? '#rental' : undefined)
  const linkHref = href => !homepage && href.startsWith('#') ? '/' + href : href
  const currentItem = href => href === selectedHref ? (href === pathname ? 'page' : 'location') : undefined
  const owner = useAuth().activeRole === ROLES.FARM_OWNER
  const accountPath = owner ? '/app/my-consultations' : '/dang-nhap'
  const accountHref = useHref(accountPath)
  const openAccount = useLinkClickHandler(accountPath)
  const navigate = useNavigate()
  const closeMenu = () => setOpen(false)

  useEffect(() => {
    if (!open) return
    const desktop = window.matchMedia?.('(min-width: 992px)')
    if (!desktop) return

    const closeOnDesktop = () => {
      if (desktop.matches) setOpen(false)
    }
    closeOnDesktop()
    desktop.addEventListener('change', closeOnDesktop)
    return () => desktop.removeEventListener('change', closeOnDesktop)
  }, [open])

  useLayoutEffect(() => {
    if (!homepage) return
    const header = headerRef.current
    const hero = document.getElementById('home')
    if (!header || !hero) return

    const viewport = document.documentElement
    let start = 0
    let end = 0
    let frame = 0
    let opacity = -1

    function paint() {
      frame = 0
      const position = window.scrollY
      const progress = position >= end ? 1 : position <= start ? 0 : (position - start) / (end - start)
      const nextOpacity = progress * progress * (3 - 2 * progress)
      if (nextOpacity === opacity) return
      opacity = nextOpacity
      header.style.setProperty('--home-header-opacity', opacity)
    }

    function onScroll() {
      const position = window.scrollY
      if ((opacity === 0 && position <= start) || (opacity === 1 && position >= end)) return
      if (!frame) frame = window.requestAnimationFrame(paint)
    }

    function measure() {
      const headerHeight = header.getBoundingClientRect().height
      const heroBounds = hero.getBoundingClientRect()
      const heroTop = heroBounds.top + window.scrollY
      // Finish when the bottom of the fixed header clears the hero.
      end = heroTop + Math.max(0, heroBounds.height - headerHeight)
      start = Math.min(heroTop + heroBounds.height * .6, end)
      viewport.style.setProperty('--home-header-measured', `${headerHeight}px`)
      if (frame) window.cancelAnimationFrame(frame)
      paint()
    }

    const resizeObserver = new ResizeObserver(measure)
    resizeObserver.observe(header)
    resizeObserver.observe(hero)
    window.addEventListener('scroll', onScroll, { passive: true })
    window.addEventListener('pageshow', onScroll)
    measure()
    return () => {
      resizeObserver.disconnect()
      window.removeEventListener('scroll', onScroll)
      window.removeEventListener('pageshow', onScroll)
      if (frame) window.cancelAnimationFrame(frame)
      viewport.style.removeProperty('--home-header-measured')
    }
  }, [homepage])

  function activateMenuItem({ key, domEvent }) {
    // The link handles clicks on its label, including opening it in another tab.
    if (domEvent.target.closest('a')) return
    navigate(linkHref(key))
    closeMenu()
  }

  return (
    <ConfigProvider theme={siteHeaderTheme} wave={{ disabled: true }}>
      <Layout.Header ref={headerRef} className={homepage ? 'public-header home-header' : 'public-header'}>
        <Flex className="public-header-inner" align="center" justify="space-between">
          <SiteWordmark to={homepage ? '#home' : '/'} />
          <Flex component="nav" className="public-header-nav" align="center" aria-label="Điều hướng chính">
            {links.map(({ href, label }) => <Link key={href} to={linkHref(href)} aria-current={currentItem(href)}>{label}</Link>)}
          </Flex>
          <Flex align="center" gap={8}>
            <Button className="public-header-login" shape="round" href={accountHref} onClick={openAccount}>{owner ? 'Lịch sử tư vấn' : 'Đăng nhập'}</Button>
            <Button className="public-header-toggle" shape="circle" icon={<Icon name="menu" />} aria-label="Mở menu" aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen(true)} />
          </Flex>
        </Flex>
      </Layout.Header>
      <Drawer
        title="Điều hướng"
        rootClassName="public-nav-drawer"
        placement="right"
        size={320}
        open={open}
        onClose={closeMenu}
        afterOpenChange={(visible) => { if (!visible) closeMenu() }}
      >
        <Menu selectable={false} selectedKeys={[selectedHref]} aria-label="Điều hướng chính" onClick={activateMenuItem} items={links.map(({ href, label }) => ({
          key: href,
          label: <Link to={linkHref(href)} aria-current={currentItem(href)} onClick={closeMenu}>{label}</Link>,
        }))} />
      </Drawer>
    </ConfigProvider>
  )
}
