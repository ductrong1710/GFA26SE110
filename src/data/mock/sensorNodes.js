import { zones } from './zones.js'
import { MOCK_NOW } from './scenario.js'

const placements = [
  [1, 1, "Luống rau phía bắc", 88], [2, 1, "Luống rau trung tâm", 82],
  [3, 1, "Luống khô phía đông", 64], [4, 1, "Luống rau phía nam", 76],
  [5, 2, "Lối phía bắc nhà kính", 91], [6, 2, "Luống cà chua nhà kính", 79],
  [7, 2, "Khu thông gió nhà kính", 67], [8, 2, "Luống dưa leo nhà kính", 85],
  [9, 3, "Cửa vào hồ chứa", 73], [10, 3, "Kênh tưới chính", 58],
  [11, 3, "Trạm bơm xa", 34], [12, 3, "Cửa xả hồ chứa", 12],
  [13, 4, "Luống dâu phía trên", 94], [14, 4, "Luống dâu giữa", 86],
  [15, 4, "Luống dâu phía dưới", 77],
]

export const sensorNodes = placements.map(([id, zoneId, name, batteryPercent]) => {
  const zone = zones.find((item) => item.id === zoneId)
  return {
    id, zoneId, deviceCode: `NODE_${String(id).padStart(3, '0')}`, name,
    model: zoneId === 2 ? "Cảm biến khí hậu ESP32" : "Cảm biến đồng ruộng ESP32",
    status: id === 11 ? 'OFFLINE' : 'ONLINE', batteryPercent,
    latitude: Number((zone.latitude + (id % 4) * 0.00015).toFixed(7)),
    longitude: Number((zone.longitude + (id % 3) * 0.00018).toFixed(7)),
    lastSeenAt: id === 11 ? '2026-10-05T23:00:00.000Z' : id <= 8 ? MOCK_NOW : '2026-10-06T00:35:00.000Z',
    firmwareVersion: '1.4.2', installedAt: '2026-08-20T02:00:00.000Z', isActive: true,
  }
})
