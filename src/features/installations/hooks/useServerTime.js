import { useEffect, useState } from 'react'

export function useServerTime(serverTime, active) {
  const [now, setNow] = useState(() => Date.parse(serverTime))
  useEffect(() => {
    const origin = performance.now()
    const server = Date.parse(serverTime)
    const update = () => setNow(server + (active ? performance.now() - origin : 0))
    update()
    if (!active) return undefined
    const timer = window.setInterval(update, 1000)
    window.addEventListener('focus', update)
    document.addEventListener('visibilitychange', update)
    return () => {
      window.clearInterval(timer)
      window.removeEventListener('focus', update)
      document.removeEventListener('visibilitychange', update)
    }
  }, [serverTime, active])
  return now
}
