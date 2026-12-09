import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import Icon from '../../../shared/components/Icon'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import { DeviceRent, DeviceStock, measurementLabel } from '../components/PublicDeviceCard'
import SiteFooter from '../components/SiteFooter'
import SiteHeader from '../components/SiteHeader'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'

function DeviceImage({ url, title }) {
  const [failed, setFailed] = useState(false)
  return <div className="equipment-detail-image">
    {url && !failed ? <img src={url} alt={title} onError={() => setFailed(true)} /> :
      <div className="equipment-detail-image-empty"><Icon name="sensor" size={38} /><span>Chưa có ảnh thiết bị</span></div>}
  </div>
}

export default function EquipmentDetailPage() {
  const { id } = useParams()
  const validId = /^\d+$/.test(id) && Number(id) > 0 && Number(id) <= 2147483647
  const { data, loading, error, reload } = useApiQuery('public-device:' + id, signal =>
    api.request('/api/public-devices/' + id, { auth: false, signal, toast: false }), validId)
  const missing = !validId || error?.status === 404
  useEffect(() => { window.scrollTo({ top: 0, behavior: 'instant' }) }, [id])

  return <div className="equipment-page">
    <SiteHeader />
    <main className="equipment-detail">
      <Breadcrumb parents={[{ to: '/', label: 'Trang chủ' }, { to: '/thiet-bi', label: 'Thiết bị' }]}
        current={data?.title ?? 'Chi tiết thiết bị'} />
      {loading && <p role="status">Đang tải thông tin thiết bị…</p>}
      {missing && <h1>Không tìm thấy thiết bị</h1>}
      {error && !missing && <div role="alert">Chưa tải được thông tin thiết bị. <button type="button" onClick={reload}>Thử lại</button></div>}
      {data && <>
        <div className="equipment-detail-grid">
          <DeviceImage key={id + ':' + data.imageUrl} url={data.imageUrl} title={data.title} />
          <div className="equipment-detail-info">
            <DeviceStock quantity={data.availableQuantity} status={data.supplyStatus} />
            <h1>{data.title}</h1>
            {data.estimatedMonthlyRentVnd != null && <DeviceRent value={data.estimatedMonthlyRentVnd} />}
            {data.measurements?.length > 0 && <div>
              <h2>Chức năng đo</h2>
              <ul>{data.measurements.map((code, index) => <li key={index}>{measurementLabel(code)}</li>)}</ul>
            </div>}
            {data.technicalSpecifications && <details className="equipment-detail-specifications">
              <summary>Thông số kỹ thuật</summary><p>{data.technicalSpecifications}</p>
            </details>}
            <Link className="homepage-equipment-consult" to="/tu-van" state={{ deviceTitle: data.title }}>
              Đăng ký tư vấn thiết bị <Icon name="arrow" size={16} />
            </Link>
            <p className="equipment-detail-help">Kỹ sư nông nghiệp sẽ hỗ trợ chọn thiết bị phù hợp với trang trại của bạn.</p>
          </div>
        </div>
        <section className="equipment-detail-description" aria-labelledby="equipment-description-heading">
          <h2 id="equipment-description-heading">Mô tả sản phẩm</h2>
          <p>{data.body}</p>
        </section>
      </>}
    </main>
    <SiteFooter innerPage />
  </div>
}
