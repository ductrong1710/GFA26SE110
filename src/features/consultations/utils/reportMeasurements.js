const monitoring = { MOISTURE: 'Độ ẩm đất', AIR_HUMIDITY: 'Độ ẩm không khí', TEMPERATURE: 'Nhiệt độ không khí', LIGHT: 'Ánh sáng' }

const legacyMeasurements = { MOISTURE: 'soil_moisture', AIR_HUMIDITY: 'air_humidity', TEMPERATURE: 'air_temperature' }

const measurementLabels = Object.fromEntries(Object.entries(legacyMeasurements).map(([legacy, code]) => [code, monitoring[legacy]]))

export const measurementKey = value => {
  const key = value.normalize().trim().replace(/\s+/g, ' ').toLowerCase()
  return Object.hasOwn(legacyMeasurements, key.toUpperCase()) ? legacyMeasurements[key.toUpperCase()] : key
}

export const measurementLabel = value => {
  const key = measurementKey(value)
  return key === 'light' ? monitoring.LIGHT : (Object.hasOwn(measurementLabels, key) ? measurementLabels[key] : value.trim())
}

export const productMeasurements = product => {
  const source = product?.measurementsJson
  try {
    const parsed = typeof source === 'string' ? JSON.parse(source) : source
    const values = typeof parsed === 'string' ? [parsed] : parsed
    return Array.isArray(values) ? values.filter(value => typeof value === 'string' && value.trim()) : []
  } catch {
    return []
  }
}

export const matchesMeasurement = (product, key) => !key || productMeasurements(product).some(value => measurementKey(value) === key)
