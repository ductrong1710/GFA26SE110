import { useEffect, useState } from 'react'

export function PaymentClock({ expiresAt }) {
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const seconds = Math.max(0, Math.ceil((Date.parse(expiresAt) - now) / 1000))
  return <p>{seconds ? 'Còn ' + [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60].map(x => String(x).padStart(2, '0')).join(':')
    : 'Đã đến hạn. Hãy kiểm tra trạng thái thanh toán.'}</p>
}
