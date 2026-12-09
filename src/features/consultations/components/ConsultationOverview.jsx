import { SectionCard } from '../../../shared/ui'
import { channelLabels } from '../constants/consultationStatus.js'

export function ConsultationOverview({ row, admin }) {
  const contact = [
    ['Họ tên', row.customerName],
    ['Số điện thoại', row.phone && <a key="phone" href={'tel:' + row.phone}>{row.phone}</a>],
    ['Email', row.email && <a key="email" href={'mailto:' + row.email}>{row.email}</a>],
    ['Địa điểm nông trại', row.farmLocation],
  ]
  const request = [
    ['Dịch vụ quan tâm', row.serviceNeed],
    ['Diện tích (ha)', row.farmArea],
    ['Cây trồng', row.cropType],
    ['Hình thức khách mong muốn', channelLabels[row.preferredChannel]],
  ]
  return <>
    <div className="consultation-dashboard__overview">
      <ConsultationFacts title={admin ? 'Khách hàng và liên hệ' : 'Thông tin khách hàng'} fields={contact} />
      <ConsultationFacts title="Nhu cầu tư vấn" fields={request} />
    </div>
    <SectionCard title="Nội dung khách hàng gửi">
      <p className="consultation-dashboard__message">{row.content || 'Chưa cung cấp'}</p>
    </SectionCard>
  </>
}

export function ConsultationFacts({ title, fields, actions }) {
  return <SectionCard title={title} actions={actions}><ConsultationFactList fields={fields} /></SectionCard>
}

export function ConsultationFactList({ fields }) {
  return <dl className="consultation-dashboard__facts">
      {fields.map(([label, value]) => <div key={label}>
        <dt>{label}</dt>
        <dd>{value === '' || value == null ? <span>Chưa cung cấp</span> : value}</dd>
      </div>)}
    </dl>
}
