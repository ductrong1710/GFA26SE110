import PaymentStatus from '../components/PaymentStatus'
import { useEffect, useState } from 'react'
import { useLocation, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import Icon from '../../../shared/components/Icon'
import '../styles/payos-return.css'

const labels = {
  SUCCEEDED: 'PayOS đã xác nhận thanh toán thành công.',
  FAILED: 'Giao dịch chưa hoàn tất. Bạn có thể quay lại liên kết thanh toán hoặc liên hệ quản trị viên.',
  CANCELLED: 'Liên kết đặt cọc đã được hủy. Vui lòng liên hệ nhân viên tư vấn để được hỗ trợ.',
  EXPIRED: 'Liên kết thanh toán đã hết hạn. Vui lòng liên hệ nhân viên tư vấn để được hỗ trợ.',
  RECONCILIATION_REQUIRED: 'Chưa xác định được kết quả thanh toán. Nhân viên hỗ trợ sẽ kiểm tra giao dịch.',
  PENDING: 'Đang chờ PayOS xác nhận giao dịch.',
  CREATING: 'Đang kiểm tra giao dịch với PayOS.',
}

export default function PayOsReturnPage({ cancelled = false }) {
  const [params] = useSearchParams()
  const location = useLocation()
  const token = params.get('token') ?? ''
  const [status, setStatus] = useState(null)
  const [receipt, setReceipt] = useState(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(true)
  const [refresh, setRefresh] = useState(0)

  useEffect(() => {
    setStatus(null)
    setReceipt(null)
    if (!/^[a-fA-F0-9]{64}$/.test(token)) { setLoading(false); return undefined }
    const controller = new AbortController()
    let timer
    let attempts = 0
    async function load() {
      setLoading(true); setError('')
      try {
        const result = await api.request(`/api/payments/payos/public/${token}`, {
          method: 'GET', auth: false, retry: false, signal: controller.signal,
        })
        if (controller.signal.aborted) return
        setStatus(result.status)
        if (result.status === 'SUCCEEDED') {
          const details = await api.request(`/api/payments/payos/public/${token}/receipt`, {
            method: 'GET', auth: false, retry: false, signal: controller.signal,
          })
          if (!controller.signal.aborted) setReceipt(details)
        }
        if (['CREATING', 'PENDING'].includes(result.status) && ++attempts < 12)
          timer = setTimeout(load, 5000)
      } catch (err) { if (!controller.signal.aborted) setError(err.message) }
      finally { if (!controller.signal.aborted) setLoading(false) }
    }
    load()
    return () => { controller.abort(); clearTimeout(timer) }
  }, [token, refresh, location.pathname])

  const title = cancelled ? 'Thanh toán chưa hoàn tất' : 'Trạng thái thanh toán PayOS'
  const message = status === 'SUCCEEDED' ? labels.SUCCEEDED
    : cancelled && ['PENDING', 'CREATING'].includes(status) ? 'Bạn đã quay lại trước khi thanh toán hoàn tất. Trạng thái vẫn đang được kiểm tra.'
      : labels[status] ?? (error ? 'Không thể tra cứu trạng thái lúc này.' : 'Đang xác minh trạng thái thanh toán.')

  if (status === 'SUCCEEDED') {
    const paidAt = receipt?.paidAt ? new Date(receipt.paidAt) : null
    const timeOptions = { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }
    const paymentLabel = { SITE_VISIT: 'Chi phí tư vấn tại vườn', RENTAL_DEPOSIT: 'Đặt cọc thuê thiết bị' }
    return <main className="payos-return"><section className="payos-return__card">
      <div className="payos-return__mark"><Icon name="check" size={38} /></div>
      <h1>Thanh toán thành công</h1>
      <p>Giao dịch của bạn đã được xác nhận thành công.</p>
      {receipt ? <>
        <div className="payos-return__amount"><span>Số tiền đã thanh toán</span>
          <strong>{new Intl.NumberFormat('vi-VN').format(receipt.amountVnd)} đ</strong></div>
        <dl className="payos-return__details">
          <div><dt>Nội dung thanh toán</dt><dd>{paymentLabel[receipt.paymentType] ?? 'Thanh toán qua PayOS'}</dd></div>
          <div><dt>Mã giao dịch</dt><dd>{receipt.orderCode}</dd></div>
          {paidAt && Number.isFinite(paidAt.getTime()) && <div><dt>Thời gian thanh toán</dt>
            <dd>{paidAt.toLocaleTimeString('vi-VN', timeOptions)} · {paidAt.toLocaleDateString('vi-VN', {
              timeZone: timeOptions.timeZone, day: '2-digit', month: '2-digit', year: 'numeric',
            })}</dd></div>}
          <div><dt>Cổng thanh toán</dt><dd>PayOS</dd></div>
          <div><dt>Trạng thái</dt><dd className="payos-return__paid"><Icon name="check" size={16} /> Đã thanh toán</dd></div>
        </dl>
      </> : error ? <p role="alert">Chưa tải được chi tiết giao dịch. <button type="button" onClick={() => setRefresh(value => value + 1)}>Thử lại</button></p>
        : <p role="status">Đang tải chi tiết giao dịch…</p>}
    </section></main>
  }

  return <main className="account-screen"><section className="account-form-panel"><div className="account-form-content">
    <h1>{title}</h1>
    {/^[a-fA-F0-9]{64}$/.test(token) ? <>
      {!error && <p role="status">{['PENDING', 'EXPIRED'].includes(status) ? <PaymentStatus status={status} label={message} /> : message}</p>}
      {error && <p role="alert">{error}</p>}
      {status === 'RECONCILIATION_REQUIRED' && <p>Vui lòng không thanh toán lại cho đến khi nhân viên xác nhận kết quả.</p>}
      <button type="button" className="account-submit" disabled={loading} onClick={() => setRefresh(value => value + 1)}>Cập nhật trạng thái</button>
    </> : <p role="alert">Liên kết tra cứu không hợp lệ hoặc đã hết hạn.</p>}
  </div></section></main>
}
