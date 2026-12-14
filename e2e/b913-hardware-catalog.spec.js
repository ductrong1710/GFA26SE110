import { expect, test } from '@playwright/test'

const hardware = {
  drivers: [
    { code: 'DHT11', label: 'DHT11', signal: 'DIGITAL', measurements: ['air_temperature', 'air_humidity'] },
    { code: 'SOIL_MOISTURE', label: 'Độ ẩm đất dạng điện trở', signal: 'ANALOG', measurements: ['soil_moisture'] },
  ],
  boards: [{ code: 'NODEMCU_V2_ESP12E', label: 'NodeMCU', pins: [{ code: 'A0', label: 'A0', signal: 'ANALOG' }] }],
}
const image = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=', 'base64')
const rect = (west, east) => ({ type: 'Polygon', coordinates: [[[west, 10], [east, 10], [east, 10.002], [west, 10.002], [west, 10]]] })

async function setup(page, width, role, respond) {
  const user = { id: 4, fullName: 'Tài khoản kiểm thử', roles: [role] }
  await page.setViewportSize({ width, height: 900 })
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(/^https:\/\/(?:services\.arcgisonline\.com|tile\.openstreetmap\.org)\//, route => route.abort())
  await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/auth/me') return route.fulfill({ json: { success: true, data: user } })
    if (path === '/api/installations/hardware-catalog') return route.fulfill({ json: { success: true, data: hardware } })
    const data = await respond(path, route.request())
    return route.fulfill({ json: { success: true, data: data ?? [] } })
  })
}

for (const width of [390, 1440]) {
  test('Admin assigns the SKU driver and previews derived measurements at ' + width, async ({ page }, testInfo) => {
    let submitted
    await setup(page, width, 'FarmAdministrator', (path, request) => {
      if (path === '/api/admin/inventory/imports/1') return { id: 1, quantity: 1, devices: [{ id: 1, deviceCode: submitted.serials[0] }] }
      if (path === '/api/admin/inventory/imports' && request.method() === 'POST') {
        submitted = request.postDataJSON()
        return 1
      }
    })
    await page.goto('/app/inventory')
    await page.getByRole('button', { name: 'Nhập kho', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Nhập kho' })
    await dialog.getByRole('button', { name: 'Nhập thủ công' }).click()
    const driver = dialog.getByLabel('Trình điều khiển cảm biến')
    await driver.selectOption('SOIL_MOISTURE')
    await expect(dialog.getByText('Chức năng đo theo trình điều khiển: Độ ẩm đất', { exact: true })).toBeVisible()
    await driver.selectOption('DHT11')
    await expect(dialog.getByText(/Nhiệt độ không khí · Độ ẩm không khí/)).toBeVisible()
    await dialog.getByLabel('Tên thiết bị').fill('DHT11')
    await dialog.getByLabel('Mã loại thiết bị (SKU)').fill('TEST-DHT')
    await dialog.getByLabel('Cách cấp mã').selectOption('list')
    await dialog.getByLabel('Mã số sê-ri').fill('TEST-DHT-001')
    await dialog.locator('input[type=file]').setInputFiles({ name: 'sensor.png', mimeType: 'image/png', buffer: image })
    await dialog.screenshot({ path: testInfo.outputPath('inventory-driver-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
    await expect(dialog).toContainText('TEST-DHT-001')
    await expect.poll(() => submitted?.entries[0]).toMatchObject({
      driverCode: 'DHT11', sensorBoardCode: null, measurements: ['air_temperature', 'air_humidity'],
    })
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })

  test('Engineer sees the analog capacity warning per zone and can save a draft at ' + width, async ({ page }, testInfo) => {
    const key = '583404d0-909f-4724-81dc-85027b00d112'
    const channel = width === 390 ? 'ON_SITE' : 'ONLINE'
    const products = [
      { id: 8, title: 'Điều phối cảm biến', deploymentRole: 'SENSOR_GATEWAY', sensorBoardCode: 'NODEMCU_V2_ESP12E', measurementsJson: '[]' },
      { id: 9, title: 'Đầu dò ẩm đất', deploymentRole: 'SENSOR',
        driverCode: width === 390 ? 'SOIL_MOISTURE_ANALOG' : 'SOIL_MOISTURE', measurementsJson: '["soil_moisture"]' },
    ].map(product => ({ ...product, revision: 1, inventoryDeviceTypeId: product.id, availableQuantity: 9, estimatedMonthlyRentVnd: 25000 }))
    const recommendation = (publicContentId, quantity) => ({ publicContentId, quantity, priceRevision: 1, monthlyRentVnd: 25000 })
    const zone = { key, name: 'Khu vực A', crop: 'Mít', power: 'GRID', verification: 'CUSTOMER', rentalMonths: 3, declaredAreaHa: 0.2,
      growth: 'Trưởng thành', description: 'Zone A', cropCondition: 'Tốt', boundary: rect(105, 105.002),
      deviceRecommendations: [recommendation(8, 1), recommendation(9, 2)] }
    let saves = 0
    let draft = { id: 151, revision: 1, version: 3, status: 'Draft', content: {
      farmName: 'Vườn kiểm thử', address: 'Cần Thơ', areaUnit: 'ha', verification: 'CUSTOMER', declaredArea: 1,
      crop: 'Mít', description: 'Khảo sát', monitoringNeeds: 'Độ ẩm', requestedInstallationAt: '2099-01-01T00:00:00Z',
      surveyChannel: channel, draftStep: 2, rentalPlanVersion: 1, images: [], boundary: rect(104.999, 105.005),
      zones: [zone, { ...zone, key: '583404d0-909f-4724-81dc-85027b00d113', name: 'Khu vực B',
        boundary: rect(105.002, 105.004), deviceRecommendations: [recommendation(8, 3)] }],
    } }
    await setup(page, width, 'FarmEngineer', (path, request) => {
      if (path.endsWith('/draft')) {
        saves++
        draft = { ...draft, version: draft.version + 1, content: request.postDataJSON().content }
        return draft
      }
      if (path.endsWith('/online-report')) return [draft]
      if (path.endsWith('/rental-catalog')) return products
      if (path.endsWith('/site-visit')) return { channel, processingVersion: 0, current: {
        workStatus: 'SURVEYING', reviewStatus: 'APPROVED', amountVnd: 0, scheduledAt: '2026-12-05T01:00:00Z',
        arrivedAt: '2026-12-05T02:00:00Z', surveyStartedAt: '2026-12-05T02:10:00Z', arrivalImages: [{}],
      } }
      if (path === '/api/consultations/945') return { id: 945, engineerId: 4, status: 'IN_PROGRESS', farmLocation: 'Cần Thơ', history: [] }
    })
    await page.goto('/app/consultations/945/survey/edit')
    const warning = page.getByText('Cần 2 chân Analog (A0), có 1 chân theo profile bo mạch.', { exact: true })
    await expect(warning).toBeVisible()
    await expect(page.getByText('Khu vực A · Kiểm tra kết nối')).toBeVisible()
    await expect(page.getByText('Khu vực B · Kiểm tra kết nối')).toHaveCount(0)
    await warning.scrollIntoViewIfNeeded()
    await page.screenshot({ path: testInfo.outputPath('engineer-zone-capacity-' + width + '.png') })
    await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
    await expect.poll(() => saves).toBe(1)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}
