import { useEffect, useRef } from 'react'
import { useLocation } from 'react-router-dom'

export default function RouteScroll() {
  const { pathname, hash, key } = useLocation()
  const initialScroll = useRef(true)

  useEffect(() => {
    if (pathname !== '/') return

    function saveHomeScroll() {
      // The SPA can render after the browser tries to restore the position.
      try {
        window.sessionStorage.setItem(`smartFarmHomeScroll:${key}`, String(window.scrollY))
      } catch { /* Storage can be disabled by the browser. */ }
    }

    window.addEventListener('pagehide', saveHomeScroll)
    return () => window.removeEventListener('pagehide', saveHomeScroll)
  }, [pathname, key])

  useEffect(() => {
    // Router links do not trigger the browser's native cross-page anchor scroll.
    const frame = window.requestAnimationFrame(() => {
      const initial = initialScroll.current
      initialScroll.current = false
      if (initial && pathname === '/' && performance.getEntriesByType('navigation')[0]?.type === 'reload') {
        try {
          const storageKey = `smartFarmHomeScroll:${key}`
          const saved = window.sessionStorage.getItem(storageKey)
          window.sessionStorage.removeItem(storageKey)
          if (saved !== null && Number.isFinite(Number(saved))) {
            window.scrollTo({ top: Number(saved), left: 0, behavior: 'instant' })
            return
          }
        } catch { /* Fall back to native restoration. */ }
        if (!hash) return
      }

      if (hash) {
        let id = hash.slice(1)
        try { id = decodeURIComponent(id) } catch { /* Keep malformed hashes harmless. */ }
        const target = document.getElementById(id)
        if (target) {
          target.scrollIntoView()
          return
        }
      }
      window.scrollTo({ top: 0, left: 0, behavior: 'instant' })
    })
    return () => window.cancelAnimationFrame(frame)
  }, [pathname, hash, key])

  return null
}
