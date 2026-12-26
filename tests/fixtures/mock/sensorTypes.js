// Example device validation ranges and display precision, not crop-care advice.
export const sensorTypes = [
  { id: 1, code: 'air_temperature', name: 'Nhiệt độ', unit: '°C', precision: 1, minValue: -40, maxValue: 85 },
  { id: 2, code: 'air_humidity', name: 'Độ ẩm không khí', unit: '%', precision: 1, minValue: 0, maxValue: 100 },
  { id: 3, code: 'soil_moisture', name: 'Độ ẩm đất', unit: '%', precision: 1, minValue: 0, maxValue: 100 },
  { id: 4, code: 'light_intensity', name: 'Cường độ ánh sáng', unit: 'lux', precision: 0, minValue: 0, maxValue: 200000 },
  { id: 5, code: 'ph', name: 'pH', unit: 'pH', precision: 2, minValue: 0, maxValue: 14 },
  { id: 6, code: 'water_level', name: 'Mực nước', unit: 'cm', precision: 1, minValue: 0, maxValue: 500 },
]
