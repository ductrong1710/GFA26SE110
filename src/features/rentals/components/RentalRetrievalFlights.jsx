import { useState } from 'react'
import { Button, Tag } from 'antd'
import ApiState from '../../../shared/components/ApiState'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time, parseVietnamDateTime } from '../../../shared/utils/display'

const statuses = { SCHEDULED: 'Đã lên lịch', RUNNING: 'Đang bay', COMPLETED: 'Đã có kết quả Mission',
  FAILED: 'Bay kiểm tra thất bại', CANCELLED: 'Đã hủy' }
const launchStates = { AWAITING_CONFIRMATION: 'Bộ thu chờ xác nhận an toàn', WAITING_FOR_TIME: 'Chờ giờ bay',
  READY_TO_START: 'Bộ thu đã sẵn sàng', START_ACCEPTED: 'Bộ thu đã nhận lệnh', MISSED: 'Đã quá cửa sổ cất cánh',
  WAITING_FOR_GATEWAY: 'Chờ bộ thu tải kế hoạch' }

function FlightPlan({ row, zone, path, reload }) {
  const query = useApiQuery(path + '/flight-equipment/' + zone.zoneId, signal =>
    api.request(path + '/flight-equipment/' + zone.zoneId, { signal }))
  const [gateway, setGateway] = useState('')
  const [selected, setSelected] = useState([])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const options = query.data ?? []
  const equipment = options.find(x => x.gatewayId === Number(gateway))
  async function submit(event) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const start = parseVietnamDateTime(form.get('start'))
    const end = parseVietnamDateTime(form.get('end'))
    if (!equipment || !selected.length || !Number.isFinite(+start) || !Number.isFinite(+end) || end <= start) {
      setError('Chọn thiết bị và thời gian bay hợp lệ.')
      return
    }
    setBusy(true); setError('')
    const targets = equipment.targets.filter(target => selected.includes(target.id))
    try {
      await api.request(path + '/flights', { method: 'POST', retry: false, body: {
        name: 'Bay kiểm tra sau thu hồi · ' + zone.name, farmId: row.farmId, zoneId: zone.zoneId,
        uavId: equipment.uavId, gatewayId: equipment.gatewayId, scheduledStartAt: start.toISOString(),
        scheduledEndAt: end.toISOString(), operatorNotes: form.get('note') || null,
        waypoints: targets.map((target, i) => ({
          sequenceNo: i + 1, localX: Number(form.get('x-' + target.id)), localY: Number(form.get('y-' + target.id)),
          altitudeM: Number(form.get('z-' + target.id)), actionType: 'COLLECT',
        })),
        targetAssignments: targets.map((target, i) => ({ sensorNodeId: target.id, waypointSequenceNo: i + 1, sequenceNo: i + 1 })),
      } })
      reload()
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <form className="management-form retrieval-form" onSubmit={submit}>
    <ApiState vietnamese {...query} />
    <label>UAV và bộ thu dữ liệu<select value={gateway} onChange={e => {
      setGateway(e.target.value)
      setSelected(options.find(x => x.gatewayId === Number(e.target.value))?.targets.map(x => x.id) ?? [])
    }} required>
      <option value="">Chọn thiết bị đang phục vụ khu vực</option>{options.map(x => <option key={x.gatewayId} value={x.gatewayId}>{x.uav} · {x.gateway}</option>)}
    </select></label>
    {equipment && <>
      <div className="retrieval-grid">
        <label>Bắt đầu bay (UTC+7)<input type="datetime-local" name="start" required /></label>
        <label>Kết thúc dự kiến (UTC+7)<input type="datetime-local" name="end" required /></label>
      </div>
      <p>Nhập tọa độ cục bộ theo điểm cất cánh và lộ trình đã kiểm tra tại nông trại.</p>
      <div key={equipment.gatewayId} className="retrieval-grid">{equipment.targets.map(target => <fieldset key={target.id}>
        <legend><label><input type="checkbox" checked={selected.includes(target.id)} onChange={event => {
          setSelected(event.target.checked ? [...selected, target.id] : selected.filter(id => id !== target.id))
        }} /> {target.name}</label></legend>
        {selected.includes(target.id) && <>
          <label>X (m)<input name={'x-' + target.id} type="number" step="0.01" required /></label>
          <label>Y (m)<input name={'y-' + target.id} type="number" step="0.01" required /></label>
          <label>Độ cao (m)<input name={'z-' + target.id} type="number" step="0.01" min="0.01" required /></label>
        </>}
      </fieldset>)}</div>
      <label>Ghi chú lộ trình<textarea name="note" maxLength={2000} /></label>
      <Button type="primary" htmlType="submit" loading={busy} disabled={!selected.length}>Lập lịch bay kỹ thuật</Button>
    </>}
    {error && <p role="alert">{error}</p>}
  </form>
}

function LaunchPanel({ flight, path, reload }) {
  const base = path + '/flights/' + flight.id
  const launch = useApiQuery(base + '/launch', signal => api.request(base + '/launch', { signal }), true, 3000)
  const [ready, setReady] = useState(false)
  const [clear, setClear] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const view = launch.data
  async function act(cancel) {
    setBusy(true); setError('')
    try {
      await api.request(base + (cancel ? '/cancel' : '/launch'), { method: 'POST', retry: false, body: cancel ? { revision: 0 } : {
        confirmAircraftReady: ready, confirmAreaClear: clear, planRevision: view.planRevision, session: view.session,
      } })
      launch.reload(); reload()
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  const canApprove = ['AWAITING_CONFIRMATION', 'WAITING_FOR_TIME', 'READY_TO_START'].includes(view?.state) && view?.session
  return <div className="retrieval-form">
    <ApiState vietnamese {...launch} />
    {view && <p>{launchStates[view.state] ?? 'Chờ thông tin cất cánh từ bộ thu dữ liệu'}
      {view.scheduledStartAt && ' · ' + time(view.scheduledStartAt)}</p>}
    {canApprove && <>
      <label><input type="checkbox" checked={ready} onChange={e => setReady(e.target.checked)} /> Thiết bị đã sẵn sàng trên mặt đất</label>
      <label><input type="checkbox" checked={clear} onChange={e => setClear(e.target.checked)} /> Khu vực bay an toàn</label>
      <Button type="primary" onClick={() => act(false)} loading={busy} disabled={!ready || !clear}>Xác nhận an toàn cất cánh</Button>
    </>}
    <Button onClick={() => act(true)} disabled={busy}>Hủy lịch bay</Button>
    {error && <p role="alert">{error}</p>}
  </div>
}

export default function RentalRetrievalFlights({ row, admin, reload }) {
  const path = '/api/rental-retrievals/' + row.id
  const mayPlan = !admin && row.actions.includes('flight-plan')
  const shows = row.requiredFlights.length || row.flights.length
  return <>
    {shows ? <p>Bay kỹ thuật miễn phí. Kết quả dựa trên nhiệm vụ bay và số đo hợp lệ do bộ thu dữ liệu đồng bộ.</p> :
      <p className="retrieval-muted">Chưa có khu vực cần bay kiểm tra cho chuyến này.</p>}
    {row.requiredFlights.map(zone => {
      const flights = row.flights.filter(flight => flight.zoneId === zone.zoneId)
      return <details key={zone.zoneId} open>
        <summary>{zone.name} · {flights.length ? statuses[flights[0].status] : 'Cần bay kiểm tra'}</summary>
        {flights.map(flight => <div key={flight.id} className="retrieval-flight">
          <Tag>Nhiệm vụ bay #{flight.id}</Tag>{statuses[flight.status]}{flight.completedAt && ' · ' + time(flight.completedAt)}
          {flight.targetCount > 0 && <p>Đã thu {flight.collectedTargets}/{flight.targetCount} cảm biến · {flight.validReadings} số đo hợp lệ</p>}
          {flight.failureReason && <p role="status">{flight.failureReason}</p>}
          {!admin && flight.status === 'SCHEDULED' && <LaunchPanel flight={flight} path={path} reload={reload} />}
        </div>)}
        {mayPlan && !flights.some(flight => ['SCHEDULED', 'RUNNING'].includes(flight.status)) &&
          <FlightPlan row={row} zone={zone} path={path} reload={reload} />}
      </details>
    })}
    {row.flights.filter(flight => !row.requiredFlights.some(zone => zone.zoneId === flight.zoneId)).map(flight =>
      <p key={flight.id}><Tag>Nhiệm vụ bay #{flight.id}</Tag>{statuses[flight.status]}{flight.completedAt && ' · ' + time(flight.completedAt)}</p>)}
  </>
}
