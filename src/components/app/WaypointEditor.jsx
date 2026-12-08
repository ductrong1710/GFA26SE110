import { displayStatus } from '../../utils/vietnamese.js'
import { DataTable } from './ui'
import { makePlannedWaypoints, WAYPOINT_ACTIONS } from '../../services/api/planning'
import { makeTelloWaypoints, TELLO_ACTIONS } from '../../services/api/telloPlanning'

// Route planning data only; these actions never issue UAV flight commands.
export default function WaypointEditor({ farm, points, waypoints, onChange, tello = false }) {
  const update = ({ waypoints: next }) => onChange(next)
  const changeWaypoint = (id, values) => onChange(waypoints.map((waypoint) => waypoint.id === id ? { ...waypoint, ...values } : waypoint))
  const moveWaypoint = (index, direction) => {
    const next = [...waypoints]
    ;[next[index], next[index + direction]] = [next[index + direction], next[index]]
    onChange(next)
  }
  return <><p>{tello ? 'Tello: X phía trước / Y bên phải, tính bằng mét từ điểm cất cánh theo hướng ban đầu. Độ cao 0,8–1,2 m. Thiết bị tự xử lý cất cánh, quay về và hạ cánh. Mỗi lần di chuyển trên trục phải ít nhất 20 cm.' : 'GPS: vĩ độ / kinh độ. Tọa độ tương đối: hướng đông / bắc tính bằng mét từ tâm nông trại. Độ cao 0–120 m trong bản thử nghiệm; hạ cánh ở 0 m. Đây chỉ là kế hoạch.'}</p>
        <div className="mission-actions"><button className="app-ui-button" onClick={() => update({ waypoints: tello ? makeTelloWaypoints(points) : makePlannedWaypoints(farm, points) })}>Tạo tuyến từ các điểm</button><button className="app-ui-button" onClick={() => { const next = [...waypoints]; next.splice(tello ? next.length : Math.max(0, next.length - 2), 0, { id: Math.max(0, ...next.map(({ id }) => id)) + 1, coordinateType: tello ? 'RELATIVE' : 'GPS', x: tello ? 0 : farm.latitude, y: tello ? 0 : farm.longitude, altitude: tello ? 1 : 30, holdSeconds: 0, action: 'MOVE', pointId: '' }); update({ waypoints: next }) }}>Thêm điểm hành trình</button></div>
        <DataTable caption="Chỉnh sửa điểm hành trình" rows={waypoints} columns={[
          { key: 'sequence', header: 'Thứ tự', render: (_, row) => waypoints.indexOf(row) + 1 },
          { key: 'coordinateType', header: 'Loại tọa độ', render: (value, row) => tello ? 'Tương đối (điểm cất cánh)' : <select aria-label={`Điểm hành trình ${row.id} loại tọa độ`} value={value} onChange={(event) => changeWaypoint(row.id, { coordinateType: event.target.value, x: event.target.value === 'GPS' ? farm.latitude : 0, y: event.target.value === 'GPS' ? farm.longitude : 0 })}><option>GPS</option><option value="RELATIVE">Tọa độ tương đối</option></select> },
          { key: 'coordinates', header: 'Tọa độ', render: (_, row) => <div className="mission-coordinate">{['x', 'y'].map((key) => <label key={key}>{tello ? key === 'x' ? 'Phía trước (m)' : 'Bên phải (m)' : row.coordinateType === 'GPS' ? key === 'x' ? 'Vĩ độ' : 'Kinh độ' : key === 'x' ? 'Hướng đông (m)' : 'Hướng bắc (m)'}<input aria-label={`Điểm hành trình ${row.id} ${key}`} type="number" step={tello ? '0.01' : 'any'} value={row[key]} onChange={(event) => changeWaypoint(row.id, { [key]: event.target.value })} /></label>)}</div> },
          { key: 'altitude', header: 'Độ cao', render: (value, row) => <input className="mission-altitude" aria-label={`Điểm hành trình ${row.id} độ cao`} type="number" min={tello ? 0.8 : 0} max={tello ? 1.2 : 120} step="0.01" value={value} onChange={(event) => changeWaypoint(row.id, { altitude: event.target.value })} /> },
          ...(tello ? [{ key: 'holdSeconds', header: 'Dừng chờ (giây)', render: (value, row) => <input aria-label={`Điểm hành trình ${row.id} thời gian dừng (giây)`} type="number" min="0" max="30" step="1" value={value ?? 0} onChange={event => changeWaypoint(row.id, { holdSeconds: event.target.value })} /> }] : []),
          { key: 'action', header: 'Thao tác', render: (value, row) => <div><select aria-label={`Điểm hành trình ${row.id} thao tác`} value={value} onChange={(event) => changeWaypoint(row.id, { action: event.target.value, ...(event.target.value === 'LAND' ? { altitude: 0 } : {}) })}>{(tello ? TELLO_ACTIONS : WAYPOINT_ACTIONS).map((action) => <option key={action} value={action}>{displayStatus(action)}</option>)}</select>{['COLLECT', 'COLLECT_SENSOR'].includes(value) && <select aria-label={`Điểm hành trình ${row.id} điểm thu thập`} value={row.pointId} onChange={(event) => { const point = points.find(({ id }) => id === Number(event.target.value)); changeWaypoint(row.id, { pointId: Number(event.target.value), ...(point ? tello ? { coordinateType: 'RELATIVE', x: point.x, y: point.y } : { coordinateType: 'GPS', x: point.latitude, y: point.longitude } : {}) }) }}><option value="">Chọn điểm</option>{points.map((point) => <option key={point.id} value={point.id}>{point.name}</option>)}</select>}</div> },
          { key: 'order', header: 'Đổi thứ tự / Xóa', render: (_, row) => { const index = waypoints.indexOf(row); return <div className="mission-actions"><button className="app-ui-button" aria-label={`Di chuyển điểm hành trình ${index + 1} lên`} disabled={index === 0} onClick={() => moveWaypoint(index, -1)}>↑</button><button className="app-ui-button" aria-label={`Di chuyển điểm hành trình ${index + 1} xuống`} disabled={index === waypoints.length - 1} onClick={() => moveWaypoint(index, 1)}>↓</button><button className="app-ui-button" onClick={() => update({ waypoints: waypoints.filter(({ id }) => id !== row.id) })}>Xóa</button></div> } },
        ]} /></>
}

