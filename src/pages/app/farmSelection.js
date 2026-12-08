export function resolveSelectedZone(farmZones, selectedZoneId, requestedZoneId, hasRequestedZone) {
  const requestedId = Number(requestedZoneId)
  const requestedZone = hasRequestedZone && Number.isFinite(requestedId)
    ? farmZones.find(({ id }) => id === requestedId)
    : null

  return requestedZone
    ?? farmZones.find(({ id }) => id === selectedZoneId)
    ?? farmZones[0]
    ?? null
}
