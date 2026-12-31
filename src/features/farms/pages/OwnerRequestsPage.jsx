import { requestHistoryLabel } from '../../../shared/hooks/useRequestBreadcrumbs'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import RequestHistory from './RequestHistory'
import { useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { SectionCard } from '../../../shared/ui'
import { RentalSupplementZoneAction } from '../../rentals/components/RentalSupplementZoneAction'
import { ZoneExpansionFarmAction } from '../../rentals/components/ZoneExpansionFarmAction'
import './owner-requests.css'

const types = [
  ['equipment', 'Thuê thêm thiết bị', 'Bổ sung thiết bị cho khu vực hiện có.'],
  ['expansion', 'Thuê cho khu vực mới', 'Đăng ký tư vấn mở rộng phạm vi lắp đặt.'],
  ['incident', 'Báo sự cố thiết bị', 'Báo thiết bị hỏng hoặc mất kết nối.'],
  ['crop', 'Hỗ trợ cây trồng', 'Hỏi kỹ sư về cây trồng và mùa vụ.'],
]

export default function OwnerRequestsPage() {
  const { currentFarm, farmWorkspace: { farms, zones } } = useOutletContext()
  const [params, setParams] = useSearchParams()
  const history = params.has('history')
  const [type, setType] = useState('')
  const [farmId, setFarmId] = useState(currentFarm?.id)
  const [zoneId, setZoneId] = useState('')
  const farm = farms.find(item => item.id === farmId) ?? farms[0]
  const options = farm ? zones.filter(item => item.farmId === farm.id) : []
  const zone = options.find(item => item.id === zoneId) ?? (options.length === 1 ? options[0] : null)
  const rental = type === 'equipment' || type === 'expansion'
  return <>
    {history && <Breadcrumb parents={[{ to: '/app/requests', label: 'Gửi yêu cầu' }]} current={requestHistoryLabel(params.get('history'))} />}
    <SectionCard title={history ? 'Lịch sử yêu cầu' : 'Gửi yêu cầu'} actions={
    <button className="app-ui-button" type="button" onClick={() => setParams(history ? {} : { history: type || 'incident' })}>
      {history ? 'Tạo yêu cầu' : 'Lịch sử yêu cầu'}
    </button>}>
    {history ? <RequestHistory farms={farms} types={types} /> : (
    <div className="owner-requests">
      <div className="owner-requests__choices">
        <article>
          <Link className="owner-requests__new" to="/app/my-consultations/new">
            <strong>Tư vấn vườn mới</strong><span>Gửi thông tin vườn và nhu cầu tư vấn.</span>
          </Link>
          <Link className="owner-requests__history" to="/app/my-consultations">Lịch sử tư vấn</Link>
        </article>
        {types.map(([key, title, description]) => <article key={key}>
          <button type="button" aria-pressed={type === key} onClick={() => setType(key)}>
            <strong>{title}</strong><span>{description}</span>
          </button>
          <Link className="owner-requests__history" aria-label={'Xem lịch sử ' + title.toLowerCase()}
            to={'?history=' + key}>Xem lịch sử</Link>
        </article>)}
      </div>
      {rental && !farm && <p>Chưa có nông trại để đăng ký thuê.</p>}
      {rental && farm && <div className="owner-requests__fields">
        <label>Nông trại
          <select disabled={farms.length === 1} value={farm.id} onChange={event => { setFarmId(Number(event.target.value)); setZoneId('') }}>
            {farms.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
          </select>
        </label>
        {type === 'equipment' && (options.length ? <label>Khu vực
          <select value={zone?.id ?? ''} onChange={event => setZoneId(Number(event.target.value))}>
            <option value="" disabled>Chọn khu vực</option>
            {options.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
          </select>
        </label> : <p>Nông trại này chưa có khu vực để thuê thêm thiết bị.</p>)}
      </div>}
      {type === 'equipment' && zone && <RentalSupplementZoneAction key={zone.id} zoneId={zone.id} showEligibility />}
      {type === 'expansion' && farm && <ZoneExpansionFarmAction key={farm.id} farmId={farm.id} showEligibility />}
      {type === 'incident' && <Link className="app-ui-button app-ui-button--primary" to="/app/device-incidents/new">Tạo phiếu báo sự cố</Link>}
      {type === 'crop' && <Link className="app-ui-button app-ui-button--primary" to="/app/crop-support">Mở biểu mẫu hỗ trợ cây trồng</Link>}
    </div>)}
  </SectionCard></>
}
