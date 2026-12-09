import { measurementLabels } from '../api/installationHardware'

export function measurementGaps(result) {
  return result?.target.measurements.filter(measurement =>
    !result.observations.some(row => row.channelId === measurement.channelId && row.isValid !== false))
    .map(row => measurementLabels[row.measurementCode] ?? row.measurementCode) ?? []
}
