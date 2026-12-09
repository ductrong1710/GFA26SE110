import { useRef, useState } from 'react'
import { Tabs } from 'antd'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import Icon from '../../../shared/components/Icon'
import { BoundaryPointList } from '../../../shared/components/FieldBoundaryEditor'
import { StatusBadge } from '../../../shared/ui'
import { measurementLabel, productMeasurements } from '../utils/reportMeasurements.js'
import { power, verification } from '../utils/reportVerification.js'
import { number, ha, polygonHa } from '../utils/surveyArea.js'
import { ReviewFacts } from './ReportFacts.jsx'
import { ProposedDeviceMap } from './ProposedDeviceMap.jsx'

export function ZoneReviewDialog({ zone, checks, content, products, onDevicePointsChange, devices, onClose }) {
  const [activeTab, setActiveTab] = useState('information')
  const bodyRef = useRef(null)
  const selectTab = tab => {
    setActiveTab(tab)
    const dialog = bodyRef.current?.closest('dialog')
    if (dialog) dialog.scrollTop = 0
  }
  const zoneChecks = (checks ?? []).filter(check => check.id.startsWith(`zone:${zone.key}:`))
  const verified = zoneChecks.length > 0 && zoneChecks.every(check => check.verifiedBySurvey)
  const measurements = [...new Set((zone.deviceRecommendations ?? []).flatMap(item =>
    productMeasurements(item.measurementsJson ? item : products.find(product => product.id === item.publicContentId))))].map(measurementLabel)
  const tabs = [
    { key: 'information', label: 'Thông tin khu vực', children: <div className="report-zone-tab">
      <ReviewFacts fields={[
        ['Giai đoạn sinh trưởng', zone.growth], ['Tình trạng canh tác', zone.cropCondition],
        ['Điều kiện khu vực', zone.description], ['Nguồn điện', power[zone.power]], ['Địa hình', zone.terrain?.trim()],
      ].filter(([, value]) => value)} />
      <section className="report-zone-tab__section">
        <h3>Thông tin khảo sát</h3>
        <ReviewFacts className="report-zone-tab__survey" fields={[
          ['Nguồn thông tin', verification[zone.verification]], ['Ghi chú kỹ thuật', zone.notes], ['Ghi chú nguồn điện', zone.powerNotes],
        ]} />
      </section>
      {measurements.length > 0 && <section className="report-zone-tab__section">
        <h3>Chức năng đo</h3>
        <ul className="report-zone-tab__measurements">{measurements.map(label => <li key={label}>{label}</li>)}</ul>
      </section>}
      <BoundaryPointList shape={zone} label="Tọa độ ranh giới" />
    </div> },
    { key: 'devices', label: 'Thiết bị & vị trí', children: <div className="report-zone-tab">
      <ProposedDeviceMap content={content} products={products} zoneKey={zone.key}
        onChange={onDevicePointsChange} showEmptyMap />
      {devices}
    </div> },
  ]
  return <ManagementDialog title={<>
    <span>{zone.name || 'Khu vực'}</span>
    <StatusBadge status={verified ? 'SUCCESS' : 'WARNING'} label={verified ? 'Đã xác minh' : 'Còn mục chưa xác minh'} />
  </>} description="Chi tiết khu vực canh tác"
    className="report-review-zone-dialog report-zone-tabs-dialog" closeLabel="Đóng hộp thoại" onClose={onClose}>
    <div className="report-review-zone-dialog__body" ref={bodyRef}>
      <ReviewFacts className="report-review-stats report-zone-tabs-dialog__stats" fields={[
        ['Diện tích', ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa))],
        ['Thiết bị', (zone.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0)],
        ['Cây trồng', zone.crop],
      ]} />
      <Tabs className="report-zone-tabs" activeKey={activeTab} onChange={selectTab} animated={false} items={tabs} />
    </div>
    <footer className="report-zone-tabs-dialog__footer">
      <button type="button" className="app-ui-button" onClick={onClose}>Đóng</button>
      <button type="button" className="app-ui-button app-ui-button--primary"
        onClick={() => selectTab(activeTab === 'information' ? 'devices' : 'information')}>
        {activeTab === 'information' ? 'Xem thiết bị' : 'Xem thông tin'} <Icon name="chevron" size={16} />
      </button>
    </footer>
  </ManagementDialog>
}
