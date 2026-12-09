import test from 'node:test'
import assert from 'node:assert/strict'
import { buildReport, REPORT_DEFAULT_RANGE } from '../src/data/mock/reportSelectors.js'
import { reportCsv, csvCell } from '../src/data/mock/reportCsv.js'
import { getReportTypes } from '../src/features/reports/constants/reports.js'
import { createOperationsState } from '../src/data/mock/operationsState.js'
import { createFarmWorkspace } from '../src/data/mock/farmWorkspace.js'
import { createManagementState } from '../src/data/mock/managementState.js'

const workspace = createFarmWorkspace()
const filters = { ...REPORT_DEFAULT_RANGE, farmId: 1, zoneId: '', type: 'sensor', metricId: '1' }
const build = (role = 'ADMINISTRATOR', values = {}, state = createOperationsState(), management = createManagementState()) => buildReport(role, { ...filters, ...values }, state, workspace, management)

test('report catalog, payloads and export actions respect role scope', () => {
  assert.deepEqual(getReportTypes('TECHNICIAN').map(({ id }) => id), [])
  assert.deepEqual(getReportTypes('AGRICULTURAL_ENGINEER').map(({ id }) => id), [])
  assert.throws(() => build('UAV_DEVICE_OPERATOR'), /(?:Vai trò hiện tại không được xem loại báo cáo này\.)/)
  assert.throws(() => build('AGRICULTURAL_ENGINEER', { type: 'mission' }), /(?:Vai trò hiện tại không được xem loại báo cáo này\.)/)
  const owner = build('FARM_OWNER')
  assert.equal(owner.detail, null)
  assert.ok(reportCsv(owner, 'FARM_OWNER').includes("Thống kê cảm biến"))
  assert.throws(() => reportCsv(owner, 'AGRICULTURAL_ENGINEER'), /(?:Vai trò hiện tại không được xuất báo cáo này\.)/)
  assert.throws(() => reportCsv(owner, 'ADMINISTRATOR'), /(?:Vai trò hiện tại không được xuất báo cáo này\.)/)
})

test('sensor summaries keep units separate, zone filters consistent and previews immutable', () => {
  const state = createOperationsState()
  const report = build('ADMINISTRATOR', { zoneId: '2' }, state)
  assert.equal(report.tables[0].rows.length, 6)
  assert.equal(report.tables[0].rows.find(({ name }) => name === 'pH').average, null)
  assert.equal(report.chart.comparison.zones.length, 1)
  assert.equal(report.chart.comparison.zones[0].id, 2)
  assert.ok(report.detail.rows.every(({ zone }) => zone.includes('Khu B')))
  assert.equal(report.kpis[0][1], report.detail.rows.length)
  const previous = report.detail.rows[0].sensor
  state.sensorNodes.forEach((node) => { node.deviceCode = 'CHANGED' })
  assert.equal(report.detail.rows[0].sensor, previous)
})

test('mission counts and weighted attempt success rate derive from linked outcomes', () => {
  const report = build('ADMINISTRATOR', { type: 'mission' })
  assert.equal(report.kpis.find(([name]) => name === "Số nhiệm vụ")[1], 4)
  assert.equal(report.kpis.find(([name]) => name === "Hoàn tất")[1], 1)
  assert.equal(report.kpis.find(([name]) => name === "Một phần")[1], 1)
  assert.equal(report.kpis.find(([name]) => name === "Không đạt")[1], 1)
  assert.equal(report.kpis.find(([name]) => name === "Tỷ lệ thu thập thành công")[1], '86%')
  const zone = build('ADMINISTRATOR', { type: 'mission', zoneId: '2' })
  assert.equal(zone.kpis[0][1], 3)
  assert.ok(zone.detail.rows.every(({ targets }) => targets > 0))
})

test('device report filters last seen and zone relationships without fabricating history', () => {
  const report = build('ADMINISTRATOR', { type: 'device' })
  assert.equal(report.kpis.find(([name]) => name === "Thiết bị")[1], 16)
  assert.equal(report.kpis.find(([name]) => name === "Mất kết nối")[1], 1)
  const state = createOperationsState()
  state.uavs[1].status = 'MAINTENANCE'
  assert.equal(build('ADMINISTRATOR', { type: 'device' }, state).kpis.find(([name]) => name === "Bảo trì")[1], 1)
  const empty = build('ADMINISTRATOR', { type: 'device', from: '2026-10-07T00:00', to: '2026-10-07T08:00' })
  assert.equal(empty.detail.rows.length, 0)
})

test('alert reports use latest lifecycle and deny unassigned engineers', () => {
  const report = build('ADMINISTRATOR', { type: 'alert' })
  assert.deepEqual(report.kpis.map(([, value]) => value), [7, 4, 2, 1])
  assert.throws(() => build('AGRICULTURAL_ENGINEER', { type: 'alert' }), /(?:Vai trò hiện tại không được xem loại báo cáo này\.)/)
  const management = createManagementState()
  management.alerts[0].missionId = 1
  assert.equal(build('ADMINISTRATOR', { type: 'alert', zoneId: '1' }, createOperationsState(), management).detail.rows.some(({ id }) => id === 1), false)
})

test('invalid scopes and dates fail before preview generation', () => {
  assert.throws(() => build('ADMINISTRATOR', { farmId: 2, zoneId: 1 }), /khu vực/i)
  assert.throws(() => build('ADMINISTRATOR', { from: filters.to, to: filters.from }), /(?:Thời gian bắt đầu)/)
  assert.throws(() => build('ADMINISTRATOR', { farmId: 999 }), /nông trại/i)
  assert.throws(() => build('ADMINISTRATOR', { metricId: 999 }), /chỉ số/i)
})

test('CSV contains all preview rows, quoted Unicode/newlines, and neutralized formulas', () => {
  assert.equal(csvCell('=SUM(A1)'), '"\'=SUM(A1)"')
  assert.equal(csvCell('  +cmd'), '"\'  +cmd"')
  assert.equal(csvCell(-2), '"-2"')
  assert.equal(csvCell('Nông trại, "A"\nNorth'), '"Nông trại, ""A""\nNorth"')
  const report = build()
  const csv = reportCsv(report, 'ADMINISTRATOR')
  assert.ok(csv.startsWith('\uFEFF'))
  assert.ok(csv.includes("Chi tiết số đo cảm biến"))
  assert.ok(csv.includes(csvCell(report.detail.rows.at(-1).measuredAt)))
  assert.ok(report.detail.rows.length > 20)
})
