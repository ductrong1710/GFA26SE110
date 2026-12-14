import { useEffect } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ConsultationButton from './ConsultationButton'
import Icon from '../../../shared/components/Icon'
import PublicDeviceCard from './PublicDeviceCard'

export default function PublicInformation() {
  const { data, loading, error, reload } = useApiQuery('homepage-public-devices', signal =>
    api.request('/api/public-devices', { auth: false, signal }), true, 0, { keepDataOnReload: true })
  useEffect(() => {
    window.addEventListener('focus', reload)
    return () => window.removeEventListener('focus', reload)
  }, [reload])
  return <>
  <section className="homepage-equipment" aria-labelledby="public-information-heading">
    <div id="rental" className="homepage-equipment-inner">
      <header className="homepage-equipment-heading">
        <h2 id="public-information-heading">Thiết bị cho nông trại</h2>
        <p>Khám phá một số thiết bị đang có và giá thuê tham khảo.</p>
      </header>
      {loading && <p className="homepage-equipment-message" role="status">Đang tải thiết bị…</p>}
      {error && <p className="homepage-equipment-message" role="alert">Chưa tải được thiết bị. <button onClick={reload}>Thử lại</button></p>}
      {data && !data.length && <p className="homepage-equipment-message">Chưa có thiết bị được công khai.</p>}
      {data?.length > 0 && <div className="homepage-equipment-list">
        {data.slice(0, 4).map(device => <PublicDeviceCard device={device} key={device.id} />)}
      </div>}
      <div className="homepage-equipment-actions"><Link className="homepage-equipment-all" to="/thiet-bi">
        Xem toàn bộ thiết bị <Icon name="arrow" size={15} />
      </Link></div>
    </div>
  </section>
  <section className="equipment-consultation" aria-labelledby="equipment-consultation-heading">
    <div className="equipment-consultation-inner page-width">
      <div className="equipment-consultation-copy">
        <h2 id="equipment-consultation-heading">Chưa biết chọn thiết bị nào?</h2>
      </div>
      <ConsultationButton />
    </div>
  </section>
  </>
}
