export const isTello = uav => /tello/i.test(uav?.model ?? '')
export const TELLO_ACTIONS = ['MOVE', 'HOLD', 'COLLECT']
const finite = value => value !== null && value !== undefined && String(value).trim() !== '' && Number.isFinite(Number(value))
const centimeters = value => finite(value) && Math.abs(Number(value) * 100 - Math.round(Number(value) * 100)) < 1e-7
export function telloPlanErrors(plan) {
  const errors = []
  if (plan.waypoints.length > 16) errors.push('Tello hỗ trợ tối đa 16 điểm hành trình.')
  if (plan.sensorIds.length > 8) errors.push('Tello hỗ trợ tối đa 8 cảm biến mục tiêu.')
  if (new Set(plan.sensorIds).size !== plan.sensorIds.length) errors.push('Không chọn trùng cảm biến mục tiêu.')
  let previous = { x: 0, y: 0 }
  let steps = plan.waypoints.length * 2
  for (const [index, w] of [...plan.waypoints, { x: 0, y: 0 }].entries()) {
    if (index < plan.waypoints.length) {
      if (w.coordinateType !== 'RELATIVE') errors.push('Tello cần tọa độ tương đối cục bộ; không hỗ trợ chuyển đổi GPS.')
      if (![...TELLO_ACTIONS, 'COLLECT_SENSOR'].includes(w.action)) errors.push('Tello hỗ trợ di chuyển, dừng chờ và thu thập. Thiết bị tự xử lý cất cánh, quay về và hạ cánh.')
      if (![w.x, w.y].every(v => centimeters(v) && Math.abs(Number(v)) <= 100)) errors.push('Tọa độ Tello tính bằng mét, bước 0,01 m, trong khoảng ±100 m.')
      if (!finite(w.altitude) || Number(w.altitude) < 0.8 || Number(w.altitude) > 1.2 || !centimeters(w.altitude)) errors.push('Độ cao Tello phải từ 0,8–1,2 m, bước 0,01 m.')
      if (!finite(w.holdSeconds ?? 0) || Number(w.holdSeconds ?? 0) < 0 || Number(w.holdSeconds ?? 0) > 30 || !Number.isInteger(Number(w.holdSeconds ?? 0))) errors.push('Thời gian dừng Tello là số nguyên từ 0 đến 30 giây.')
    }
    for (const axis of ['x', 'y']) {
      const delta = Math.abs(Math.round(Number(w[axis]) * 100) - Math.round(Number(previous[axis]) * 100))
      steps += Math.ceil(delta / 100)
      if (delta > 0 && delta < 20) errors.push(`Chặng Tello ${index + 1}: mỗi lần di chuyển trên trục phải ít nhất 20 cm, kể cả khi quay về.`)
    }
    previous = w
  }
  if (steps > 128) errors.push('Tuyến Tello vượt quá 128 bước, kể cả quay về.')
  return [...new Set(errors)]
}
export function makeTelloPoints(nodes) {
  // Deliberately blank: sensor GPS and stored local positions do not establish this takeoff frame.
  return nodes.map((node, index) => ({ id: index + 1, name: node.name || node.deviceCode, x: '', y: '', sensorIds: [node.id] }))
}
export function makeTelloWaypoints(points, altitude = 1) {
  return points.map((point, index) => ({ id: index + 1, coordinateType: 'RELATIVE', x: point.x, y: point.y, altitude, holdSeconds: 0, action: 'COLLECT', pointId: point.id }))
}
