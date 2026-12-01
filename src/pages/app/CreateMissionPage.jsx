import { displayStatus } from '../../utils/vietnamese.js'
import ApiState from '../../components/app/ApiState'
import { useState } from 'react'
import { Link, useNavigate, useOutletContext } from 'react-router-dom'
import { useOperations } from '../../context/OperationsContext'
import { emptyMissionPlan, groupCollectionPoints, availableUavs, availableGateways, validateMissionPlan } from '../../services/api/planning'
import { isTello, makeTelloPoints } from '../../services/api/telloPlanning'
import { getGatewayLastSync } from '../../services/api/selectors'
import { displayTime } from '../../utils/display'
import { PageHeader, SectionCard, DataTable, StatusBadge, BatteryIndicator, EmptyState } from '../../components/app/ui'
import MissionRouteMap from '../../components/app/MissionRouteMap'
import WaypointEditor from '../../components/app/WaypointEditor'
import '../../styles/missions.css'

const steps = ["Chọn nông trại", "Chọn cảm biến", "Thiết lập điểm thu thập", "Thiết lập điểm hành trình", "Kiểm tra tuyến", "Gán thiết bị bay", "Gán bộ thu di động", "Kiểm tra và xác thực"]

export default function CreateMissionPage() {
  const { operations, missionWizard, setMissionWizard, savePlannedMission, loading, error: loadError, reload } = useOperations()
  const { farmWorkspace } = useOutletContext()
  const navigate = useNavigate()
  const { step, plan } = missionWizard
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)
  const update = (values) => { setMissionWizard({ step, plan: { ...plan, ...values } }); setError(''); setNotice('') }
  const go = (value) => { setMissionWizard({ step: value, plan }); setError(''); setNotice('') }
  const farm = farmWorkspace.farms.find(({ id }) => id === Number(plan.farmId))
  const nodes = operations.sensorNodes.filter((node) => farmWorkspace.zones.find(({ id }) => id === node.zoneId)?.farmId === farm?.id)
  const zoneNodes = plan.zoneId ? nodes.filter(node => node.zoneId === Number(plan.zoneId)) : nodes
  const selected = zoneNodes.filter(({ id }) => plan.sensorIds.includes(id))
  const errors = validateMissionPlan(plan, operations, farmWorkspace)
  const setPoints = (points) => update({ points, waypoints: [] })
  const changePoint = (id, values) => setPoints(plan.points.map((point) => point.id === id ? { ...point, ...values } : point))
  const save = async (draft) => { setSaving(true); try { const id = await savePlannedMission(farmWorkspace, draft); if (draft) setNotice("Đã lưu nhiệm vụ chờ. Tiếp tục tại trang Nhiệm vụ."); else navigate(`/app/missions/${id}`) } catch (cause) { setError(cause.message) } finally { setSaving(false) } }
  const next = () => { const problems = errors.slice(0, step).flat(); if (problems.length) setError(problems.join(' ')); else go(step + 1) }

  const chosenUav = operations.uavs.find(({ id }) => id === Number(plan.uavId))
  const tello = isTello(chosenUav)
  const chooseUav = (uavId) => {
    const changesMode = tello !== isTello(operations.uavs.find(u => u.id === Number(uavId)))
    update({ uavId, gatewayId: '', ...(changesMode ? { points: [], waypoints: [] } : {}) })
    if (changesMode) { setMissionWizard(current => ({ ...current, step: Math.min(current.step, 3) })); setNotice("Đã đổi chế độ tọa độ thiết bị bay. Thiết lập điểm thu thập và tạo lại tuyến.") }
  }
  const routeMap = <MissionRouteMap tello={tello} farm={farm} nodes={selected} points={plan.points} waypoints={plan.waypoints} />
  const chosenGateway = operations.gateways.find(({ id }) => id === Number(plan.gatewayId))
  return <div className="app-ui missions-page">
    <ApiState loading={loading} error={loadError} reload={reload} />
    <PageHeader eyebrow="LẬP KẾ HOẠCH NHIỆM VỤ" title={plan.missionId ? "Tiếp tục bản nháp nhiệm vụ" : "Tạo nhiệm vụ"} description="Lập kế hoạch thu thập cảm biến, rồi kiểm tra tuyến và thiết bị." actions={<Link className="app-ui-button" to="/app/missions">Về danh sách nhiệm vụ</Link>} />
    <label className="mission-field">Thiết bị bay lập kế hoạch<select aria-label="Thiết bị bay lập kế hoạch" value={plan.uavId} onChange={event => chooseUav(event.target.value)}><option value="">Chọn thiết bị bay trước khi lập tuyến</option>{availableUavs(operations, plan.farmId, plan.missionId).map(uav => <option key={uav.id} value={uav.id}>{uav.code} · {uav.model ?? "Thiết bị bay thông thường"}</option>)}</select></label>
    {tello && <p role="note">Tello dùng tọa độ đo từ điểm cất cánh: X phía trước, Y bên phải theo hướng ban đầu. Lên lịch rồi kết nối Wi-Fi bộ thu để bắt đầu tại đó. Lên lịch không tự khởi hành thiết bị bay.</p>}
    <ol className="mission-steps" aria-label="Các bước lập nhiệm vụ">{steps.map((label, index) => <li key={label}><button aria-current={step === index + 1 ? 'step' : undefined} disabled={index + 1 > step} onClick={() => go(index + 1)}><span>{index + 1}</span>{label}</button></li>)}</ol>
    <p className="mission-muted">Bước {step} trên 8 · Kế hoạch được lưu trên hệ thống.</p>
    {notice && <p role="status" className="mission-success">{notice}</p>}{error && <p role="alert" className="mission-error">{error}</p>}
    <SectionCard title={steps[step - 1]}>
      {step === 1 && <><label className="mission-field">Tên nhiệm vụ<input maxLength={120} value={plan.name} onChange={(event) => update({ name: event.target.value })} placeholder="Ví dụ: Thu thập dữ liệu đất buổi chiều" /></label><div className="mission-choices">{farmWorkspace.farms.map((item) => <label className="mission-choice" key={item.id}><input type="radio" name="farm" checked={Number(plan.farmId) === item.id} onChange={() => update({ ...emptyMissionPlan(), missionId: plan.missionId, name: plan.name, farmId: item.id })} /><strong>{item.name}</strong><span>{item.description}</span><small>{farmWorkspace.zones.filter(({ farmId }) => farmId === item.id).length} khu vực · {item.latitude}, {item.longitude}</small></label>)}</div></>}
      {step === 2 && <><p>{farm?.name} · {selected.length} đã chọn. Không thể chọn cảm biến đã tắt.</p><label className="mission-field">Khu vực nhiệm vụ<select value={plan.zoneId ?? ''} onChange={e => update({ zoneId: e.target.value, sensorIds: [], points: [], waypoints: [] })}><option value="">Toàn nông trại</option>{farmWorkspace.zones.filter(z => z.farmId === farm.id).map(z => <option key={z.id} value={z.id}>{z.name}</option>)}</select></label><DataTable caption="Chọn cảm biến cần thu thập" rows={zoneNodes} columns={[
        { key: 'select', header: "Chọn", render: (_, node) => <input type="checkbox" aria-label={`Chọn ${node.deviceCode}`} disabled={!node.isActive} checked={plan.sensorIds.includes(node.id)} onChange={(event) => update({ sensorIds: event.target.checked ? [...plan.sensorIds, node.id] : plan.sensorIds.filter((id) => id !== node.id), points: [], waypoints: [] })} /> },
        { key: 'deviceCode', header: "Mã thiết bị" }, { key: 'name', header: "Tên" }, { key: 'zoneId', header: "Khu vực", render: (id) => farmWorkspace.zones.find((zone) => zone.id === id)?.name },
        { key: 'status', header: "Trạng thái", render: (value) => <StatusBadge status={value} /> }, { key: 'batteryPercent', header: "Pin", render: (value) => <BatteryIndicator value={value} /> },
      ]} /></>}
      {step === 3 && <><p>Gom cảm biến gần nhau thành điểm thu thập. Mỗi cảm biến gắn với một điểm hành trình. Có thể nhập tọa độ còn thiếu. Đổi điểm sẽ xóa kế hoạch hành trình cũ.</p>
        <div className="mission-actions"><button className="app-ui-button" onClick={() => setPoints(tello ? makeTelloPoints(selected) : groupCollectionPoints(selected))}>{tello ? "Tạo điểm cục bộ" : "Tự gom nhóm cảm biến"}</button><button className="app-ui-button" onClick={() => setPoints([...plan.points, { id: Math.max(0, ...plan.points.map(({ id }) => id)) + 1, name: `Điểm thu thập ${plan.points.length + 1}`, ...(tello ? { x: '', y: '' } : { latitude: farm.latitude, longitude: farm.longitude }), sensorIds: [] }])}>Thêm điểm thu thập</button></div>
        {routeMap}<div className="mission-choices">{plan.points.map((point) => <div className="mission-point" key={point.id}><label>Tên<input aria-label={`Điểm ${point.id} tên`} value={point.name} onChange={(event) => changePoint(point.id, { name: event.target.value })} /></label>{(tello ? ['x', 'y'] : ['latitude', 'longitude']).map(axis => <label key={axis}>{tello ? axis === 'x' ? "Phía trước (m)" : "Bên phải (m)" : axis}<input aria-label={`Điểm ${point.id} ${axis}`} type="number" step={tello ? '0.01' : 'any'} value={point[axis] ?? ''} onChange={event => changePoint(point.id, { [axis]: event.target.value })} /></label>)}<small>{point.sensorIds.length} cảm biến mục tiêu</small><button className="app-ui-button" onClick={() => setPoints(plan.points.filter(({ id }) => id !== point.id))}>Xóa {point.name}</button></div>)}</div>
        <div className="mission-assignments">{selected.map((node) => <label key={node.id}>{node.deviceCode}<select aria-label={`Điểm thu thập cho ${node.deviceCode}`} value={plan.points.find(({ sensorIds }) => sensorIds.includes(node.id))?.id ?? ''} onChange={(event) => setPoints(plan.points.map((point) => ({ ...point, sensorIds: [...point.sensorIds.filter((id) => id !== node.id), ...(point.id === Number(event.target.value) ? [node.id] : [])] })))}><option value="">Chưa phân công</option>{plan.points.map((point) => <option key={point.id} value={point.id}>{point.name}</option>)}</select></label>)}</div></>}
      {step === 4 && <WaypointEditor tello={tello} farm={farm} points={plan.points} waypoints={plan.waypoints} onChange={(waypoints) => update({ waypoints })} />}
      {step === 5 && <>{routeMap}<p>{plan.waypoints.length} điểm hành trình · {plan.points.length} điểm thu thập · {selected.length} cảm biến mục tiêu</p><ol className="mission-route-list">{plan.waypoints.map((waypoint) => <li key={waypoint.id}>{displayStatus(waypoint.action)} · {displayStatus(waypoint.coordinateType)} ({waypoint.x}, {waypoint.y}) · {waypoint.altitude} m</li>)}</ol>{errors[4].map((message) => <p className="mission-error" key={message}>{message}</p>)}</>}
      {step === 6 && <><p>Thiết bị thuê khả dụng của nông trại. Hệ thống kiểm tra cả thời hạn thuê khi xếp lịch.</p><div className="mission-choices">{availableUavs(operations, plan.farmId, plan.missionId).map((uav) => <label className="mission-choice" key={uav.id}><input type="radio" name="uav" checked={Number(plan.uavId) === uav.id} onChange={() => chooseUav(uav.id)} /><strong>{uav.code} · {uav.name}</strong><StatusBadge status={uav.status} /><BatteryIndicator value={uav.batteryPercent} /></label>)}</div>{!availableUavs(operations, plan.farmId, plan.missionId).length && <EmptyState title="Không có thiết bị bay khả dụng" description="Chọn nông trại có hợp đồng thuê đang hiệu lực hoặc lưu bản nháp chưa hoàn tất." />}</>}
      {step === 7 && <><p>Bộ thu đang hoạt động, chưa gán hoặc đã ghép với {chosenUav?.code}.</p><div className="mission-choices">{availableGateways(operations, plan.farmId, plan.uavId, plan.missionId).map((gateway) => <label className="mission-choice" key={gateway.id}><input type="radio" name="gateway" checked={Number(plan.gatewayId) === gateway.id} onChange={() => update({ gatewayId: gateway.id })} /><strong>{gateway.code} · {gateway.name}</strong><StatusBadge status={gateway.status} /><span>Thiết bị bay được gán: {operations.uavs.find(({ id }) => id === gateway.uavId)?.code ?? "Chưa phân công"}</span><small>Đồng bộ gần nhất: {displayTime(getGatewayLastSync(gateway.id, operations.syncBatches))}</small></label>)}</div>{!availableGateways(operations, plan.farmId, plan.uavId, plan.missionId).length && <EmptyState title="Không có bộ thu tương thích" description="Chọn thiết bị bay khác hoặc lưu bản nháp đến khi có bộ thu." />}</>}
      {step === 8 && <><div className="mission-form-grid"><label>Tên nhiệm vụ<input maxLength={120} value={plan.name} onChange={(event) => update({ name: event.target.value })} /></label><label>Giờ dự kiến (Việt Nam, không bắt buộc)<input type="datetime-local" step="60" value={plan.scheduledLocal} onChange={(event) => update({ scheduledLocal: event.target.value })} /></label><label>Giờ kết thúc dự kiến (Việt Nam)<input type="datetime-local" value={plan.scheduledEndLocal} onChange={(event) => update({ scheduledEndLocal: event.target.value })} /></label><label>Mục đích nhiệm vụ<textarea maxLength={2000} value={plan.purpose} onChange={event => update({ purpose: event.target.value })} /></label><label>Ghi chú vận hành<textarea value={plan.notes} onChange={(event) => update({ notes: event.target.value })} /></label></div>
        <p>{farm?.name} · {selected.length} cảm biến mục tiêu · {plan.points.length} điểm thu thập · {plan.waypoints.length} điểm hành trình</p><p>Thiết bị bay: {chosenUav?.code ?? "Chưa phân công"} · Bộ thu: {chosenGateway?.code ?? "Chưa phân công"}</p>{routeMap}
        <ul className="mission-validation">{steps.map((label, index) => <li key={label}><StatusBadge status={errors[index].length ? 'ERROR' : 'SUCCESS'} label={errors[index].length ? "Cần chú ý" : "Hợp lệ"} /><div><strong>{label}</strong>{errors[index].map((message) => <p key={message}>{message}</p>)}</div>{index < 7 && <button className="app-ui-button" onClick={() => go(index + 1)}>Kiểm tra</button>}</li>)}</ul><p>Lưu để tạo nhiệm vụ chờ. Nhập đủ giờ bắt đầu và kết thúc để xếp lịch trên hệ thống.</p></>}
    </SectionCard>
    <footer className="mission-footer"><button className="app-ui-button" disabled={step === 1} onClick={() => go(step - 1)}>Quay lại</button><span className="mission-footer-spacer" /><button className="app-ui-button" disabled={saving} onClick={() => save(true)}>Lưu bản nháp</button>{step < 8 ? <button className="app-ui-button app-ui-button--primary" onClick={next}>Sau</button> : <button className="app-ui-button app-ui-button--primary" disabled={saving || errors.flat().length > 0} onClick={() => save(false)}>Lưu nhiệm vụ</button>}</footer>
  </div>
}
