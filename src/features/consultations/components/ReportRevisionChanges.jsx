import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'

export function ReportRevisionChanges({ consultationId, previous, content }) {
  const [open, setOpen] = useState(false)
  const query = useApiQuery('report-comparison:' + consultationId + ':' + previous.id,
    signal => api.request('/api/consultations/' + consultationId + '/online-report',
      { query: { focusReportId: previous.id }, signal }), open)
  const before = query.data?.find(item => item.id === previous.id)?.content
  const farmFields = { farmName: 'Tên nông trại', address: 'Địa chỉ', declaredArea: 'Diện tích khai báo', areaUnit: 'Đơn vị diện tích',
    crop: 'Cây trồng', description: 'Hiện trạng', monitoringNeeds: 'Nhu cầu', boundary: 'Ranh giới nông trại', devicePoints: 'Điểm và liên kết thiết bị' }
  const changed = (a, b) => JSON.stringify(a ?? null) !== JSON.stringify(b ?? null)
  const oldZones = new Map((before?.zones ?? []).map(zone => [zone.key, zone]))
  const newZones = new Map(content.zones.map(zone => [zone.key, zone]))
  const zoneChanges = before ? [...new Set([...oldZones.keys(), ...newZones.keys()])].flatMap(key => {
    const old = oldZones.get(key)
    const current = newZones.get(key)
    if (!old) return ['Thêm khu vực ' + current.name]
    if (!current) return ['Bỏ khu vực ' + old.name]
    return changed(old, current) ? ['Cập nhật khu vực ' + current.name] : []
  }) : []
  const changes = before ? [...Object.entries(farmFields).filter(([key]) => changed(before[key], content[key]))
    .map(([, label]) => label), ...zoneChanges] : []
  return <details onToggle={event => setOpen(event.currentTarget.open)}>
    <summary>So sánh nội dung với phiên bản {previous.revision}</summary>
    <ApiState vietnamese {...query} />
    {before && (changes.length ? <ul>{changes.map((label, index) => <li key={index}>{label}</li>)}</ul>
      : <p>Chưa thấy thay đổi trong nông trại, khu vực và phương án thiết bị.</p>)}
  </details>
}
