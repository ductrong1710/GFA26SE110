import { useMemo, useState } from 'react'
import { Button, Collapse, Descriptions, Empty, Modal, Select } from 'antd'
import ConsultationReportMap from '../../consultations/components/ConsultationReportMap'
import { calculatePolygonArea, normalizePolygonGeoJson } from '../../../shared/utils/geo'
import '../../consultations/styles/online-consultation-report.css'
import '../styles/installation-survey-modal.css'

const missing = 'Chưa có thông tin'
const formatArea = value => value == null ? null : value.toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'
const facts = entries => entries.filter(([, value]) => value != null && value !== '')
  .map(([label, children]) => ({ key: label, label, children }))

function surveyBoundary(boundary) {
  if (!boundary) return null
  try { return normalizePolygonGeoJson(boundary) } catch { return null }
}

function EquipmentList({ devices }) {
  if (!devices.length) return <p>Không có thiết bị đề xuất cho khu vực này.</p>
  return <ul className="survey-equipment">{devices.map((device, index) => <li key={device.id ?? index}>
    <div>
      <strong>{device.name || device.sku || missing}</strong>
      {device.sku && <span>SKU {device.sku}</span>}
      {device.location && <span>Vị trí đề xuất · {device.location}</span>}
      {device.technicalSpecifications && <details>
        <summary>Thông số và chức năng</summary><p>{device.technicalSpecifications}</p>
      </details>}
    </div>
    <strong aria-label={'Số lượng ' + device.quantity}>× {device.quantity}</strong>
  </li>)}</ul>
}

function SurveyContent({ survey, lines }) {
  const { farm, zones, mapZones } = useMemo(() => {
    const zones = (survey.zones ?? []).filter(zone => zone.surveyZoneId > 0).map(zone => ({
      ...zone, name: zone.name || 'Khu vực #' + zone.surveyZoneId,
      key: String(zone.surveyZoneId), boundary: surveyBoundary(zone.boundary),
    }))
    return { farm: { boundary: surveyBoundary(survey.boundary) }, zones, mapZones: zones.filter(zone => zone.boundary) }
  }, [survey])
  const [zoneKey, setZoneKey] = useState(null)
  const zone = zones.find(item => item.key === zoneKey) ?? zones[0]
  const hasMap = Boolean(farm.boundary || mapZones.length)
  const farmDevices = lines.filter(line => line.equipmentScope === 'FARM').map(line => ({
    id: line.id, name: line.productName || line.deviceType, quantity: line.quantity, location: line.installationLocation,
  }))
  const address = survey.address?.trim()
  const mapsLink = /^https:\/\/(?:maps\.app\.goo\.gl\/[\w-]+\/?$|(?:www\.)?google\.com(?:\.vn)?\/maps(?:[/?]|$))/i.test(address ?? '')
  const extraFarm = facts([['Mô tả', survey.description], ['Ghi chú AE', survey.notes]])

  function selectZone(key) {
    if (key !== 'farm') setZoneKey(key)
  }

  return <div className="survey-dossier">
    <Descriptions layout="vertical" size="small" column={{ xs: 1, sm: 2, lg: 3 }} items={facts([
      ['Trang trại', survey.farmName || missing], ['Khách hàng', survey.customerName || missing],
      ['Số Zone', zones.length],
      ['Địa chỉ', mapsLink ? <a href={address} target="_blank" rel="noreferrer">Mở Google Maps</a> : address || missing],
      ['Nhu cầu giám sát', survey.monitoringNeeds || missing],
    ])} />
    {extraFarm.length > 0 && <Collapse size="small" items={[{
      key: 'farm', label: 'Xem thêm thông tin trang trại',
      children: <Descriptions size="small" column={1} items={extraFarm} />,
    }]} />}
    <div className="survey-dossier-grid">
      <section className="survey-map">
        <h3>Bản đồ khảo sát</h3>
        {hasMap ? <ConsultationReportMap farm={farm} zones={mapZones} selected={zone?.key ?? 'farm'}
          onSelect={selectZone} readOnly installationSnapshot surveyModal />
          : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Báo cáo chưa có tọa độ hoặc ranh giới hợp lệ." />}
      </section>
      <section className="survey-zone">
        {zone ? <>
          <label htmlFor="survey-modal-zone">Khu vực đang xem</label>
          <Select id="survey-modal-zone" showSearch optionFilterProp="label" value={zone.key} onChange={selectZone}
            options={zones.map(item => ({ value: item.key, label: item.name }))} />
          <Descriptions layout="vertical" size="small" column={2} items={facts([
            ['Cây trồng', zone.crop || missing], ['Diện tích khai báo', formatArea(zone.declaredAreaHa)],
            ['Diện tích theo ranh giới', zone.boundary && formatArea(calculatePolygonArea(zone.boundary) / 10000)],
            ['Địa hình', zone.terrain], ['Mô tả', zone.description],
            ['Nguồn điện', zone.power === 'GRID' ? 'Điện lưới' : zone.power],
            ['Ghi chú nguồn điện', zone.powerNotes],
            ['Nhu cầu giám sát', [...(zone.monitoring ?? []), zone.otherMonitoring].filter(Boolean).join(' · ')],
            ['Vấn đề hiện tại', zone.problem], ['Ghi chú AE', zone.notes],
          ])} />
          <h3>Thiết bị đề xuất — {zone.name}</h3>
          <EquipmentList devices={zone.devices ?? []} />
        </> : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Hồ sơ chưa có dữ liệu khu vực." />}
      </section>
    </div>
    {farmDevices.length > 0 && <section>
      <h3>Thiết bị dùng chung toàn trang trại</h3>
      <EquipmentList devices={farmDevices} />
    </section>}
  </div>
}

export default function InstallationSurveyModal({ survey, lines, open, onClose }) {
  return <Modal title={<div className="survey-modal-title">
    <div>Hồ sơ khảo sát và đề xuất thiết bị</div>
    <p>{survey.farmName || 'Chưa có tên trang trại'} · Báo cáo khảo sát của AE</p>
  </div>} open={open} onCancel={onClose} destroyOnHidden centered width={1160} className="installation-survey-modal"
    footer={<Button onClick={onClose}>Đóng</Button>}>
    <SurveyContent survey={survey} lines={lines} />
  </Modal>
}
