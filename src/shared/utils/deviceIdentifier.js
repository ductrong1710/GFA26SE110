export const shortIdentifier = value => value.length > 22 ? value.slice(0, 8) + '…' + value.slice(-8) : value

export function displaySerial(value, serials) {
  const compact = shortIdentifier(value)
  return serials.some(other => other !== value && shortIdentifier(other) === compact) ? value : compact
}
