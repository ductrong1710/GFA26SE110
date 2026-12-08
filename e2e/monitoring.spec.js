import { test, expect } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'

test('owner reads synchronized measurements and compares sensors while admin maintains threshold history', async ({ browser, page, request, baseURL }) => {
  const base = process.env.E2E_API_URL
  test.skip(base !== 'http://127.0.0.1:5191' || !process.env.E2E_MONITORING_TOPOLOGY, 'Requires the isolated monitoring topology')
  await assertIsolatedApi(base)
  const { farm, type, gateway, devices } = JSON.parse(process.env.E2E_MONITORING_TOPOLOGY)
  const owner = { email: process.env.E2E_MONITORING_OWNER }
  const password = process.env.E2E_MONITORING_OWNER_PASSWORD
  let token
  async function post(path, data) {
    const response = await request.post(base + path, { data, headers: token ? { Authorization: 'Bearer ' + token } : {} })
    expect(response.ok(), path + ' ' + response.status()).toBeTruthy()
    return (await response.json()).data
  }
  const adminPassword = process.env.SEED_ADMIN_PASSWORD
  const adminSession = await post('/api/auth/login', { email: process.env.SEED_ADMIN_EMAIL, password: adminPassword })
  token = adminSession.accessToken
  const unknownUnit = await post('/api/sensor-types', { code: 'BROWSER-RAW', name: 'Unspecified unit' })
  const credential = await post('/api/gateways/' + gateway.id + '/credential')
  const measuredAt = new Date(Date.now() - 180000).toISOString()
  const response = await request.post(base + '/api/device/gateways/' + gateway.id + '/sync', {
    headers: { 'X-Gateway-Code': gateway.code, 'X-Api-Key': credential.apiKey },
    data: { batchKey: 'browser-temperature', records: devices.map(d => ({ sensorNodeCode: d.code, channelCode: 'temperature',
      sourceRecordKey: d.code + '-reading', measuredAt, collectedAt: measuredAt, value: d.value })) },
  })
  expect(response.ok(), await response.text()).toBeTruthy()
  expect((await response.json()).data.accepted).toBe(devices.length)
  async function login(tab, email, secret) {
    await tab.goto('/dang-nhap')
    await tab.getByLabel('Email', { exact: true }).fill(email)
    await tab.locator('input[name=password]').fill(secret)
    const signedIn = tab.waitForResponse(res => res.request().method() === 'POST' && res.url().endsWith('/api/auth/login'))
    await tab.locator('button[type=submit]').click()
    expect((await signedIn).ok()).toBeTruthy()
    await expect(tab.getByRole('button', { name: /^Tài khoản / })).toBeVisible({ timeout: 15000 })
  }
  const quietZone = await post('/api/farms/' + farm.id + '/zones', { name: 'Offline devices' })
  const offlineNodes = []
  for (const [code, lastSeenAt] of [['PREVIOUSLY-SEEN', '2026-01-10T01:00:00Z'], ['NEVER-SEEN', null]]) {
    const node = await post('/api/sensor-nodes', { zoneId: quietZone.id, deviceCode: code, name: code, status: 'OFFLINE', lastSeenAt })
    await post('/api/sensor-nodes/' + node.id + '/channels', { sensorTypeId: type.id, channelCode: 'temperature', name: 'Temperature' })
    offlineNodes.push(node)
  }
  await login(page, owner.email, password)
  for (const [i, message] of ['Thiết bị mất kết nối. Lần nhận dữ liệu gần nhất: 08:00 10/01/2026.', 'Thiết bị mất kết nối và chưa có thời điểm liên lạc.'].entries()) {
    await page.goto('/app/sensors/' + offlineNodes[i].id)
    await expect(page.getByText(message, { exact: true })).toBeVisible()
    await expect(page.getByRole('table', { name: 'Lịch sử kênh đo' }).getByText('Không có dữ liệu cảm biến phù hợp với bộ lọc.')).toBeVisible()
  }
  await page.goto('/app/sensors/' + devices[0].id)
  await expect(page.getByRole('table', { name: 'Kênh cảm biến và kết quả đo mới nhất' }).getByRole('cell', { name: '21', exact: true })).toBeVisible()
  await expect(page.getByRole('table', { name: 'Lịch sử kênh đo' }).getByRole('cell', { name: '21', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cấu hình ngưỡng' })).toHaveCount(0)
  for (let i = 1; i <= 18; i++) await post('/api/farms/' + farm.id + '/zones', { name: 'Additional orchard ' + i })
  const unitlessComparison = await request.get(base + '/api/zones/compare', {
    headers: { Authorization: 'Bearer ' + token }, params: { zoneIds: quietZone.id, sensorTypeId: unknownUnit.id },
  })
  expect(unitlessComparison.status()).toBe(200)
  expect((await unitlessComparison.json()).data).toEqual([expect.objectContaining({
    zoneId: quietZone.id, sensorTypeId: unknownUnit.id, unit: null, readingCount: 0,
  })])
  await page.goto('/app/sensor-data/compare-zones')
  await page.getByLabel('Loại cảm biến').selectOption(String(unknownUnit.id))
  await expect(page.getByRole('alert').filter({ hasText: 'Chỉ có thể so sánh kết quả đo cùng loại và đơn vị.' })).toBeVisible()
  await expect(page.getByRole('table', { name: 'Tổng hợp so sánh cảm biến' })).toHaveCount(0)
  const lastBatch = page.waitForResponse(res => {
    const url = new URL(res.url())
    return url.pathname === '/api/zones/compare' && url.searchParams.get('sensorTypeId') === String(type.id) &&
      url.searchParams.get('zoneIds')?.split(',').length === 1
  })
  await page.getByRole('combobox', { name: 'Loại cảm biến' }).selectOption(String(type.id))
  expect((await lastBatch).ok()).toBeTruthy()
  await expect(page.getByRole('table', { name: 'Tổng hợp so sánh khu vực' }).getByRole('row')).toHaveCount(22)
  const comparison = page.getByRole('table', { name: 'Tổng hợp so sánh cảm biến' })
  for (const d of devices) {
    const zone = page.getByRole('table', { name: 'Tổng hợp so sánh khu vực' }).getByRole('row').filter({ hasText: d.zoneName })
    await expect(zone.getByRole('cell', { name: String(d.value), exact: true })).toHaveCount(3)
    await expect(zone.getByRole('cell', { name: '1', exact: true })).toBeVisible()
    const row = comparison.getByRole('row').filter({ hasText: d.code })
    await expect(row.getByRole('cell', { name: String(d.value), exact: true })).toHaveCount(3)
    await expect(row.getByRole('cell', { name: '1', exact: true })).toBeVisible()
  }
  const admin = await browser.newPage({ baseURL })
  try {
    await login(admin, process.env.SEED_ADMIN_EMAIL, adminPassword)
    await admin.goto('/app/sensors/' + devices[0].id)
    await admin.getByRole('button', { name: 'Cấu hình ngưỡng' }).click()
    await admin.getByLabel('Cao nhất', { exact: true }).fill('35')
    const saved = admin.waitForResponse(res => res.request().method() === 'PUT' && res.url().endsWith('/threshold'))
    await admin.getByRole('button', { name: 'Lưu cấu hình' }).click()
    expect((await saved).ok()).toBeTruthy()
    await admin.reload()
    await admin.getByRole('button', { name: 'Lịch sử ngưỡng cảnh báo' }).click()
    await expect(admin.getByRole('table', { name: 'Cấu hình ngưỡng đã ghi nhận' }).getByRole('cell', { name: '35', exact: true })).toBeVisible()
    const at = new Date().toISOString()
    const abnormal = await request.post(base + '/api/device/gateways/' + gateway.id + '/sync', {
      headers: { 'X-Gateway-Code': gateway.code, 'X-Api-Key': credential.apiKey },
      data: { batchKey: 'above-threshold', records: [{ sensorNodeCode: devices[0].code, channelCode: 'temperature',
        sourceRecordKey: 'hot-orchard', measuredAt: at, collectedAt: at, value: 40 }] },
    })
    expect(abnormal.ok()).toBeTruthy()
    async function openAlert(tab) {
      await tab.goto('/app/alerts')
      await tab.getByRole('table', { name: 'Quản lý cảnh báo' }).getByRole('row').filter({ hasText: 'Cảm biến #' + devices[0].id }).getByRole('button').click()
      return tab.getByRole('dialog', { name: 'Chi tiết cảnh báo' })
    }
    const ownerAlert = await openAlert(page)
    await expect(ownerAlert.getByRole('button', { name: 'Ghi nhận' })).toHaveCount(0)
    const adminAlert = await openAlert(admin)
    await adminAlert.getByRole('button', { name: 'Ghi nhận' }).click()
    await expect(adminAlert.getByRole('region', { name: 'Lịch sử cảnh báo' }).getByText('Đã ghi nhận', { exact: true })).toBeVisible()
    await adminAlert.getByLabel('Ghi chú xử lý').fill('Checked orchard thermometer')
    await adminAlert.getByRole('button', { name: 'Thêm ghi chú xử lý' }).click()
    await expect(adminAlert.getByText('Checked orchard thermometer', { exact: true })).toBeVisible()
    await adminAlert.getByRole('button', { name: 'Đóng cảnh báo' }).click()
    await expect(adminAlert.getByRole('region', { name: 'Lịch sử cảnh báo' }).getByText('Đã đóng', { exact: true })).toBeVisible()
    const history = (await openAlert(page)).getByRole('region', { name: 'Lịch sử cảnh báo' })
    for (const action of ['Đã phát hiện cảnh báo', 'Đã ghi nhận', 'Ghi chú xử lý', 'Đã đóng', 'Checked orchard thermometer']) {
      await expect(history.getByText(action, { exact: true })).toBeVisible()
    }
    async function syncValue(value) {
      const measuredAt = new Date().toISOString()
      const response = await request.post(base + '/api/device/gateways/' + gateway.id + '/sync', {
        headers: { 'X-Gateway-Code': gateway.code, 'X-Api-Key': credential.apiKey },
        data: { batchKey: 'refresh-' + value, records: [{ sensorNodeCode: devices[0].code, channelCode: 'temperature',
          sourceRecordKey: 'refresh-' + value, measuredAt, collectedAt: measuredAt, value }] },
      })
      expect(response.ok()).toBeTruthy()
    }
    await page.goto('/app/sensors/' + devices[0].id)
    const latest = page.getByRole('table', { name: 'Kênh cảm biến và kết quả đo mới nhất' })
    await expect(latest.getByRole('cell', { name: '40', exact: true })).toBeVisible()
    await syncValue(31)
    await Promise.all([latest, page.getByRole('table', { name: 'Lịch sử kênh đo' })].map(table =>
      expect(table.getByRole('cell', { name: '31', exact: true })).toBeVisible({ timeout: 10000 })))
    await page.goto('/app/sensor-data')
    await page.getByLabel('Loại cảm biến').selectOption(String(type.id))
    const readings = page.getByRole('table', { name: 'Kết quả đo cảm biến' })
    await expect(readings.getByRole('cell', { name: '31 C', exact: true })).toBeVisible()
    await syncValue(32)
    await expect(readings.getByRole('cell', { name: '32 C', exact: true })).toBeVisible({ timeout: 10000 })
    const historicalEnd = new Date(Date.parse(measuredAt) + 7 * 3600000 + 60000).toISOString().slice(0, 16)
    await page.getByLabel('Đến', { exact: true }).fill(historicalEnd)
    await expect(readings.getByRole('cell', { name: '21 C', exact: true })).toBeVisible()
    await expect(readings.getByRole('cell', { name: '32 C', exact: true })).toHaveCount(0)
    await page.goto('/app/dashboard')
    await page.getByLabel('So sánh khu vực theo chỉ số').selectOption(String(type.id))
    const dashboardZones = page.getByRole('table', { name: 'Tổng hợp so sánh khu vực' })
    const south = dashboardZones.getByRole('row').filter({ hasText: 'South orchard' })
    await expect(south.getByRole('cell', { name: '40', exact: true })).toBeVisible()
    await expect(south.getByRole('cell', { name: '4', exact: true })).toBeVisible()
    await expect(dashboardZones.getByRole('row').filter({ hasText: 'North orchard' }).getByRole('cell', { name: '27', exact: true })).toHaveCount(3)
  } finally { await admin.close() }
})
