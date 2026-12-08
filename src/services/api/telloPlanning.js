export const isTello = uav => /tello/i.test(uav?.model ?? '')
export const TELLO_ACTIONS = ['MOVE', 'HOLD', 'COLLECT']
const finite = value => value !== null && value !== undefined && String(value).trim() !== '' && Number.isFinite(Number(value))
const centimeters = value => finite(value) && Math.abs(Number(value) * 100 - Math.round(Number(value) * 100)) < 1e-7
export function telloPlanErrors(plan) {
  const errors = []
  if (plan.waypoints.length > 16) errors.push('Tello hỗ trợ tối đa 16 điểm bay.')
  if (plan.sensorIds.length > 8) errors.push('Tello hỗ trợ tối đa 8 cảm biến cần thu thập.')
  if (new Set(plan.sensorIds).size !== plan.sensorIds.length) errors.push('Mỗi cảm biến chỉ được chọn một lần.')
  let previous = { x: 0, y: 0 }
  let steps = plan.waypoints.length * 2
  for (const [index, w] of [...plan.waypoints, { x: 0, y: 0 }].entries()) {
    if (index < plan.waypoints.length) {
      if (w.coordinateType !== 'RELATIVE') errors.push('Tello yêu cầu tọa độ tương đối tại điểm cất cánh.')
      if (![...TELLO_ACTIONS, 'COLLECT_SENSOR'].includes(w.action)) errors.push('Tello hỗ trợ di chuyển, giữ vị trí và thu thập. Phần mềm nhúng xử lý cất cánh, quay về điểm xuất phát và hạ cánh.')
      if (![w.x, w.y].every(v => centimeters(v) && Math.abs(Number(v)) <= 100)) errors.push('Tọa độ Tello phải nằm trong khoảng ±100 m, theo bước 0,01 m.')
      if (!finite(w.altitude) || Number(w.altitude) < 0.8 || Number(w.altitude) > 1.2 || !centimeters(w.altitude)) errors.push('Độ cao Tello phải trong khoảng 0,8–1,2 m, theo bước 0,01 m.')
      if (!finite(w.holdSeconds ?? 0) || Number(w.holdSeconds ?? 0) < 0 || Number(w.holdSeconds ?? 0) > 30 || !Number.isInteger(Number(w.holdSeconds ?? 0))) errors.push('Thời gian giữ vị trí của Tello phải là số nguyên từ 0 đến 30 giây.')
    }
    for (const axis of ['x', 'y']) {
      const delta = Math.abs(Math.round(Number(w[axis]) * 100) - Math.round(Number(previous[axis]) * 100))
      steps += Math.ceil(delta / 100)
      if (delta > 0 && delta < 20) errors.push(`Đoạn bay Tello ${index + 1}: mỗi lần di chuyển trên một trục cần ít nhất 20 cm, kể cả khi quay về điểm xuất phát.`)
    }
    previous = w
  }
  if (steps > 128) errors.push('Đường bay Tello vượt quá 128 bước, tính cả đoạn quay về điểm xuất phát.')
  return [...new Set(errors)]
}
export function makeTelloPoints(nodes) {
  // Deliberately blank: sensor GPS and stored local positions do not establish this takeoff frame.
  return nodes.map((node, index) => ({ id: index + 1, name: node.name || node.deviceCode, x: '', y: '', sensorIds: [node.id] }))
}
export function makeTelloWaypoints(points, altitude = 1) {
  return points.map((point, index) => ({ id: index + 1, coordinateType: 'RELATIVE', x: point.x, y: point.y, altitude, holdSeconds: 0, action: 'COLLECT', pointId: point.id }))
}
