import { api } from '../../../shared/api/index'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'

export function useInstallationHardware(enabled = true) {
  return useApiQuery('installation-hardware', signal => api.request('/api/installations/hardware-catalog', { signal, toast: false }),
    enabled, 60_000)
}

const canonicalCode = code => code === 'SOIL_MOISTURE_ANALOG' ? 'SOIL_MOISTURE' : code

export function findInstallationDriver(drivers, code) {
  return drivers?.find(driver => canonicalCode(driver.code) === canonicalCode(code))
}

export const measurementLabels = {
  air_temperature: 'Nhiệt độ không khí',
  air_humidity: 'Độ ẩm không khí',
  soil_moisture: 'Độ ẩm đất',
}
