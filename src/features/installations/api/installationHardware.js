import { api } from '../../../shared/api/index'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'

export function useInstallationHardware(enabled = true) {
  return useApiQuery('installation-hardware', signal => api.request('/api/installations/hardware-catalog', { signal, toast: false }),
    enabled, 60_000)
}

export function pinLabel(boards, boardCode, pin) {
  const board = boards?.find(item => item.code === boardCode)
  return board?.pins?.find(item => item.code === pin || item.code === 'GPIO' + pin)?.label ?? pin
}

export function findInstallationDriver(drivers, code) {
  return drivers?.find(driver => driver.code === code)
}

export const measurementLabels = {
  air_temperature: 'Nhiệt độ không khí',
  air_humidity: 'Độ ẩm không khí',
  soil_moisture: 'Độ ẩm đất',
}
