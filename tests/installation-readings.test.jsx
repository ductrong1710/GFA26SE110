import { expect, it } from 'vitest'
import { acceptanceView, historyPoints, historyWindow, overviewReadings, overviewWiring, reportView, vietnamDate } from '../src/features/installations/utils/installationReadings'

const reading = { channelCode: 'temp', measurementCode: 'air_temperature', unit: '°C', value: 0, measuredAt: '2026-12-31T17:00:00Z' }
const sensor = { serialId: 7, serial: 'S7', zoneId: 1, setupId: 9, readings: [reading],
  latestReadings: [{ ...reading, value: 12 }] }

it('preserves hardware values and only fills empty allocation channels for a valid preview', () => {
  const view = { inventorySample: true, sampleBasis: true, samplePreviewId: 2 }
  expect(overviewReadings(sensor, view)).toEqual(sensor.latestReadings)
  const allocated = { ...sensor, latestReadings: [] }
  expect(overviewReadings(allocated, view)).toEqual([{ ...reading, simulated: true }])
  expect(overviewReadings(allocated, { ...view, samplePreviewId: null })).toEqual([])
  expect(overviewReadings(allocated, { ...view, inventorySample: false })).toEqual([])
})

it('keeps current configured samples separate from real channels and drops expired previews', () => {
  const current = { ...sensor, latestReadings: [...sensor.latestReadings, { ...reading, channelCode: 'temp2', simulated: true }] }
  expect(overviewReadings(current, { samplePreviewId: 1 })).toHaveLength(2)
  expect(overviewReadings(current, { sampleBasis: true })).toEqual(sensor.latestReadings)
})

it('only uses the report linked to the exact acceptance revision, with a checked-only fallback', () => {
  const view = { round: { reportId: 2, reportRevision: 3 }, devices: [{ ...sensor, checkedReadings: [] }] }
  const snapshot = { report: { id: 2, revision: 3 }, devices: [sensor], basisTestId: 4, tests: [{ id: 4, state: 'Simulated' }] }
  expect(overviewReadings(sensor, reportView(snapshot))).toEqual([{ ...reading, simulated: true, source: 'Dữ liệu giả lập' }])
  expect(acceptanceView(view, snapshot)).toEqual(reportView(snapshot))
  for (const report of [{ id: 2, revision: 1 }, { id: 3, revision: 3 }]) {
    const archived = acceptanceView(view, { ...snapshot, report })
    expect(overviewReadings(archived.devices[0], archived)).toEqual([])
  }
})

it('limits history to the target, setup, zone and valid observations on this channel', () => {
  const basis = { snapshot: { channels: [{ id: 2, code: 'temp', measurement: reading.measurementCode, serialId: 7, unit: '°C' }] },
    results: [{ target: { serial: 'S7', zoneId: 1, setupId: 9, measurements: [{ channelId: 2, measurementCode: reading.measurementCode }] },
      observations: [2, 3, 2].map((channelId, i) => ({ channelId, value: 15 + i, isValid: i !== 2, measuredAt: '2026-12-31T16:00:00Z' })) }] }
  expect(historyPoints(sensor, reading, basis).map(p => p.value)).toEqual([15, 0])
  for (const change of [{ zoneId: 2 }, { setupId: 8 }, { serial: 'S9' }, { serialId: 3 }])
    expect(historyPoints({ ...sensor, ...change }, reading, basis)).toHaveLength(1)
  expect(historyPoints(sensor, undefined)).toEqual([])
  expect(historyPoints(sensor, { ...reading, measuredAt: null })).toEqual([])
})

it('uses Vietnam calendar boundaries, inclusive minute and exclusive upper instant', () => {
  const at = Date.parse(reading.measuredAt)
  expect(vietnamDate(at)).toBe('2027-01-01')
  expect(historyWindow({ mode: 'month', month: '2026-12' })[1]).toBe(at)
  expect(historyWindow({ mode: 'day', day: '2027-01-01', start: '00:00', end: '00:00' })).toEqual([at, at + 60000])
  expect(historyWindow({ mode: 'range', from: '2027-01-01T00:00', to: '2027-01-01T00:01' })).toEqual([at, at + 120000])
})

it('resolves saved gateway IDs without borrowing a pin from a different configuration or archive', () => {
  const view = { revision: 3, devices: [{ ...sensor, sensorGatewayId: 2, deploymentRole: 'SENSOR' },
    { serialId: 5, gatewayId: 2, deploymentRole: 'SENSOR_GATEWAY', zoneId: 1 }] }
  const config = { sensorGatewaySerialId: 5, zoneId: 1, sensors: [{ serialId: 7, setupId: 9, signalPin: 'GPIO4' }] }
  const current = { revision: 3, configurations: [{ configuration: config }] }
  expect(overviewWiring(view, current)).toEqual([{ sensorSerialId: 7, gatewaySerialId: 5, pin: 'GPIO4' }])
  expect(overviewWiring({ ...view, archived: true }, current)[0].pin).toBeUndefined()
  expect(overviewWiring({ ...view, revision: 4 }, current)[0].pin).toBeUndefined()
  expect(overviewWiring({ ...view, draft: { wiring: [] } }, current)).toEqual([])
  config.sensors[0].setupId++
  expect(overviewWiring(view, current)[0].pin).toBeUndefined()
})
