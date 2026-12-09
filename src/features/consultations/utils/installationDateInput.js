import dayjs from 'dayjs'
import { vietnamDateTimeInput } from '../../../shared/utils/display'

export const earliestInstallationMinute = () => dayjs(vietnamDateTimeInput(new Date())).add(1, 'minute')

const disabledClockUnits = count => Array.from({ length: count }, (_, value) => value)

export function disabledInstallationTime(date) {
  const earliest = earliestInstallationMinute()
  if (!date?.isSame(earliest, 'day')) return {}
  return {
    disabledHours: () => disabledClockUnits(earliest.hour()),
    disabledMinutes: hour => hour === earliest.hour() ? disabledClockUnits(earliest.minute()) : [],
  }
}
