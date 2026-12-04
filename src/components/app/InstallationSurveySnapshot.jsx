import { memo, useMemo, useState } from 'react'
import EvidenceImages from './EvidenceImages'
import FarmZoneMap from './FarmZoneMap'
import ConsultationReportMap from './ConsultationReportMap'
import { validateLatitude, validateLongitude } from '../../utils/geo'

function mapGeometry(record) {
  return {
    boundary: record.boundary,
    latitude: record.latitude,
    longitude: record.longitude,
    fieldPoints: record.fieldPoints,
  }
}

const ApprovedSurveyMap = memo(function ApprovedSurveyMap({ snapshot }) {
  const [selected, setSelected] = useState('farm')
  const { farm, zones } = useMemo(() => JSON.parse(snapshot), [snapshot])
  return <ConsultationReportMap farm={farm} zones={zones} selected={selected}
    onSelect={setSelected} readOnly summary installationSnapshot />
})

export default function InstallationSurveySnapshot({ survey, zones, useReportMap = false }) {
  const [selectedZoneId, setSelectedZoneId] = useState(null)
  const mapZones = useMemo(() => zones.map(zone => ({
    ...zone, key: zone.key ?? String(zone.surveyZoneId), id: zone.surveyZoneId, areaHectares: zone.declaredAreaHa,
  })), [zones])
  const hasMapLocation = survey.boundary || mapZones.some(zone => zone.boundary) ||
    (validateLatitude(survey.latitude) && validateLongitude(survey.longitude))
  return <>
    {!useReportMap && <>
      <p>{survey.farmName} · {survey.address}</p>
      {survey.declaredArea != null && <p>Diện tích khai báo {survey.declaredArea} {survey.areaUnit}</p>}
    </>}
    {useReportMap
      ? (hasMapLocation ? <ApprovedSurveyMap snapshot={JSON.stringify({
        farm: mapGeometry(survey),
        zones: mapZones.map(zone => ({ key: zone.key, name: zone.name, crop: zone.crop, ...mapGeometry(zone) })),
      })} /> : <p>Chưa có tọa độ hoặc ranh giới trên báo cáo khảo sát.</p>)
      : <FarmZoneMap farm={survey} zones={mapZones} selectedZoneId={selectedZoneId ?? mapZones[0]?.id}
        onSelect={setSelectedZoneId} nodes={[]} />}
    {useReportMap ? <SnapshotFacts fields={[
      ['Trang trại', survey.farmName], ['Địa chỉ', survey.address],
      ['Diện tích khai báo', survey.declaredArea == null ? null : <>{survey.declaredArea} {survey.areaUnit}</>],
      ['Mô tả', survey.description], ['Nhu cầu giám sát', survey.monitoringNeeds], ['Ghi chú', survey.notes],
    ]} /> : [survey.description, survey.monitoringNeeds, survey.notes].filter(Boolean).map((value, index) => <p key={index}>{value}</p>)}
    <EvidenceImages images={survey.images ?? []} />
    {zones.map(zone => <section className={useReportMap ? 'consultation-dossier__zone' : undefined} key={zone.surveyZoneId}>
      <h4>{zone.name}</h4>
      {useReportMap ? <SnapshotFacts fields={[
        ['Cây trồng', zone.crop || 'Chưa ghi nhận'],
        ['Diện tích', zone.declaredAreaHa == null ? null : <>{zone.declaredAreaHa} ha</>],
        ['Địa hình', zone.terrain], ['Mô tả', zone.description], ['Nguồn điện', zone.power],
        ['Ghi chú nguồn điện', zone.powerNotes],
        ['Nhu cầu giám sát', (zone.monitoring ?? []).filter(Boolean).join(' · ')],
        ['Nhu cầu giám sát khác', zone.otherMonitoring], ['Vấn đề', zone.problem], ['Ghi chú', zone.notes],
      ]} /> : <>
      <p>Cây trồng {zone.crop || 'Chưa ghi nhận'}{zone.declaredAreaHa != null ? ` · ${zone.declaredAreaHa} ha` : ''}</p>
      {[zone.terrain, zone.description, zone.power, zone.powerNotes, ...(zone.monitoring ?? []), zone.otherMonitoring,
        zone.problem, zone.notes].filter(Boolean).map((value, index) => <p key={index}>{value}</p>)}
      </>}
      {zone.devices?.length > 0 && <ul>{zone.devices.map((device, index) => <li key={index}>
        {device.quantity} × {device.name || device.sku} {device.sku && `· SKU ${device.sku}`}
        {device.location && ` · ${device.location}`}{device.technicalSpecifications && ` · ${device.technicalSpecifications}`}
      </li>)}</ul>}
    </section>)}
  </>
}

function SnapshotFacts({ fields }) {
  return <dl className="consultation-dossier__facts">{fields.filter(([, value]) => Boolean(value)).map(([label, value]) =>
    <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
}
