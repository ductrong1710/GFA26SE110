export function positiveRouteNumber(value, fallback = null) {
  const number = Number(value)
  return /^\d+$/.test(value) && number > 0 && number <= 2147483647 ? number : fallback
}
