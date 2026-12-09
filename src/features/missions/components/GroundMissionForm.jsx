import { useRef, useState } from 'react'
import { availableGateways, validateMissionPlan } from '../api/planning'
import { DataTable, SectionCard, StatusBadge } from '../../../shared/ui'

export default function GroundMissionForm({ plan, update, operations, workspace, saving, onSave }) {
  const [error, setError] = useState('')
  const errorRef = useRef(null)
  const zones = workspace.zones.filter(zone => zone.farmId === Number(plan.farmId))
  const nodes = operations.sensorNodes.filter(node => zones.some(zone => zone.id === node.zoneId) && (!plan.zoneId || node.zoneId === Number(plan.zoneId)))
  const gateways = availableGateways(operations, plan.farmId, null, plan.missionId, plan.executionMode)
  const change = values => { update(values); setError('') }
  const submit = event => {
    event.preventDefault()
    const errors = validateMissionPlan(plan, operations, workspace).flat()
    if (errors.length) { setError(errors.join(' ')); requestAnimationFrame(() => errorRef.current?.focus()); return }
    onSave(false)
  }
  return <SectionCard title="Kế hoạch thu thập mặt đất" description="Raspberry Pi thu dữ liệu từ các nút cảm biến được giao trong thời gian đã lên lịch.">
    <form aria-label="Kế hoạch thu thập mặt đất" onSubmit={submit}>
      {error && <p role="alert" tabIndex={-1} ref={errorRef}>{error}</p>}
      <fieldset disabled={saving} className="management-form"><legend>Phạm vi và thiết bị</legend>
        <label className="mission-field">Tên nhiệm vụ<input name="name" required maxLength={150} value={plan.name} onChange={event => change({ name: event.target.value })} /></label>
        <label className="mission-field">Nông trại<select name="farmId" required value={plan.farmId} onChange={event => change({ farmId: event.target.value, zoneId: '', sensorIds: [], gatewayId: '' })}>
          <option value="">Chọn nông trại</option>{workspace.farms.map(farm => <option key={farm.id} value={farm.id}>{farm.name}</option>)}
        </select></label>
        <label className="mission-field">Khu vực thu thập<select name="zoneId" value={plan.zoneId} onChange={event => change({ zoneId: event.target.value, sensorIds: [] })}>
          <option value="">Toàn bộ nông trại</option>{zones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
        </select></label>
        <DataTable caption="Chọn cảm biến cần thu thập" rows={nodes} columns={[
          { key: 'select', header: 'Chọn', render: (_, node) => <input type="checkbox" name="sensorNodeIds" value={node.id} aria-label={`Chọn ${node.deviceCode}`} disabled={!node.isActive} checked={plan.sensorIds.includes(node.id)} onChange={event => change({ sensorIds: event.target.checked ? [...plan.sensorIds, node.id] : plan.sensorIds.filter(id => id !== node.id) })} /> },
          { key: 'deviceCode', header: 'Mã thiết bị' }, { key: 'name', header: 'Tên cảm biến' },
          { key: 'zoneId', header: 'Khu vực', render: id => zones.find(zone => zone.id === id)?.name },
          { key: 'status', header: 'Trạng thái', render: status => <StatusBadge status={status} /> },
        ]} />
        <label className="mission-field">Raspberry Pi / Gateway được phân công<select name="gatewayId" required value={plan.gatewayId} onChange={event => change({ gatewayId: event.target.value })}>
          <option value="">Chọn bộ thu</option>{gateways.map(gateway => <option key={gateway.id} value={gateway.id}>{gateway.code} · {gateway.name}</option>)}
        </select></label>
        {!gateways.length && <p>Chưa có bộ thu khả dụng thuộc hợp đồng thuê đang hiệu lực của nông trại.</p>}
      </fieldset>
      <fieldset disabled={saving} className="management-form"><legend>Lịch thực hiện · Giờ Việt Nam (UTC+7)</legend>
        <label className="mission-field">Bắt đầu dự kiến<input name="scheduledStartAt" required type="datetime-local" value={plan.scheduledLocal} onChange={event => change({ scheduledLocal: event.target.value })} /></label>
        <label className="mission-field">Kết thúc dự kiến<input name="scheduledEndAt" required type="datetime-local" value={plan.scheduledEndLocal} onChange={event => change({ scheduledEndLocal: event.target.value })} /></label>
        <label className="mission-field">Mục đích nhiệm vụ<textarea name="purpose" maxLength={2000} value={plan.purpose} onChange={event => change({ purpose: event.target.value })} /></label>
        <label className="mission-field">Ghi chú<textarea name="notes" maxLength={2000} value={plan.notes} onChange={event => change({ notes: event.target.value })} /></label>
      </fieldset>
      <p>Pi bắt đầu theo lịch sau khi máy chủ xác nhận quyền thu thập. Chỉ hoàn thành khi máy chủ đã nhận dữ liệu và kết quả; mục tiêu không có bản ghi mới sẽ không được tính thành công.</p>
      <div className="mission-actions"><button type="button" className="app-ui-button" disabled={saving} onClick={() => onSave(true)}>Lưu bản nháp</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={saving}>Lưu và lên lịch thu thập</button></div>
    </form>
  </SectionCard>
}
