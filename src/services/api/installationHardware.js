import { api } from './index'
import { useApiQuery } from './useApiQuery'

export function useInstallationHardware(enabled = true) {
  return useApiQuery('installation-hardware', signal => api.request('/api/installations/hardware-catalog', { signal, toast: false }),
    enabled, 60_000)
}

export const measurementLabels = {
  air_temperature: 'Nhiệt độ không khí',
  air_humidity: 'Độ ẩm không khí',
  soil_moisture: 'Độ ẩm đất',
}
