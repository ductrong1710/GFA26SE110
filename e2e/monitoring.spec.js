import { test, expect } from '@playwright/test'

test('owner reads synchronized measurements and compares sensors while admin maintains threshold history', async ({ browser, page, request }) => {
  const base = process.env.E2E_API_URL
  if (base !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION) throw new Error('Use the disposable PostgreSQL browser harness.')
  let token
  async function post(path, data) {
    const response = await request.post(base + path, { data, headers: token ? { Authorization: 'Bearer ' + token } : {} })
    expect(response.ok(), path + ' ' + response.status()).toBeTruthy()
    return (await response.json()).data
  }
  const adminPassword = '123456'
  token = (await post('/api/auth/login', { email: 'admin@sep.local', password: adminPassword })).accessToken
  const password = process.env.SEED_ADMIN_PASSWORD
  const owner = await post('/api/users', { email: 'monitoring-owner@example.com', fullName: 'Monitoring owner', password, roles: ['FarmOwner'] })
  const farm = await post('/api/farms', { name: 'Sensor comparison farm' })
  await post('/api/farms/' + farm.id + '/members', { userId: owner.id })
  const type = await post('/api/sensor-types', { code: 'BROWSER-TEMP', name: 'Orchard temperature', unit: 'C' })
  const unknownUnit = await post('/api/sensor-types', { code: 'BROWSER-RAW', name: 'Unspecified unit' })
  const devices = []
  for (const [code, value, zoneName] of [['SOUTH-1', 21, 'South orchard'], ['NORTH-1', 27, 'North orchard']]) {
    const zone = await post('/api/farms/' + farm.id + '/zones', { name: zoneName })
    const node = await post('/api/sensor-nodes', { zoneId: zone.id, deviceCode: code, name: code + ' thermometer', status: 'ONLINE' })
    await post('/api/sensor-nodes/' + node.id + '/channels', { sensorTypeId: type.id, channelCode: 'temperature', name: "Nhiệt độ" })
    devices.push({ id: node.id, code, value, zoneName })
  }
  const gateway = await post('/api/gateways', { code: 'MONITOR-GATEWAY', name: 'Monitoring gateway', gatewayType: 'ESP32', status: 'ONLINE' })
  const credential = await post('/api/gateways/' + gateway.id + '/credential')
  const measuredAt = new Date(Date.now() - 180000).toISOString()
  const response = await request.post(base + '/api/device/gateways/' + gateway.id + '/sync', {
    headers: { 'X-Gateway-Code': gateway.code, 'X-Api-Key': credential.apiKey },
    data: { batchKey: 'browser-temperature', records: devices.map(d => ({ sensorNodeCode: d.code, channelCode: 'temperature',
      sourceRecordKey: d.code + '-reading', measuredAt, collectedAt: measuredAt, value: d.value })) },
  })
  expect(response.ok()).toBeTruthy()
  async function login(tab, email, secret) {
    await tab.goto('/dang-nhap')
    await tab.getByLabel('Email', { exact: true }).fill(email)
    await tab.locator('input[name=password]').fill(secret)
    const signedIn = tab.waitForResponse(res => res.request().method() === 'POST' && res.url().endsWith('/api/auth/login'))
    await tab.locator('button[type=submit]').click()
    expect((await signedIn).ok()).toBeTruthy()
    await expect(tab.getByRole('button', { name: /(?:Tài khoản: )/ })).toBeVisible({ timeout: 15000 })
  }
  const quietZone = await post('/api/farms/' + farm.id + '/zones', { name: 'Offline devices' })
  const offlineNodes = []
  for (const [code, lastSeenAt] of [['PREVIOUSLY-SEEN', '2026-01-10T01:00:00Z'], ['NEVER-SEEN', null]]) {
    const node = await post('/api/sensor-nodes', { zoneId: quietZone.id, deviceCode: code, name: code, status: 'OFFLINE', lastSeenAt })
    await post('/api/sensor-nodes/' + node.id + '/channels', { sensorTypeId: type.id, channelCode: 'temperature', name: "Nhiệt độ" })
    offlineNodes.push(node)
  }
  await login(page, owner.email, password)
  for (const [i, message] of ["Thiết bị mất kết nối. Nhận dữ liệu gần nhất lúc 10 Jan 2026, 08:00.", "Thiết bị mất kết nối. Chưa ghi nhận thời gian liên lạc."].entries()) {
    await page.goto('/app/sensors/' + offlineNodes[i].id)
    await expect(page.getByText(message, { exact: true })).toBeVisible()
    await expect(page.getByRole('table', { name: "Lịch sử kênh đo" }).getByText("Không có dữ liệu cảm biến theo bộ lọc đã chọn.")).toBeVisible()
  }
  await page.goto('/app/sensors/' + devices[0].id)
  await expect(page.getByRole('table', { name: "Kênh cảm biến và số đo mới nhất" }).getByRole('cell', { name: '21', exact: true })).toBeVisible()
  await expect(page.getByRole('table', { name: "Lịch sử kênh đo" }).getByRole('cell', { name: '21', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: "Cấu hình ngưỡng" })).toHaveCount(0)
  for (let i = 1; i <= 18; i++) await post('/api/farms/' + farm.id + '/zones', { name: 'Additional orchard ' + i })
  const lastBatch = page.waitForResponse(res => {
    const url = new URL(res.url())
    return url.pathname === '/api/zones/compare' && url.searchParams.get('sensorTypeId') === String(type.id) &&
      url.searchParams.get('zoneIds')?.split(',').length === 1
  })
  const invalidComparison = await request.get(base + '/api/zones/compare', {
    headers: { Authorization: 'Bearer ' + token }, params: { zoneIds: quietZone.id, sensorTypeId: unknownUnit.id },
  })
  expect(invalidComparison.status()).toBe(422)
  expect((await invalidComparison.json()).message).toBe("Chỉ so sánh số đo cùng loại và đơn vị.")
  await page.goto('/app/sensor-data/compare-zones')
  await page.getByLabel("Loại cảm biến").selectOption(String(unknownUnit.id))
  await expect(page.getByRole('alert').filter({ hasText: "Chỉ so sánh số đo cùng loại và đơn vị." })).toBeVisible()
  await expect(page.getByRole('table', { name: "Tổng hợp so sánh cảm biến" })).toHaveCount(0)
  await page.getByRole('combobox', { name: "Loại cảm biến" }).selectOption(String(type.id))
  expect((await lastBatch).ok()).toBeTruthy()
  await expect(page.getByRole('table', { name: "Tổng hợp so sánh khu vực" }).getByRole('row')).toHaveCount(22)
  const comparison = page.getByRole('table', { name: "Tổng hợp so sánh cảm biến" })
  for (const d of devices) {
    const zone = page.getByRole('table', { name: "Tổng hợp so sánh khu vực" }).getByRole('row').filter({ hasText: d.zoneName })
    await expect(zone.getByRole('cell', { name: String(d.value), exact: true })).toHaveCount(3)
    await expect(zone.getByRole('cell', { name: '1', exact: true })).toBeVisible()
    const row = comparison.getByRole('row').filter({ hasText: d.code })
    await expect(row.getByRole('cell', { name: String(d.value), exact: true })).toHaveCount(3)
    await expect(row.getByRole('cell', { name: '1', exact: true })).toBeVisible()
  }
  const admin = await browser.newPage({ baseURL: 'http://127.0.0.1:5179' })
  try {
    await login(admin, 'admin@sep.local', adminPassword)
    await admin.goto('/app/sensors/' + devices[0].id)
    await admin.getByRole('button', { name: "Cấu hình ngưỡng" }).click()
    await admin.getByLabel("Lớn nhất", { exact: true }).fill('35')
    const saved = admin.waitForResponse(res => res.request().method() === 'PUT' && res.url().endsWith('/threshold'))
    await admin.getByRole('button', { name: "Lưu cấu hình" }).click()
    expect((await saved).ok()).toBeTruthy()
    await admin.reload()
    await admin.getByRole('button', { name: "Lịch sử ngưỡng" }).click()
    await expect(admin.getByRole('table', { name: "Lịch sử cấu hình ngưỡng" }).getByRole('cell', { name: '35', exact: true })).toBeVisible()
    const at = new Date().toISOString()
    const abnormal = await request.post(base + '/api/device/gateways/' + gateway.id + '/sync', {
      headers: { 'X-Gateway-Code': gateway.code, 'X-Api-Key': credential.apiKey },
      data: { batchKey: 'above-threshold', records: [{ sensorNodeCode: devices[0].code, channelCode: 'temperature',
        sourceRecordKey: 'hot-orchard', measuredAt: at, collectedAt: at, value: 40 }] },
    })
    expect(abnormal.ok()).toBeTruthy()
    async function openAlert(tab) {
      await tab.goto('/app/alerts')
      await tab.getByRole('table', { name: "Quản lý cảnh báo" }).getByRole('row').filter({ hasText: "Cảm biến #" + devices[0].id }).getByRole('button').click()
      return tab.getByRole('dialog', { name: "Chi tiết cảnh báo" })
    }
    const ownerAlert = await openAlert(page)
    await expect(ownerAlert.getByRole('button', { name: "Tiếp nhận" })).toHaveCount(0)
    const adminAlert = await openAlert(admin)
    await adminAlert.getByRole('button', { name: "Tiếp nhận" }).click()
    await expect(adminAlert.getByRole('region', { name: "Lịch sử cảnh báo" }).getByText("Đã tiếp nhận", { exact: true })).toBeVisible()
    await adminAlert.getByLabel("Ghi chú xử lý").fill('Checked orchard thermometer')
    await adminAlert.getByRole('button', { name: "Thêm ghi chú xử lý" }).click()
    await expect(adminAlert.getByText('Checked orchard thermometer', { exact: true })).toBeVisible()
    await adminAlert.getByRole('button', { name: "Đóng cảnh báo" }).click()
    await expect(adminAlert.getByRole('region', { name: "Lịch sử cảnh báo" }).getByText("Đã đóng", { exact: true })).toBeVisible()
    const history = (await openAlert(page)).getByRole('region', { name: "Lịch sử cảnh báo" })
    for (const action of ["Đã phát hiện cảnh báo", "Đã tiếp nhận", "Ghi chú xử lý", "Đã đóng", 'Checked orchard thermometer']) {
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
    const latest = page.getByRole('table', { name: "Kênh cảm biến và số đo mới nhất" })
    await expect(latest.getByRole('cell', { name: '40', exact: true })).toBeVisible()
    await syncValue(31)
    await Promise.all([latest, page.getByRole('table', { name: "Lịch sử kênh đo" })].map(table =>
      expect(table.getByRole('cell', { name: '31', exact: true })).toBeVisible({ timeout: 10000 })))
    await page.goto('/app/sensor-data')
    await page.getByLabel("Loại cảm biến").selectOption(String(type.id))
    const readings = page.getByRole('table', { name: "Số đo cảm biến" })
    await expect(readings.getByRole('cell', { name: '31 C', exact: true })).toBeVisible()
    await syncValue(32)
    await expect(readings.getByRole('cell', { name: '32 C', exact: true })).toBeVisible({ timeout: 10000 })
    const historicalEnd = new Date(Date.parse(measuredAt) + 7 * 3600000 + 60000).toISOString().slice(0, 16)
    await page.getByLabel("Đến", { exact: true }).fill(historicalEnd)
    await expect(readings.getByRole('cell', { name: '21 C', exact: true })).toBeVisible()
    await expect(readings.getByRole('cell', { name: '32 C', exact: true })).toHaveCount(0)
    await page.goto('/app/dashboard')
    await page.getByLabel("So sánh khu vực theo chỉ số").selectOption(String(type.id))
    const dashboardZones = page.getByRole('table', { name: "Tổng hợp so sánh khu vực" })
    const south = dashboardZones.getByRole('row').filter({ hasText: 'South orchard' })
    await expect(south.getByRole('cell', { name: '40', exact: true })).toBeVisible()
    await expect(south.getByRole('cell', { name: '4', exact: true })).toBeVisible()
    await expect(dashboardZones.getByRole('row').filter({ hasText: 'North orchard' }).getByRole('cell', { name: '27', exact: true })).toHaveCount(3)
  } finally { await admin.close() }
})
