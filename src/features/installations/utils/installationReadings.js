// Only the live overview may read the job's connection catalog. Never enrich an archive with current pins.
export function overviewWiring(view, connections) {
  const saved = view.draft?.wiring ?? view.wiring
  if (saved?.length || view.draft?.wiring != null) return saved
  const gateways = new Map(view.devices.filter(d => d.gatewayId != null && d.deploymentRole === 'SENSOR_GATEWAY')
    .map(d => [d.gatewayId, d]))
  const versions = !view.archived && connections?.revision === view.revision ? connections?.configurations ?? [] : []
  const links = []
  for (const device of view.devices) {
    const gateway = gateways.get(device.sensorGatewayId)
    if (!gateway || gateway.zoneId !== device.zoneId || device.deploymentRole !== 'SENSOR') continue
    const version = versions.find(v => !v.requiresReview && v.configuration.zoneId === device.zoneId &&
      v.configuration.sensorGatewaySerialId === gateway.serialId)
    const sensor = version?.configuration.sensors.find(s => s.serialId === device.serialId &&
      device.setupId != null && s.setupId === device.setupId)
    links.push({ gatewaySerialId: gateway.serialId, sensorSerialId: device.serialId, pin: sensor?.signalPin })
  }
  return links
}

// A field preview is already filtered by the server for the current trip and configuration.
export function overviewReadings(device, view) {
  if (view.archived) return (device.readings ?? []).map(row => ({
    ...row, simulated: row.simulated || view.sampleBasis, source: view.sampleBasis ? 'Dữ liệu giả lập' : 'Kiểm thử',
  }))
  const preview = view.samplePreviewId != null
  const latest = (device.latestReadings ?? []).filter(row => !row.simulated || preview)
  if (view.inventorySample && preview) {
    const rows = [...latest]
    for (const sample of device.readings ?? []) {
      const index = rows.findIndex(row => row.measurementCode === sample.measurementCode &&
        (row.channelCode === sample.channelCode || !row.channelCode))
      if (index < 0) rows.push({ ...sample, simulated: true })
      else if (rows[index].value == null) rows[index] = { ...sample, simulated: true }
    }
    return rows
  }
  if (latest.length || view.sampleBasis) return latest
  return (device.readings ?? []).filter(row => !row.simulated || preview)
}

export function reportView(snapshot) {
  const basis = snapshot.tests?.find(test => test.id === snapshot.basisTestId)
  return { ...snapshot, archived: true, sampleBasis: basis?.state === 'Simulated',
    inventorySample: Boolean(basis?.snapshot?.sampleDevices), basis,
    zones: snapshot.zones ?? [], devices: snapshot.devices ?? [],
  }
}

export function acceptanceView(view, snapshot) {
  const round = view.round
  if (round.reportId && round.reportRevision != null && snapshot?.report?.id === round.reportId && snapshot.report.revision === round.reportRevision)
    return reportView(snapshot)
  return {
    archived: true, sampleBasis: view.sampleBasis, zones: view.zones, farmBoundary: view.farmBoundary,
    devices: view.devices.map(device => ({ ...device, readings: device.checkedReadings ?? [],
      positionConfirmed: device.latitude != null && device.longitude != null })),
  }
}

export const channelKey = row => JSON.stringify([row.measurementCode, row.channelCode])
export const vietnamDate = ms => new Date(ms + 7 * 3600000).toISOString().slice(0, 10)
export function historyWindow({ mode, day, month, start, end, from, to }) {
  const local = (date, clock) => Date.parse(date + 'T' + clock + ':00+07:00')
  if (mode === 'month') {
    const first = local(month + '-01', '00:00')
    const [year, number] = month.split('-').map(Number)
    return [first, Date.UTC(year, number, 1, -7)]
  }
  if (mode === 'day') return [local(day, start), local(day, end) + 60000]
  return [Date.parse(from + ':00+07:00'), Date.parse(to + ':00+07:00') + 60000]
}

// Only the selected report's basis may enrich the point shown on a card.
export function historyPoints(device, reading, basis) {
  if (!reading) return []
  const byTime = new Map()
  const add = row => {
    const at = Date.parse(row.measuredAt)
    if (Number.isFinite(at) && Number.isFinite(row.value) && row.isValid !== false)
      byTime.set(at, { at, value: row.value })
  }
  if (basis && Boolean(reading.simulated) === (basis.state === 'Simulated')) {
    const channel = basis.snapshot?.channels?.find(c => c.serialId === device.serialId &&
      c.code === reading.channelCode && c.measurement === reading.measurementCode && (c.unit ?? '') === (reading.unit ?? ''))
    const result = basis.results?.find(r => r.target.serial === device.serial && r.target.zoneId === device.zoneId &&
      (basis.snapshot?.sampleDevices ? basis.snapshot.sampleDevices.some(d => d.serialId === device.serialId && d.serial === device.serial)
        : device.setupId != null && r.target.setupId === device.setupId))
    if (channel && result?.target.measurements?.some(m => m.channelId === channel.id && m.measurementCode === channel.measurement))
      result.observations?.filter(row => row.channelId === channel.id).forEach(add)
  }
  add(reading)
  return [...byTime.values()].sort((a, b) => a.at - b.at)
}
