import { useId } from 'react'

export function VisitCountdown({ deadline, now, hasFee }) {
  const labelId = useId()
  const remaining = Math.max(0, Math.ceil((deadline - now) / 1000))
  const days = Math.floor(remaining / 86400)
  const time = [Math.floor(remaining / 3600) % 24, Math.floor(remaining / 60) % 60, remaining % 60]
    .map(value => String(value).padStart(2, '0')).join(':')
  return <dl className="consultation-visit__feedback consultation-visit__countdown">
    <dt id={labelId}>{hasFee ? 'Còn lại đến hạn thanh toán' : 'Còn lại đến lúc chuẩn bị'}</dt>
    <dd>
      {remaining > 0
        ? <span role="timer" aria-labelledby={labelId}>{days ? `${days} ngày ` : ''}{time}</span>
        : <span role="status">{hasFee ? 'Đã hết hạn thanh toán' : 'Đã đến lúc chuẩn bị'}</span>}
    </dd>
  </dl>
}
