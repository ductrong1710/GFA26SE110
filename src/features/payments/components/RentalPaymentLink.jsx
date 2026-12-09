import { useEffect, useRef, useState } from 'react'
import { QRCode } from 'antd'
import { displayVietnameseTime } from '../../../shared/utils/display'

export const rentalPaymentLabels = {
  NOT_CREATED: 'Đang chuẩn bị tạo liên kết', CREATING: 'Đang tạo liên kết thanh toán',
  LINK_CREATION_FAILED: 'Tạo liên kết thất bại', FAILED: 'Tạo liên kết thất bại',
  LINK_UNCONFIRMED: 'Cần đối soát', RECONCILIATION_REQUIRED: 'Cần đối soát',
  PENDING: 'Chờ thanh toán', EXPIRED: 'Đã hết hạn', SUCCEEDED: 'Đã thanh toán',
  CANCELLED: 'Đã hủy',
}

export function usePaymentRemaining(expiresAt, onExpired) {
  const deadline = expiresAt ? Date.parse(expiresAt) : NaN
  const [now, setNow] = useState(Date.now)
  const refreshedDeadline = useRef(null)
  const remaining = Number.isFinite(deadline) ? Math.max(0, Math.ceil((deadline - Math.max(now, Date.now())) / 1000)) : null
  useEffect(() => {
    if (!Number.isFinite(deadline)) return
    const timer = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [deadline])
  useEffect(() => {
    if (remaining === 0 && refreshedDeadline.current !== deadline) {
      refreshedDeadline.current = deadline
      onExpired?.()
    }
  }, [deadline, remaining, onExpired])
  return remaining
}

export default function RentalPaymentLink({ link, remaining, children }) {
  if (!link || !remaining) return null
  const time = [Math.floor(remaining / 3600), Math.floor(remaining / 60) % 60, remaining % 60]
    .map(value => String(value).padStart(2, '0')).join(':')
  return <div className="consultation-payment__checkout">
    {!!link.qrCode && <QRCode value={link.qrCode} size={156} aria-label="Mã QR thanh toán PayOS" />}
    <div>
      <p>Hiệu lực đến {displayVietnameseTime(link.expiresAt)}</p>
      <p>Còn lại <time>{time}</time></p>
      {children}
      {link.checkoutUrl && <a className="app-ui-button" href={link.checkoutUrl} target="_blank" rel="noreferrer"
        onClick={event => { if (Date.parse(link.expiresAt) <= Date.now()) event.preventDefault() }}>Mở liên kết thanh toán</a>}
    </div>
  </div>
}