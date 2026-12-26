import { readFileSync } from 'node:fs'
import { expect, test } from '@playwright/test'

const path = '/api/installation-jobs/41/field-work'
const root = path + '/ground-tests'
const jobUrl = '/app/installation-jobs/41?work=tests'
const createdAt = '2026-12-04T08:00:00Z'
const user = { id: 8, fullName: 'KTV thử nghiệm', roles: ['Technician'] }
const trip = { id: 1, number: 1, departedAt: createdAt, arrivedAt: createdAt, installationStartedAt: createdAt,
  plan: { appointmentAt: createdAt, expectedReturnAt: '2026-12-04T10:00:00Z', outboundMeters: 1500, returnMeters: 1500 } }
const job = { id: 41, status: 'IN_PROGRESS', technicianId: user.id, history: [], lines: [], trip,
  farmName: 'Vườn An Bình', acceptanceDeadlineAt: createdAt, scheduledAt: createdAt, scheduledEndAt: createdAt }
const view = {
  revision: 8, status: 'IN_PROGRESS', canWork: true, canLinkFarm: true, farmLinked: false, serverTime: createdAt,
  trips: [trip], zones: [{ id: 10, name: 'Khu tưới' }, { id: 11, name: 'Vườn ươm' }],
  devices: [10, 11].map((zoneId, i) => ({ zoneId, serialId: i + 4, lineId: i + 1, equipmentScope: 'ZONE',
    deploymentRole: 'SENSOR_GATEWAY', serial: 'ESP-' + zoneId, positionConfirmed: true, readings: [] })),
  faults: [], reports: [], requirements: [],
}
const target = { registrationId: 27, sensorGatewaySerialId: 5, zoneId: 11, deviceCode: 'NODE-11',
  firmwareVersion: '1.2.0', clusterVersion: 2, sensorVersion: 3 }
const scope = { farmId: 2, gatewayId: 14, tripId: 1, targets: [target] }
const sessionId = 'aa300000-63c9-44f5-bfb8-c8e6476c1ff5'
const serial = 'SENSOR-SOIL-RES-LOT-SOIL-20261208-0001'

for (const width of [390, 768, 1440]) {
  test('an assigned technician tests one zone without starting a flight at ' + width, async ({ page }, testInfo) => {
    await page.setViewportSize({ width, height: 900 })
    const errors = []
    const writes = []
    let session
    page.on('pageerror', error => errors.push(error.message))
    await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: account, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const request = route.request()
      const url = new URL(request.url())
      const ok = data => route.fulfill({ json: { success: true, data } })
      if (request.method() !== 'GET') {
        writes.push(url.pathname)
        expect(url.pathname).toBe(root)
        expect(request.method()).toBe('POST')
        const body = request.postDataJSON()
        expect(body).toEqual({ expectedRevision: 8, executionId: expect.stringMatching(/^[a-f0-9-]{36}$/), sensorGatewaySerialIds: [5] })
        session = { sessionId, scope, executionId: body.executionId, state: 'PREPARED', current: true, createdAt,
          expiresAt: '2026-12-04T08:15:00Z', receiptKeys: [], blockers: ['FIRMWARE_APPLIED_REQUIRED'] }
        return ok(session)
      }
      if (url.pathname === root + '/history') return ok(session ? [
        { sessionId, state: session.state, createdAt, sealedAt: session.sealedAt ?? null },
      ] : [])
      if (url.pathname === root + '/readiness') {
        const ids = url.searchParams.getAll('sensorGatewaySerialIds')
        return ok(ids.join() === '5' ? { scope, canPrepare: true, canStart: false, blockers: ['FIRMWARE_APPLIED_REQUIRED'] }
          : { canPrepare: false, canStart: false, blockers: ['TARGET_OUTSIDE_SCOPE'], scope: null })
      }
      if (url.pathname === root + '/' + sessionId) return ok(session)
      return ok(url.pathname === '/api/auth/me' ? user : url.pathname === path ? view :
        url.pathname === '/api/installation-jobs/41' ? job : [])
    })
    await page.goto(jobUrl, { waitUntil: 'domcontentloaded' })
    const panel = page.getByRole('region', { name: 'Kiểm thử IoT mặt đất' })
    const start = panel.getByRole('button', { name: 'Bắt đầu kiểm thử mặt đất' })
    await expect(panel.getByText(/Kiểm tra liên kết và cấu hình/)).toBeVisible()
    await expect(start).toBeDisabled()
    await panel.getByRole('checkbox', { name: 'Khu tưới · ESP-10' }).uncheck()
    await panel.getByRole('checkbox', { name: 'Vườn ươm · ESP-11' }).uncheck()
    await expect(panel.getByText('Chọn từ 1 đến 20 bộ thu.')).toBeVisible()
    await expect(start).toBeDisabled()
    await panel.getByRole('checkbox', { name: 'Vườn ươm · ESP-11' }).check()
    await expect(panel.getByText(/Chờ ESP8266 xác nhận/)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Chuẩn bị lần kiểm thử toàn nông trại' })).toHaveCount(0)
    await panel.screenshot({ path: testInfo.outputPath('prepare-' + width + '.png') })
    await start.click()
    await expect(panel.getByText('Chờ Raspberry Pi bắt đầu')).toBeVisible()
    await expect(panel.getByRole('heading', { name: 'Vườn ươm · NODE-11' })).toBeVisible()
    const sensor = { serial, serialId: 32, registrationId: 27, driverCode: 'SOIL_MOISTURE', sampleKey: 'r27:s12',
      measuredAt: 1796371202, channels: [{ channelId: 4, channelCode: 'S', measurementCode: 'soil_moisture', value: 0, qualityStatus: 'VALID' }] }
    session = { ...session, state: 'SYNCING', startedAt: createdAt, blockers: [], receiptKeys: ['r27:s12'],
      evaluation: { finalized: false, sensors: [{ ...sensor, status: 'IN_PROGRESS' }] } }
    await expect(panel.getByText('Đang đối soát')).toBeVisible({ timeout: 10000 })
    await expect(panel.getByText('Có mẫu 1/1 cảm biến')).toBeVisible()
    await expect(panel.getByText('Đạt kiểm thử mặt đất')).toHaveCount(0)
    session = { ...session, state: 'VERIFIED', sealedAt: '2026-12-04T08:01:00Z', closedAt: '2026-12-04T08:01:00Z',
      evaluation: { finalized: true, passed: 1, failed: 0, sensors: [{ ...sensor, status: 'PASSED' }] } }
    await expect(panel.getByText('Đạt kiểm thử mặt đất')).toBeVisible({ timeout: 10000 })
    await expect(panel.getByRole('article', { name: serial }).getByText('0', { exact: true })).toBeVisible()
    await expect(panel.getByText(/Đã chốt đồng bộ/)).toBeVisible()
    await panel.getByRole('button', { name: 'Chuẩn bị lượt tiếp theo' }).click()
    await expect(panel.getByRole('button', { name: 'Kiểm thử lại' })).toBeEnabled()
    await expect(page.getByText('Kiểm thử đạt', { exact: true })).toHaveCount(0)
    await page.reload()
    await expect(panel.getByText('1 đạt · 0 chưa đạt')).toBeVisible()
    await expect(panel.getByRole('button', { name: 'Chuẩn bị lượt tiếp theo' })).toBeVisible()
    await panel.screenshot({ path: testInfo.outputPath('result-' + width + '.png') })
    expect(await panel.evaluate(el => el.scrollWidth <= el.clientWidth + 1)).toBe(true)
    expect(writes).toEqual([root])
    expect(errors).toEqual([])
  })
}

function historyFixture() {
  // Use the explicit, isolated Backend export when supplied. Never fall back if it is malformed.
  if (process.env.SMARTFARM_GROUND_FIXTURE) {
    const { missingChannels, historical } = JSON.parse(readFileSync(process.env.SMARTFARM_GROUND_FIXTURE, 'utf8'))
    return [missingChannels, historical]
  }
  const sensor = { serial: 'DHT-11-LOT-01', serialId: 32, registrationId: 27, driverCode: 'DHT11',
    sampleKey: 'r27:s12', measuredAt: 1796371202, status: 'PASSED', channels: [
      { channelId: 4, channelCode: 'H', measurementCode: 'air_humidity', value: 64, qualityStatus: 'VALID' },
      { channelId: 5, channelCode: 'T', measurementCode: 'air_temperature', value: 21, qualityStatus: 'VALID' },
    ] }
  const historical = { jobId: job.id, scope, sessionId, state: 'VERIFIED', current: false,
    blockers: ['REGISTRATION_CHANGED'], createdAt, sealedAt: createdAt, closedAt: createdAt, receiptKeys: [sensor.sampleKey],
    evaluation: { finalized: true, passed: 1, failed: 0, sensors: [sensor] } }
  const partial = { ...sensor, status: 'MISSING_CHANNELS', sampleKey: 'r27:s13',
    channels: [sensor.channels[0], { ...sensor.channels[1], value: null, qualityStatus: null }] }
  return [{ ...historical, sessionId: 'd721b0eb-6cd2-4cf5-b282-b5c66d58607e', state: 'FAILED',
    reason: 'SENSOR_TEST_FAILED', receiptKeys: [partial.sampleKey],
    evaluation: { finalized: true, passed: 0, failed: 1, sensors: [partial] } }, historical]
}

test('a missing DHT channel stays distinct from a historical pass after revocation', async ({ page }, testInfo) => {
  const [failed, historical] = historyFixture()
  const selected = historical.scope.targets[0]
  const id = historical.jobId
  const jobPath = '/api/installation-jobs/' + id
  const fieldPath = jobPath + '/field-work'
  const ground = fieldPath + '/ground-tests'
  const rows = [failed, historical]
  const writes = []
  await page.setViewportSize({ width: 390, height: 900 })
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'fixture', refreshToken: 'fixture' })), user)
  await page.route(/^https?:\/\/[^/]+\/api\//, route => {
    const request = route.request()
    const url = new URL(request.url()).pathname
    if (request.method() !== 'GET') writes.push(url)
    const detail = rows.find(row => url === ground + '/' + row.sessionId)
    const data = url === '/api/auth/me' ? user : url === jobPath ? { ...job, id } :
      url === fieldPath ? { ...view, zones: [{ id: selected.zoneId, name: 'Vườn ươm' }], devices: [
        { ...view.devices[1], serialId: selected.sensorGatewaySerialId, zoneId: selected.zoneId },
      ] } : url === ground + '/history' ? rows.map(({ sessionId, state, createdAt, sealedAt }) =>
        ({ sessionId, state, createdAt, sealedAt })) : detail ?? []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.goto('/app/installation-jobs/' + id + '?work=tests', { waitUntil: 'domcontentloaded' })
  const panel = page.getByRole('region', { name: 'Kiểm thử IoT mặt đất' })
  await expect(panel.getByText('0 đạt · 1 chưa đạt')).toBeVisible()
  await expect(panel.getByText('Thiếu kênh đo')).toBeVisible()
  const channel = name => panel.getByRole('listitem').filter({ hasText: name })
  await expect(channel('Nhiệt độ không khí').getByText('Chưa có mẫu', { exact: true })).toBeVisible()
  await expect(channel('Độ ẩm không khí').getByText('64', { exact: true })).toBeVisible()
  await panel.screenshot({ path: testInfo.outputPath('partial-dht.png') })
  await expect(panel.getByRole('combobox')).toHaveCount(0)
  // In a separate snapshot the revoked pass is the latest and only attempt.
  rows.shift()
  await page.reload({ waitUntil: 'domcontentloaded' })
  await expect(panel.getByText('Kết quả lịch sử · Phạm vi không còn hiệu lực.')).toBeVisible()
  await expect(panel.getByText('1 đạt · 0 chưa đạt')).toBeVisible()
  const article = panel.getByRole('article', { name: historical.evaluation.sensors[0].serial })
  await expect(article).toBeVisible()
  await expect(article.getByRole('listitem').filter({ hasText: 'Nhiệt độ không khí' })
    .getByText('21', { exact: true })).toBeVisible()
  await expect(article.getByRole('listitem').filter({ hasText: 'Độ ẩm không khí' })
    .getByText('64', { exact: true })).toBeVisible()
  await expect(panel.getByText('Thiếu kênh đo')).toHaveCount(0)
  await expect(panel.getByText('Hủy phiên')).toHaveCount(0)
  await panel.screenshot({ path: testInfo.outputPath('history-dht.png') })
  expect(await panel.evaluate(el => el.scrollWidth <= el.clientWidth + 1)).toBe(true)
  expect(writes).toEqual([])
})
