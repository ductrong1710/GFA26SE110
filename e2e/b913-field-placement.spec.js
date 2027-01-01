import { expect, test } from '@playwright/test'

const polygon = (west, south, east, north) => ({
  type: 'Polygon', coordinates: [[[west, south], [east, south], [east, north], [west, north], [west, south]]],
})
const farm = polygon(106.8, 10.7, 106.81, 10.71)
const zones = [
  { id: 10, name: 'Zone A', boundary: polygon(106.801, 10.701, 106.804, 10.704) },
  { id: 11, name: 'Zone B', boundary: polygon(106.805, 10.701, 106.809, 10.704) },
]
const rows = [
  { serialId: 1, lineId: 1, zoneId: null, equipmentScope: 'FARM', deploymentRole: 'UAV', name: 'UAV khảo sát', sku: 'UAV-01', serial: 'UAV-101' },
  { serialId: 2, lineId: 2, zoneId: null, equipmentScope: 'FARM', deploymentRole: 'UAV_GATEWAY', name: 'UAV Gateway', sku: 'UG-01', serial: 'UG-101' },
  { serialId: 3, lineId: 3, zoneId: 10, equipmentScope: 'ZONE', deploymentRole: 'SENSOR', name: 'Cảm biến độ ẩm', sku: 'S-01', serial: 'S-101' },
  { serialId: 4, lineId: 4, zoneId: 11, equipmentScope: 'ZONE', deploymentRole: 'SENSOR_GATEWAY', name: 'Sensor Gateway', sku: 'SG-01', serial: 'SG-101' },
]
const points = [
  { key: 'landing', latitude: 10.706, longitude: 106.805 },
  { key: 'mount', latitude: null, longitude: null, uavLandingPointKey: 'landing' },
  { key: 'north', latitude: 10.702, longitude: 106.802 },
  { key: 'south', latitude: 10.702, longitude: 106.807 },
].map((point, index) => ({ ...rows[index], ...point, proposalLineId: rows[index].lineId }))
const timestamp = '2026-12-04T08:00:00Z'
const user = { id: 8, fullName: 'KTV thử nghiệm', roles: ['Technician'] }
const trip = { id: 1, number: 1, departedAt: timestamp, arrivedAt: timestamp, installationStartedAt: timestamp,
  plan: { appointmentAt: timestamp, expectedReturnAt: '2026-12-04T10:00:00Z', outboundMeters: 1500, returnMeters: 1500 } }
const jobUrl = '/app/installation-jobs/41'
const placementUrl = serialId => jobUrl + '/devices/' + serialId + '/placement'

async function setup(page, testInfo, width, actor = user) {
  const pageErrors = []
  page.on('pageerror', error => pageErrors.push(error.message))
  await page.setViewportSize({ width, height: 900 })
  const origin = new URL(testInfo.project.use.baseURL).origin
  await page.context().grantPermissions(['geolocation'], { origin })
  await page.context().setGeolocation({ latitude: 10.698, longitude: 106.802 })
  const job = { id: 41, status: 'IN_PROGRESS', technicianId: user.id, history: [], lines: [], trip,
    farmName: 'Farm A', acceptanceDeadlineAt: timestamp, scheduledAt: timestamp, scheduledEndAt: timestamp }
  const view = {
    revision: 8, status: 'IN_PROGRESS', canWork: true, canConfigureFarm: true, serverTime: timestamp, trips: [trip],
    zones, farmBoundary: farm, faults: [], reports: [], surveyGeometry: { farmName: job.farmName, boundary: farm, zones, proposedDevicePoints: points },
    actualGeometry: { farm: { boundary: farm, confirmedOnSite: true, method: 'GPS' },
      zones: zones.map(zone => ({ zoneId: zone.id, shape: { boundary: zone.boundary, confirmedOnSite: true, method: 'GPS' } })) },
    requirements: rows.map(row => ({ lineId: row.lineId, zoneId: row.zoneId, name: row.name, sku: row.sku, quantity: 1, equipmentScope: row.equipmentScope })),
    devices: rows.map(row => ({ ...row, typeId: row.lineId, measurements: row.serialId === 3 ? ['soil_moisture'] : [], readings: [], positionConfirmed: false })),
  }
  const submissions = []
  let configurationAttempts = 0
  const driverCode = width === 768 ? null : 'SOIL_MOISTURE'
  const topology = {
    canEdit: true,
    assets: [...rows.map(row => ({ ...row, kind: row.deploymentRole, driverCode: row.serialId === 3 ? driverCode : null,
      measurements: row.serialId === 3 ? ['soil_moisture'] : [] })),
      ...(driverCode ? [{ ...rows[2], serialId: 6, serial: 'S-102', kind: 'SENSOR', driverCode, measurements: ['soil_moisture'] }] : []),
      { serialId: 5, kind: 'SENSOR_GATEWAY', name: 'Sensor Gateway A', sku: 'SG-01', serial: 'SG-102', zoneId: 10,
        latitude: 10.7015, longitude: 106.8025, measurements: [], sensorBoardCode: 'NODEMCU_V2_ESP12E' }],
    configurations: [],
  }
  await page.addInitScript(value => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), actor)
  await page.route(/^https:\/\/(?:services\.arcgisonline\.com|tile\.openstreetmap\.org)\//, route => route.abort())
  await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
    const url = new URL(route.request().url())
    if (route.request().method() === 'PUT' && url.pathname.includes('/field-work/devices/')) {
      const body = route.request().postDataJSON()
      const id = Number(url.pathname.split('/').at(-1))
      submissions.push({ id, body })
      if (id === 3 && submissions.filter(item => item.id === 3).length === 1)
        return route.fulfill({ status: 409, json: { success: false, message: 'Nhiệm vụ đã thay đổi. Hãy tải lại.' } })
      const device = view.devices.find(row => row.serialId === id)
      Object.assign(device, body, { positionConfirmed: true, confirmedAt: timestamp, confirmedByUserId: user.id })
      view.revision += 1
      return route.fulfill({ status: 204 })
    }
    if (route.request().method() === 'PUT' && url.pathname.endsWith('/connections/assign-uav')) {
      expect(route.request().postDataJSON()).toEqual({ expectedRevision: view.revision, uavGatewaySerialId: 2, uavSerialId: 1 })
      topology.assets[1].mountedOnUavSerialId = 1
      view.revision += 1
      return route.fulfill({ status: 204 })
    }
    if (route.request().method() === 'PUT' && url.pathname.endsWith('/connections/sensor-gateways/5')) {
      const body = route.request().postDataJSON()
      expect(body).toEqual({ expectedRevision: view.revision, uavGatewaySerialId: 2, sensors: [
        { serialId: 3, ...(driverCode && { signalPin: 'A0' }) },
      ] })
      if (++configurationAttempts === 1 && width === 390) {
        view.revision++
        return route.fulfill({ status: 409, json: { success: false, message: 'Nhiệm vụ đã thay đổi. Hãy tải lại.' } })
      }
      const saved = { id: 1, version: 1, configuration: { sensorGatewaySerialId: 5, uavGatewaySerial: 'UG-101',
        nodeCode: 'MF01-SG-5', wiringValidated: Boolean(driverCode), sensors: [{ ...rows[2], ...points[2], ...body.sensors[0], driverCode,
          channels: [{ measurementCode: 'soil_moisture', channelCode: 'mf01-3-soil_moisture' }] }] } }
      topology.configurations.push(saved)
      view.revision += 1
      return route.fulfill({ json: { success: true, data: saved } })
    }
    const hardware = { drivers: [{ code: 'SOIL_MOISTURE', label: 'Cảm biến độ ẩm đất', signal: 'ANALOG' }],
      boards: [{ code: 'NODEMCU_V2_ESP12E', label: 'NodeMCU', pins: [{ code: 'A0', label: 'A0 · Analog', signal: 'ANALOG' },
        { code: 'GPIO4', label: 'D2 · GPIO4', signal: 'DIGITAL' }, { code: 'GPIO5', label: 'D1 · GPIO5', signal: 'DIGITAL' }] }] }
    const data = url.pathname === '/api/installations/hardware-catalog' ? hardware
      : url.pathname === '/api/auth/me' ? actor : url.pathname.endsWith('/field-work') ? view
      : /\/field-work\/sensor-configurations\/\d+$/.test(url.pathname) ? { history: [] }
      : url.pathname.endsWith('/field-work/connections') ? { ...topology, revision: view.revision } : url.pathname === '/api/installation-jobs/41' ? job : []
    return route.fulfill({ json: { success: true, data } })
  })
  return { view, submissions, driverCode, pageErrors, configurationAttempts: () => configurationAttempts }
}

for (const width of [390, 768, 1440]) {
  test('technician confirms the issued Pi before mounting at ' + width, async ({ page }, testInfo) => {
    const { view, pageErrors } = await setup(page, testInfo, width)
    view.canConfigureFarm = false
    view.canLinkFarm = true
    view.farmLinked = false
    view.requiresActualBoundary = width !== 768
    await page.route('**/field-work/connections/assign-uav', route => {
      view.devices[1].positionConfirmed = true
      view.revision++
      return route.fulfill({ status: 204 })
    })
    await page.goto(jobUrl + '?work=devices')
    await expect(page.getByRole('combobox', { name: 'UAV Gateway (Raspberry Pi)' })).toBeVisible()
    const request = page.waitForRequest(r => r.method() === 'PUT' && r.url().endsWith('/field-work/connections/assign-uav'))
    await page.getByRole('button', { name: 'Xác nhận Raspberry Pi', exact: true }).click()
    expect((await request).postDataJSON()).toEqual({ expectedRevision: 8, confirmPiOnly: true, confirmFarm: true, uavGatewaySerialId: 2 })
    await expect(page.getByText(/Đã xác nhận Raspberry Pi/)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Xác nhận liên kết', exact: true })).toBeEnabled()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    expect(pageErrors).toEqual([])
  })

  test('restores placed devices and selects a Zone sensor from the map at ' + width, async ({ page }, testInfo) => {
    const { view, submissions, pageErrors } = await setup(page, testInfo, width)
    view.requiresActualBoundary = true
    const gateway = { ...view.devices[3], serialId: 5, lineId: 5, zoneId: 10, serial: 'GW-ESP8266-LOT-20261214-01-0001',
      sensorBoardCode: 'NODEMCU_V2_ESP12E', positionConfirmed: true, latitude: 10.702, longitude: 106.802 }
    const soil = view.devices[2]
    Object.assign(soil, { driverCode: 'SOIL_MOISTURE', positionConfirmed: true, latitude: 10.703, longitude: 106.803,
      serial: 'SENSOR-SOIL-RES-LOT-SOIL-20261214-0001', notes: 'Luống A' })
    view.devices.push(gateway, { ...soil, serialId: 6, lineId: 6, serial: 'SENSOR-DHT11-LOT-DHT11-20261214-0001',
      name: 'DHT11', driverCode: 'DHT11', latitude: 10.7026, notes: '' })
    await page.goto(jobUrl + '/devices/placement?zone=10')
    const form = page.getByRole('region', { name: 'Xác nhận vị trí lắp đặt thiết bị' })
    const picker = form.locator('.placement-picker').filter({ has: page.getByRole('combobox', { name: 'Sensor Gateway' }) })
    await expect(picker).toContainText(gateway.serial)
    await expect(form.getByText('Vị trí đã lưu · 10.702, 106.802')).toBeVisible()
    const waiting = form.getByRole('region', { name: 'Cảm biến chờ kết nối' })
    await expect(waiting.getByRole('button')).toHaveCount(2)
    await expect(waiting.getByText(soil.serial)).toBeVisible()
    await expect(waiting.getByText('DHT11', { exact: true })).toBeVisible()
    await form.locator('fieldset.installation-device-inspector').screenshot({ path: testInfo.outputPath('zone-restored-' + width + '.png') })
    await form.getByRole('button', { name: 'Thực tế · ' + soil.name + ' · ' + soil.serial }).click()
    await expect(form.getByLabel('Vĩ độ', { exact: true })).toHaveValue('10.703')
    await expect(form.getByLabel('Kinh độ', { exact: true })).toHaveValue('106.803')
    await expect(form.getByLabel('Ghi chú (không bắt buộc)')).toHaveValue(soil.notes)
    await expect(form.getByRole('combobox', { name: 'Chân kết nối', exact: true })).toHaveValue('A0')
    await expect(form.getByRole('button', { name: 'Lưu kết nối' })).toBeEnabled()
    await expect(form.getByText('Loại cảm biến · Cảm biến độ ẩm đất')).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width + 1)
    await form.locator('fieldset.installation-device-inspector').screenshot({ path: testInfo.outputPath('zone-selected-' + width + '.png') })
    await form.getByRole('button', { name: 'Hủy', exact: true }).click()
    await form.getByRole('combobox', { name: 'Khu vực', exact: true }).selectOption('11')
    await expect(picker).toContainText('SG-101')
    await expect(form.getByText(soil.serial)).toHaveCount(0)
    expect(submissions).toEqual([])
    expect(pageErrors).toEqual([])
  })

  test('technician opens placement for the selected Zone only at ' + width, async ({ page }, testInfo) => {
    const { view, pageErrors } = await setup(page, testInfo, width)
    view.requiresActualBoundary = true
    view.devices.push({ ...view.devices[3], serialId: 5, lineId: 5, zoneId: 10, serial: 'SG-102' })
    await page.goto(jobUrl + '?work=devices')
    await page.getByLabel('Phạm vi hiển thị').selectOption('10')
    await page.getByRole('link', { name: 'Xác nhận vị trí lắp đặt thiết bị' }).click()
    const placement = page.getByRole('region', { name: 'Xác nhận vị trí lắp đặt thiết bị' })
    for (const [id, name, serial, other] of [[10, 'Zone A', 'SG-102', 'SG-101'], [11, 'Zone B', 'SG-101', 'SG-102']]) {
      if (id === 11) await placement.getByRole('combobox', { name: 'Khu vực', exact: true }).selectOption('11')
      await expect(page).toHaveURL(jobUrl + '/devices/placement?zone=' + id)
      await expect(placement.getByRole('heading', { name: 'Vị trí lắp đặt · ' + name })).toBeVisible()
      const picker = placement.getByRole('combobox', { name: 'Sensor Gateway', exact: true })
      await expect(placement.locator('.placement-picker').filter({ has: page.getByRole('combobox', { name: 'Sensor Gateway', exact: true }) })).toContainText(serial)
      await picker.press('ArrowDown')
      await expect(page.locator('.ant-select-item-option-content').filter({ hasText: serial })).toBeVisible()
      await expect(page.locator('.ant-select-item-option-content').filter({ hasText: other })).toHaveCount(0)
      await picker.press('Escape')
    }
    await expect(page.getByRole('link', { name: 'Về tổng quan vị trí lắp đặt' })).toHaveCount(0)
    await page.goBack()
    await expect(page.getByLabel('Phạm vi hiển thị')).toBeVisible()
    expect(pageErrors).toEqual([])
  })

  test('technician compares approved positions and confirms equipment at ' + width, async ({ page }, testInfo) => {
    test.setTimeout(45000)
    const { view, submissions, driverCode, pageErrors, configurationAttempts } = await setup(page, testInfo, width)
    await page.goto(jobUrl + '?work=reports')
    await expect(page.getByRole('region', { name: 'Tiến trình lắp đặt' }).getByRole('button', { name: 'Lắp đặt, cấu hình và kiểm thử' }))
      .toHaveAttribute('aria-current', 'step')
    await expect(page.getByRole('heading', { name: 'Việc cần kiểm tra tại vườn' })).toBeVisible()
    const workAreas = page.getByRole('navigation', { name: 'Khu vực công việc lắp đặt' })
    await workAreas.getByRole('button', { name: 'Lắp đặt thiết bị', exact: true }).click()
    const mapCard = page.getByRole('region', { name: 'Tổng quan vị trí lắp đặt', exact: true })
    await expect(page.getByText('Công việc lắp đặt #41', { exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Farm A', level: 1, exact: true })).toBeVisible()
    const focus = mapCard.getByLabel('Phạm vi hiển thị')
    await expect(mapCard.getByRole('button', { name: /^AE đề xuất ·/ })).toHaveCount(0)
    await expect(mapCard.getByRole('button', { name: /^Thực tế ·/ })).toHaveCount(0)
    await expect(mapCard.getByText('Chưa có thiết bị đã xác nhận vị trí', { exact: true })).toBeVisible()
    await focus.selectOption('10')
    const north = page.getByRole('region', { name: 'Zone A', exact: true })
    const placement = page.locator('.installation-field-workspace')
    const submit = placement.getByRole('button', { name: 'Xác nhận', exact: true })
    await test.step('Require a confirmed on-site boundary on the dedicated placement route', async () => {
      view.actualGeometry.zones[0].shape.confirmedOnSite = false
      await north.getByRole('button', { name: 'Xác nhận vị trí lắp đặt', exact: true }).click()
      await expect(page).toHaveURL(placementUrl(3))
      await expect(placement.getByRole('heading', { name: 'Xác nhận vị trí lắp đặt', exact: true })).toBeVisible()
      await expect(placement.getByRole('status')).toHaveText('Cần hoàn tất và lưu ranh giới thực đo của Zone này trước khi xác nhận vị trí thiết bị.')
      await expect(placement.getByRole('link', { name: 'Mở trang đo ranh giới', exact: true })).toHaveAttribute('href', jobUrl + '/field-workspace')
      await expect(submit).toHaveCount(0)
      await page.reload()
      await expect(placement.getByRole('status')).toHaveText('Cần hoàn tất và lưu ranh giới thực đo của Zone này trước khi xác nhận vị trí thiết bị.')
      view.actualGeometry.zones[0].shape.confirmedOnSite = true
      await page.reload()
      await expect(page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Công việc #41', exact: true })).toHaveAttribute('href', jobUrl + '?work=devices')
    })
    await test.step('Keep original GPS and confirmed coordinates through a position conflict', async () => {
      await expect(placement.getByLabel('Mã nhận diện IoT')).toHaveCount(0)
      await expect(submit).toBeDisabled()
      await placement.getByLabel('Vĩ độ', { exact: true }).fill('10.702')
      await placement.getByLabel('Kinh độ', { exact: true }).fill('106.802')
      await placement.getByRole('button', { name: 'Vị trí hiện tại', exact: true }).click()
      await expect(placement.getByText(/GPS gốc nằm ngoài ranh giới/)).toBeVisible()
      await expect(placement.getByLabel('Lý do điều chỉnh vị trí')).toHaveCount(0)
      await expect(submit).toBeEnabled()
      await submit.click()
      await expect(placement.getByRole('alert')).toContainText('Nhiệm vụ đã thay đổi')
      await expect(placement.getByLabel('Lý do điều chỉnh vị trí')).toHaveCount(0)
      await expect(placement.getByLabel('Vĩ độ', { exact: true })).toHaveValue('10.702')
      await expect(placement.getByLabel('Điểm AE đề xuất')).toHaveCount(0)
      await submit.click()
      await expect(page).toHaveURL(jobUrl + '?work=devices')
      expect(submissions.filter(item => item.id === 3)).toHaveLength(2)
      expect(submissions.at(-1).body.proposedPointKey).toBeUndefined()
      expect(submissions.at(-1).body.positionAdjustmentReason).toBeUndefined()
      expect(submissions.at(-1).body).toMatchObject({ rawGpsLatitude: 10.698,
        rawGpsLongitude: 106.802, latitude: 10.702, longitude: 106.802,
        hardwareCode: null, channels: [] })
    })
    await test.step('Show only confirmed zone equipment in the installation overview', async () => {
      const actual = mapCard.getByRole('button', { name: 'Thực tế · Cảm biến độ ẩm · S-101', exact: true })
      await expect(actual).toBeVisible()
      await actual.press('Enter')
      await expect(mapCard.locator('.leaflet-popup-content')).toContainText('SKU S-01')
      await expect(mapCard.locator('.leaflet-popup-content')).toContainText('Serial S-101')
      await expect(mapCard.getByRole('region', { name: 'Dữ liệu thiết bị đã lắp', exact: true })).toContainText('Chưa có số đo')
      await focus.selectOption('11')
      // Overview retains all markers. Only the inspector and equipment list follow the selected zone.
      const south = mapCard.getByRole('region', { name: 'Thiết bị tại Zone B' })
      await expect(south).toBeVisible()
      await expect(south).not.toContainText('S-101')
      await expect(mapCard.getByText('Zone B · Chưa có thiết bị đã xác nhận vị trí', { exact: true })).toBeVisible()
      await focus.selectOption('10')
      await expect(mapCard.getByRole('region', { name: 'Thiết bị tại Zone A' })).toContainText('S-101')
      await expect(south).toHaveCount(0)
      await expect(actual).toBeVisible()
      await expect(mapCard.getByRole('button', { name: /^AE đề xuất ·/ })).toHaveCount(0)
    })
    await test.step('Configure a farm gateway without legacy proposal coordinates', async () => {
      await page.goto(placementUrl(2))
      await placement.getByLabel('Mã nhận diện IoT').fill('uav-gateway')
      await expect(placement.getByLabel('Điểm AE đề xuất')).toHaveCount(0)
      await expect(placement.getByLabel('Vĩ độ')).toHaveCount(0)
      await expect(placement.getByLabel('Kinh độ')).toHaveCount(0)
      await submit.click()
      await expect(page).toHaveURL(jobUrl + '?work=devices')
      expect(submissions.at(-1).body).toMatchObject({ kind: 'gateway', hardwareCode: 'uav-gateway', latitude: null, longitude: null })
      expect(submissions.at(-1).body.proposedPointKey).toBeUndefined()
      const gatewayRow = page.getByRole('row').filter({ hasText: 'UG-101' })
      await gatewayRow.getByText('Xem thông tin thiết bị', { exact: true }).click()
      const details = page.getByRole('dialog', { name: 'Thông tin thiết bị' })
      await expect(details.getByText('UG-101', { exact: true })).toBeVisible()
      await expect(details.locator('dt:text-is("Mã IoT") + dd')).toHaveText('uav-gateway')
      await details.getByRole('button', { name: 'Đóng hộp thoại' }).click()
      await expect(details).toHaveCount(0)
      await expect(mapCard.getByRole('button', { name: /UG-101/ })).toHaveCount(0)
    })
    const connections = page.getByRole('region', { name: 'Cấu hình và kiểm tra IoT', exact: true })
    const dialog = page.getByRole('dialog')
    await connections.getByRole('button', { name: 'Xác nhận gắn bộ thu trên thiết bị bay', exact: true }).click()
    await dialog.getByRole('combobox', { name: 'UAV', exact: true }).selectOption('1')
    await dialog.getByRole('combobox', { name: 'Bộ thu trên thiết bị bay', exact: true }).selectOption('2')
    await dialog.getByRole('button', { name: 'Lưu xác nhận gắn' }).click()
    await expect(connections.getByText(/Đã ghi nhận gắn trên UAV-101/)).toBeVisible()
    await focus.selectOption('10')
    await connections.getByText('Thông tin và cấu hình nâng cao', { exact: true }).click()
    await connections.getByRole('button', { name: 'Cấu hình cảm biến' }).click()
    await expect(dialog.getByRole('combobox', { name: 'Bộ thu trên thiết bị bay', exact: true })).toHaveCount(0)
    await expect(dialog.locator('summary[aria-label="Số sê-ri bộ thu trên thiết bị bay UG-101"]')).toBeVisible()
    await dialog.getByLabel('Kết nối cảm biến này').check()
    if (driverCode) await expect(dialog.getByText('Chân tín hiệu · A0 · Analog')).toBeVisible()
    await dialog.getByRole('button', { name: 'Lưu cấu hình', exact: true }).scrollIntoViewIfNeeded()
    await expect(dialog.getByRole('button', { name: 'Lưu cấu hình', exact: true })).toBeInViewport()
    await page.screenshot({ path: testInfo.outputPath('sensor-gateway-dialog-' + width + '.png') })
    await expect(dialog.getByRole('group', { name: 'Chân tín hiệu', exact: true })).toHaveCount(0)
    await expect(dialog.getByLabel(/Mã kênh/)).toHaveCount(0)
    await dialog.getByRole('button', { name: 'Lưu cấu hình' }).click()
    if (width === 390) {
      await expect(dialog.getByText(/Hãy đóng và mở lại cấu hình/)).toBeVisible()
      await expect(dialog.getByRole('button', { name: 'Lưu cấu hình' })).toBeDisabled()
      await expect(dialog.getByLabel('Kết nối cảm biến này')).toBeChecked()
      await expect(page.locator('.Toastify__toast--error')).toHaveCount(0)
      await dialog.getByRole('button', { name: 'Đóng', exact: true }).click()
      await connections.getByRole('button', { name: 'Cấu hình cảm biến' }).click()
      await dialog.getByLabel('Kết nối cảm biến này').check()
      await dialog.getByRole('button', { name: 'Lưu cấu hình' }).click()
      await expect.poll(configurationAttempts).toBe(2)
    }
    await expect(connections.getByText('Đã lưu cấu hình kết nối.', { exact: true })).toHaveCount(1)
    await connections.getByText('Trạng thái cấu hình', { exact: true }).click()
    await expect(connections.getByText(driverCode ? /Phiên bản 1 đã lưu · Chân hợp lệ theo catalog/ : /Phiên bản 1 đã lưu · Chưa xác minh đấu nối phần cứng/)).toBeVisible()
    await expect(connections.getByText('Chưa có xác nhận thiết bị đã áp dụng cấu hình.')).toBeVisible()
    await expect(connections.getByText('Bộ thu dữ liệu cảm biến chưa báo nhận', { exact: true })).toBeVisible()
    await expect(connections.getByText('Bộ thu trên thiết bị bay chưa báo nhận', { exact: true })).toBeVisible()
    if (driverCode) {
      const edit = connections.getByRole('button', { name: 'Sửa cấu hình', exact: true })
      if (!await edit.isVisible()) await connections.getByText('Thông tin và cấu hình nâng cao', { exact: true }).click()
      await edit.click()
      await dialog.getByRole('combobox', { name: 'Cảm biến', exact: true }).selectOption('6')
      await expect(dialog.getByText('A0 · Analog đang được sử dụng.')).toBeVisible()
      await expect(dialog.getByLabel('Kết nối cảm biến này')).toBeDisabled()
      await dialog.getByText('Thiết bị đang dùng chân', { exact: true }).click()
      await expect(dialog.locator('summary[aria-label^="A0"][aria-label$="S-101"]')).toBeVisible()
      await dialog.getByRole('button', { name: 'Đóng', exact: true }).click()
    }
    await expect(page.locator('.Toastify__toast')).toHaveCount(0, { timeout: 12000 })
    await connections.screenshot({ path: testInfo.outputPath('installation-connections-' + width + '.png') })
    await focus.selectOption('')
    await expect(page.locator('.Toastify__toast--error')).toHaveCount(0, { timeout: 10000 })
    await mapCard.scrollIntoViewIfNeeded()
    await mapCard.screenshot({ path: testInfo.outputPath('installation-map-' + width + '.png') })
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
    expect(pageErrors).toEqual([])
  })

  test('technician keeps an unsaved placement draft through browser history at ' + width, async ({ page }, testInfo) => {
    const { submissions } = await setup(page, testInfo, width)
    await page.goto(jobUrl + '?work=devices')
    await page.getByRole('region', { name: 'Zone A', exact: true })
      .getByRole('button', { name: 'Xác nhận vị trí lắp đặt', exact: true }).click()
    await expect(page).toHaveURL(placementUrl(3))
    const placement = page.locator('.installation-field-workspace')
    await placement.getByLabel('Vĩ độ', { exact: true }).fill('10.702')
    await placement.getByLabel('Kinh độ', { exact: true }).fill('106.802')
    await placement.getByRole('button', { name: 'Vị trí hiện tại', exact: true }).click()
    await expect(placement.getByText(/GPS gốc nằm ngoài ranh giới/)).toBeVisible()
    await expect(placement.getByLabel('Kinh độ', { exact: true })).toHaveValue('106.802')
    await placement.getByRole('textbox', { name: 'Ghi chú', exact: true }).fill('Vị trí chưa gửi của cảm biến S-101')
    await page.goBack()
    await expect(page).toHaveURL(jobUrl + '?work=devices')
    await page.goForward()
    await expect(page).toHaveURL(placementUrl(3))
    await expect(placement.getByLabel('Lý do điều chỉnh vị trí')).toHaveCount(0)
    await expect(placement.getByLabel('Điểm AE đề xuất')).toHaveCount(0)
    await expect(placement.getByLabel('Vĩ độ', { exact: true })).toHaveValue('10.702')
    await expect(placement.getByLabel('Kinh độ', { exact: true })).toHaveValue('106.802')
    await expect(placement.getByText('GPS gốc: 10.698000, 106.802000', { exact: true })).toBeVisible()
    await expect(placement.getByRole('textbox', { name: 'Ghi chú', exact: true })).toHaveValue('Vị trí chưa gửi của cảm biến S-101')
    expect(submissions).toEqual([])
    await placement.getByRole('button', { name: 'Hủy', exact: true }).click()
    await expect(page).toHaveURL(jobUrl + '?work=devices')
    await page.getByRole('region', { name: 'Zone A', exact: true })
      .getByRole('button', { name: 'Xác nhận vị trí lắp đặt', exact: true }).click()
    await expect(placement.getByLabel('Vĩ độ', { exact: true })).toHaveValue('')
    await expect(placement.getByRole('textbox', { name: 'Ghi chú', exact: true })).toHaveValue('')
    await expect(placement.getByText(/GPS gốc:/)).toHaveCount(0)
    expect(submissions).toEqual([])
  })
}

for (const screen of ['technician', 'report', 'acceptance']) {
  test('Sensor overview and history for ' + screen, async ({ page }, info) => {
    const actor = screen === 'technician' ? user : { id: 1, fullName: 'Admin thử nghiệm', roles: ['FarmAdministrator'] }
    const { view, pageErrors } = await setup(page, info, 1440, actor)
    // Keep the browser suite offline while exercising Leaflet's real polygon and marker layers.
    await page.route(url => ['services.arcgisonline.com', 'tile.openstreetmap.org'].includes(url.hostname), route =>
      route.fulfill({ contentType: 'image/svg+xml',
        body: '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256"><rect width="256" height="256" fill="#edf2ed"/></svg>' }))
    const errors = []
    page.on('console', msg => { if (msg.type() === 'error') errors.push(msg.text()) })
    const readings = [
      { measurementCode: 'air_temperature', channelCode: 'temp', unit: '°C', value: 26.5, measuredAt: timestamp },
      { measurementCode: 'air_humidity', channelCode: 'hum', unit: '%', value: 64, measuredAt: timestamp },
    ]
    view.devices = []
    view.wiring = []
    view.samplePreviewId = 1
    for (const [i, count] of [2, 1, 5, 10].entries()) {
      const zoneId = i < 2 ? 10 : 11
      const latitude = 10.7015 + i % 2 * 0.0013
      const longitude = i < 2 ? 106.8015 : 106.8055
      const gatewaySerialId = 100 + i
      view.devices.push({ ...rows[3], zoneId, serialId: gatewaySerialId, serial: 'SG-' + gatewaySerialId,
        sensorBoardCode: 'NODEMCU_V2_ESP12E', latitude, longitude, positionConfirmed: true, readings: [], measurements: [] })
      for (let j = 0; j < count; j++) {
        const serialId = 200 + 10 * i + j
        view.devices.push({ ...rows[2], serialId, zoneId, name: 'DHT11', serial: 'PILOT-DHT11-' + serialId,
          positionConfirmed: true, latitude: latitude + (j % 2 ? 0.00043 : -0.00043), longitude: longitude + (1 + Math.floor(j / 2)) * 0.00055,
          measurements: readings.map(r => r.measurementCode), readings, latestReadings: readings.map(r => ({ ...r, simulated: true })) })
        view.wiring.push({ gatewaySerialId, sensorSerialId: serialId, pin: 'GPIO' + (4 + j) })
      }
    }
    const report = { id: 9, revision: 4, status: 'APPROVED', complete: true, createdAt: timestamp, tripId: 1 }
    const round = { id: 8, reportRevision: 4, reportId: 9, outcome: 'Accepted', serialIds: [] }
    await page.route('**/api/**', route => {
      const path = new URL(route.request().url()).pathname
      const data = path === '/api/admin/installation-reports/41/9' ? report
        : path === '/api/installation-jobs/41/field-work/reports/9' ? { ...view, report, trip, images: [], arrivalImages: [] }
        : path === '/api/installation-acceptances/41' ? { ...view, round, history: [{ ...round, id: 10 }, round],
          devices: view.devices.map(d => ({ ...d, latest: [], checkedReadings: d.readings })), installationImages: [], complaintImages: [] }
        : undefined
      return data ? route.fulfill({ json: { success: true, data } }) : route.fallback()
    })
    await page.goto(screen === 'technician' ? jobUrl + '?work=devices' : screen === 'report'
      ? '/app/installation-reports/41/9?view=devices' : '/app/installation-acceptances/41?round=8')
    if (screen === 'acceptance') {
      const history = page.getByRole('region', { name: 'Lịch sử nghiệm thu' })
      await expect(history.getByRole('columnheader')).toHaveCount(3)
      await expect(history.locator('a[href$="?round=8"]')).toBeVisible()
    }
    const card = page.locator('.installation-overview')
    const list = card.locator('.sensor-panel')
    const scope = card.getByLabel('Phạm vi hiển thị')
    await expect(list.locator('summary')).toHaveCount(4, { timeout: 12000 })
    await expect(list.locator('article')).toHaveCount(18)
    await expect(list).toContainText('D2 · GPIO4')
    await expect(list.locator('.sample-label')).toHaveCount(screen === 'technician' ? 18 : 0)
    await expect(card.locator('.boundary-map')).toBeVisible()
    const height = async locator => (await locator.boundingBox()).height
    expect(await height(list)).toBe(await height(card.locator('.boundary-map')))
    await card.locator('.installation-measured-outline').nth(1).dispatchEvent('click')
    await expect(scope).toHaveValue('10')
    await scope.selectOption('11')
    await expect(list.locator('article')).toHaveCount(15)
    await scope.selectOption('10')
    await expect(list.locator('article')).toHaveCount(3)
    await card.screenshot({ animations: 'disabled', path: info.outputPath(screen + '.png') })
    await list.locator('.sensor-focus').first().click()
    await expect(card.locator('.leaflet-popup-content')).toContainText('PILOT-DHT11-200')
    await list.locator('.sensor-history').first().click()
    const dialog = page.getByRole('dialog')
    await expect(dialog).toContainText('1 điểm đo')
    await expect(dialog.locator('.recharts-line-dot')).toHaveCount(1)
    if (screen === 'technician') await dialog.screenshot({ path: info.outputPath('history.png') })
    await dialog.locator('input[type=date]').fill('2026-12-03')
    await dialog.getByRole('button', { name: 'Áp dụng', exact: true }).click()
    await expect(dialog).toContainText('Chưa có lịch sử đo')
    await expect(dialog.locator('.reading-empty')).toHaveCSS('font-size', '18px')
    await expect(dialog.locator('.reading-empty')).toHaveCSS('text-align', 'center')
    await dialog.getByRole('button', { name: 'Tắt bộ lọc' }).click()
    await expect(dialog.locator('input[type=date]')).toHaveValue('2026-12-04')
    await expect(dialog.locator('.recharts-line-dot')).toHaveCount(1)
    await dialog.locator('input[type=time]').first().fill('18:00')
    await dialog.locator('input[type=time]').last().fill('08:00')
    await expect(dialog.getByRole('button', { name: 'Áp dụng', exact: true })).toBeDisabled()
    await dialog.locator('select').selectOption({ index: 1 })
    for (const name of ['Theo tháng', 'Khoảng thời gian']) {
      await dialog.getByText(name, { exact: true }).click()
      await dialog.getByRole('button', { name: 'Áp dụng', exact: true }).click()
      await expect(dialog).toContainText('64 %')
    }
    await page.keyboard.press('Escape')
    const marker = card.getByRole('button', { name: /Thực tế .*PILOT-DHT11-239/ })
    await marker.press('Enter')
    await expect(scope).toHaveValue('11')
    await scope.selectOption('')
    await list.locator('summary').last().click()
    await marker.press('Enter')
    await expect(scope).toHaveValue('')
    await expect(list.locator('article[data-active="true"]')).toBeInViewport()
    expect(await list.evaluate(el => el.scrollTop)).toBeGreaterThan(0)
    for (const width of [768, 390]) {
      await page.setViewportSize({ width, height: 850 })
      await expect.poll(() => card.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)
      await list.locator('.sensor-history').first().click()
      await expect(dialog).toContainText('1 điểm đo')
      expect(await dialog.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)
      await page.keyboard.press('Escape')
      expect((await list.boundingBox()).y).toBeGreaterThan((await card.locator('.boundary-map').boundingBox()).y)
    }
    if (screen === 'technician') {
      view.inventorySample = true
      view.sampleBasis = true
      view.wiring = []
      view.devices = [{ ...rows[2], measurements: ['air_temperature', 'air_humidity', 'lux'], readings: [
        ...readings, { measurementCode: 'lux', name: 'Ánh sáng', value: 120, unit: 'lx', measuredAt: timestamp },
      ] }]
      await page.reload()
      await expect(list).toContainText('120 lx')
      await expect(list).toContainText('Dữ liệu giả lập')
      await expect(list).not.toContainText('GPIO')
      await expect(card.getByRole('button', { name: /^Thực tế ·/ })).toHaveCount(0)
      await list.locator('.sensor-history').click()
      await expect(dialog).toContainText('1 điểm đo')
      await page.keyboard.press('Escape')
      view.samplePreviewId = null
      await page.reload()
      await expect(list).toContainText('Chưa có số đo')
      await list.locator('.sensor-history').click()
      await expect(dialog).toContainText('Chưa có lịch sử đo')
    }
    expect(pageErrors).toEqual([])
    expect(errors).toEqual([])
  })
}

test('Owner request shows the technician and groups long equipment lists', async ({ page }, info) => {
  const { pageErrors } = await setup(page, info, 1440, { id: 2, fullName: 'Chủ trại', roles: ['FarmOwner'] })
  const job = { id: 41, technicianId: 7, technicianName: 'Nguyễn Long', scheduledAt: timestamp,
    status: 'AWAITING_CUSTOMER_ACCEPTANCE', hasCustomerAcceptance: true,
    history: ['ASSIGNED', 'STOCK_ISSUED'].map((action, id) => ({ id, action, technicianId: 7, note: 'Kho nội bộ', createdAt: timestamp })) }
  const request = { id: 2, status: 'APPROVED', farmName: 'An Hoa', customerName: 'Chủ trại', assignment: { id: 41 },
    payment: { amountPaidVnd: 65400, paidAt: timestamp }, zones: zones.map(z => ({ ...z, rentalMonths: 2 })),
    lines: [...Array.from({ length: 15 }, (_, id) => ({ id, quantity: 2, productName: 'Cảm biến độ ẩm ' + id,
      surveyZoneId: 10, installationLocation: 'Zone A' })),
      { id: 16, quantity: 1, productName: 'Gateway-' + 'X'.repeat(85), surveyZoneId: 11 },
      { id: 17, quantity: 1, productName: 'UAV' }] }
  await page.route('**/api/installation-requests/2', route => route.fulfill({ json: { success: true, data: request } }))
  await page.route('**/api/installation-jobs/41', route => route.fulfill({ json: { success: true, data: job } }))
  await page.goto('/app/installation-requests/2?section=history')
  await expect(page.getByRole('cell', { name: 'Nguyễn Long' })).toBeVisible()
  await expect(page.getByText('Chi tiết yêu cầu #2')).toHaveCount(0)
  await expect(page.locator('.installation-request-back')).toHaveAttribute('href', '/app/installation-requests')
  await expect(page.locator('.installation-request-back svg')).toHaveCount(0)
  await expect(page.locator('.installation-request-back')).toHaveCSS('text-decoration-line', 'underline')
  await expect(page.getByText('Kho nội bộ')).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Xem kết quả lắp đặt' })).toHaveAttribute('href', jobUrl + '/acceptance')
  await page.getByRole('tab', { name: 'Hồ sơ và thiết bị' }).click()
  const card = page.locator('.request-equipment')
  await expect(card.getByText('30 thiết bị')).toBeVisible()
  await expect(card.getByText('UAV')).toBeVisible()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 850 })
    const summary = page.locator('.installation-request-summary')
    await expect(summary.locator('.app-ui-card-header a')).toHaveText('Xem kết quả lắp đặt')
    await expect(summary.locator('[data-tone="warning"]')).toHaveText('Chờ khách hàng nghiệm thu')
    await summary.screenshot({ animations: 'disabled', path: info.outputPath('summary-' + width + '.png') })
    await expect.poll(() => card.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await card.screenshot({ path: info.outputPath('equipment-' + width + '.png') })
    const shared = card.locator('.installation-request-zone').last()
    await shared.scrollIntoViewIfNeeded()
    await expect(shared.getByText('UAV')).toBeInViewport()
    await shared.screenshot({ path: info.outputPath('shared-' + width + '.png') })
  }
  await card.getByText('Xem thêm 6 dòng').click()
  await card.getByText('Xem thêm 3 dòng').click()
  await expect(card.locator('li')).toHaveCount(17)
  await card.getByText('Thu gọn').click()
  await expect(card.locator('li')).toHaveCount(8)
  job.acceptanceDeadlineAt = timestamp
  job.farmName = request.farmName
  await page.goto(jobUrl)
  const handover = page.locator('.owner-handover')
  await expect(handover.getByRole('link', { name: 'Xem kết quả lắp đặt' })).toHaveAttribute('href', jobUrl + '/acceptance')
  for (const width of [390, 768, 1440]) {
    await page.setViewportSize({ width, height: 850 })
    await expect.poll(() => handover.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await page.locator('.owner-installation').screenshot({ animations: 'disabled', path: info.outputPath('handover-' + width + '.png') })
  }
  expect(pageErrors).toEqual([])
})

test('Owner acceptance shows readings and recenters the farm', async ({ page }, info) => {
  const { view, pageErrors } = await setup(page, info, 1440, { id: 2, fullName: 'Chủ trại', roles: ['FarmOwner'] })
  await page.route('**/api/farms?*', route => route.fulfill({ json: { success: true, data: [], pagination: { totalPages: 1 } } }))
  await page.route(url => ['services.arcgisonline.com', 'tile.openstreetmap.org'].includes(url.hostname),
    route => route.fulfill({ contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256"/>' }))
  const round = { id: 8, reportRevision: 1, reportId: 9, outcome: 'Open', serialIds: [] }
  const data = { ...view, round, history: [round], farmName: 'Farm A', sampleBasis: true, canDecide: true,
    address: 'https://maps.app.goo.gl/example', customerName: 'Chủ trại', requestId: 2, completedAt: timestamp, reviewedAt: timestamp,
    canAcceptSample: true, testPassed: 1, testTotal: 1, requirements: rows.map(d => ({ ...d, quantity: 1 })),
    installationImages: [], complaintImages: [], devices: rows.map(d => ({ ...d, latest: [], passed: true,
      measurements: d.serialId === 3 ? ['air_humidity', 'air_temperature'] : [],
      checkedReadings: d.serialId === 3 ? [
        { measurementCode: 'air_humidity', unit: '%', value: 64, measuredAt: timestamp },
        { measurementCode: 'air_temperature', unit: '°C', value: 26.5, measuredAt: timestamp },
      ] : [] })) }
  await page.route('**/api/installation-acceptances/41*', route => route.fulfill({ json: { success: true, data } }))
  await page.goto(jobUrl + '/acceptance')
  await expect(page.getByRole('link', { name: 'Mở Google Maps' })).toHaveAttribute('href', data.address)
  await expect(page.getByText('Lịch sử nghiệm thu')).toHaveCount(0)
  const nav = page.getByRole('navigation', { name: 'Điều hướng chính' })
  await expect(nav.locator('summary')).toHaveCount(3)
  await expect(nav.getByRole('link', { name: 'Tiến độ và nghiệm thu' })).toHaveAttribute('aria-current', 'page')
  await expect(nav.locator('a[href="/app/sensors"], a[href="/app/devices"], a[href="/app/missions"]')).toHaveCount(0)
  await expect(nav.getByRole('link', { name: 'Dữ liệu cảm biến' })).toBeVisible()
  await nav.screenshot({ path: info.outputPath('owner-menu.png') })
  const search = page.getByPlaceholder('Tìm trong menu')
  await search.focus()
  await expect(search).toHaveCSS('outline-style', 'none')
  await page.locator('.app-nav-search').screenshot({ path: info.outputPath('search-focus.png') })
  await expect(page.getByText('26,5 °C')).toBeVisible()
  await expect(page.getByText('64 %')).toBeVisible()
  await expect(page.getByText('Thiết bị không đo trực tiếp.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Sao chép Số sê-ri S-101' })).toBeVisible()
  await page.locator('.leaflet-control-zoom-out').click()
  await page.getByRole('button', { name: 'Về nông trại' }).click()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 850 })
    const list = page.locator('.acceptance-devices').first()
    await expect.poll(() => list.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await list.screenshot({ path: info.outputPath('owner-' + width + '.png') })
    const header = page.getByRole('region', { name: 'Kết quả lắp đặt' }).locator('.app-ui-card-header')
    await expect(header.getByText('Chờ nghiệm thu')).toBeVisible()
    await header.screenshot({ path: info.outputPath('result-heading-' + width + '.png') })
    await page.locator('.acceptance-meta').screenshot({ path: info.outputPath('meta-' + width + '.png') })
    await page.getByRole('button', { name: 'Xác nhận nghiệm thu' }).click()
    const dialog = page.getByRole('dialog', { name: 'Xác nhận nghiệm thu lắp đặt' })
    await expect(dialog).toBeVisible()
    await expect(dialog).not.toContainText('Thanh toán bằng tiền thật.')
    const confirm = dialog.getByRole('button', { name: 'Xác nhận nghiệm thu' })
    await expect(confirm).toBeDisabled()
    await dialog.screenshot({ animations: 'disabled', path: info.outputPath('confirm-' + width + '.png') })
    await dialog.getByRole('checkbox').check()
    await expect(confirm).toBeEnabled()
    await dialog.getByRole('button', { name: 'Hủy' }).click()
    await page.getByRole('button', { name: /Tài khoản Chủ trại/ }).click()
    await expect(page.getByRole('link', { name: 'Đổi mật khẩu' })).toBeInViewport()
    await expect(page.getByRole('button', { name: 'Đăng xuất' })).toBeInViewport()
    await page.keyboard.press('Escape')
  }
  await page.locator('.app-account-button').click()
  await page.getByRole('link', { name: 'Đổi mật khẩu' }).click()
  await expect(page.getByPlaceholder('Nhập mật khẩu hiện tại')).toBeVisible()
  await page.goBack()
  await page.route('**/api/auth/logout', route => route.fulfill({ json: { success: true } }))
  await page.locator('.app-account-button').click()
  await page.getByRole('button', { name: 'Đăng xuất' }).click()
  await expect(page).toHaveURL(/\/dang-nhap/)
  expect(pageErrors).toEqual([])
})

test('Admin compares report wiring and archived readings without expanding rows', async ({ page }, info) => {
  const { view, pageErrors } = await setup(page, info, 1440, { id: 1, fullName: 'Admin', roles: ['FarmAdministrator'] })
  await page.route('**/api/farms?*', route => route.fulfill({ json: { success: true, data: [], pagination: { totalPages: 1 } } }))
  const report = { id: 9, revision: 1, status: 'PENDING', complete: true, createdAt: timestamp, tripId: 1, technicianId: 8 }
  const gateway = { ...rows[3], sensorBoardCode: 'NODEMCU_V2_ESP12E', serial: 'PILOT-SENSOR-GW-01-123-0001' }
  const sensor = { ...rows[2], setupId: 8, zoneId: 11, serial: 'PILOT-DHT11-01-123-0002', name: 'Cảm biến DHT11 – nhiệt độ và độ ẩm' }
  const snapshot = { zones: [zones[1]], configurations: [{ id: 1, version: 4,
    configuration: { zoneId: 11, sensorGatewaySerial: gateway.serial, sensors: [sensor] } }],
    channels: [{ id: 1, serialId: 3, deviceName: sensor.name, unit: '%' }, { id: 2, serialId: 3, unit: '°C' }] }
  const tests = [2, 1].map(id => ({ id, number: id, state: 'Simulated', snapshot, preparedAt: timestamp,
    results: [{ target: { ...sensor, measurements: [{ channelId: 1, measurementCode: 'air_humidity' }, { channelId: 2, measurementCode: 'air_temperature' }] },
      status: 'Passed', observations: [{ channelId: 1, value: 62 + id, measuredAt: timestamp }, { channelId: 2, value: 26.5, measuredAt: timestamp }] }] }))
  view.reports = [report]
  view.canReview = true
  view.status = 'REPORT_SUBMITTED'
  const reviews = []
  await page.route('**/field-work/reports/review', route => {
    reviews.push(route.request().postDataJSON())
    return route.fulfill({ status: 204 })
  })
  await page.route('**/api/admin/installation-reports/41/9', route => route.fulfill({ json: { success: true, data: { ...report, technicianName: 'Nguyễn Văn An' } } }))
  await page.route('**/field-work/reports/9', route => route.fulfill({ json: { success: true, data: {
    ...view, report, trip, farmName: 'Farm A', images: [], arrivalImages: [], tests, basisTestId: 2,
    devices: [sensor, gateway], wiring: [{ sensorSerialId: 3, gatewaySerialId: 4, pin: 'GPIO4' }],
  } } }))
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 900 })
    await page.goto('/app/installation-reports/41/9?view=reports')
    await expect(page.getByText('D2 · GPIO4')).toBeVisible()
    const card = page.locator('.admin-installation-report')
    await expect(card.getByText('Nguyễn Văn An')).toBeVisible()
    await expect(card).not.toContainText('KTV #8')
    await expect(card.getByText('Lịch sử phiên bản')).toBeVisible()
    await expect(page.getByText(/Không thể hoàn tất yêu cầu/)).toHaveCount(0)
    await page.screenshot({ path: info.outputPath('report-card-' + width + '.png') })
    await expect(page.getByRole('button', { name: 'Duyệt kỹ thuật' })).toBeEnabled()
    await page.locator('.field-report').screenshot({ path: info.outputPath('wiring-' + width + '.png') })
    await page.getByRole('button', { name: 'Yêu cầu chỉnh sửa' }).click()
    await expect(page.getByRole('button', { name: 'Xác nhận', exact: true })).toBeDisabled()
    await page.getByLabel('Lý do yêu cầu chỉnh sửa').fill('Kiểm tra ảnh')
    await page.getByRole('button', { name: 'Hủy', exact: true }).click()
    await page.getByRole('button', { name: 'Kết quả kiểm thử' }).click()
    await expect(page.getByText('64 %')).toBeVisible()
    await page.locator('.report-tests').screenshot({ path: info.outputPath('tests-' + width + '.png') })
    await page.getByRole('button', { name: 'Lần 1', exact: true }).click()
    await expect(page.getByText('63 %')).toBeVisible()
    await expect(page.getByText('64 %')).toHaveCount(0)
    await page.getByRole('navigation', { name: 'Nội dung báo cáo' }).getByText('Báo cáo', { exact: true }).click()
    await page.getByRole('button', { name: 'Duyệt kỹ thuật' }).click()
    await expect(page.getByText('Đã duyệt báo cáo.', { exact: true })).toBeVisible()
    expect(reviews.at(-1)).toMatchObject({ reportId: 9, accept: true, reason: '' })
  }
  expect(reviews).toHaveLength(3)
  expect(pageErrors).toEqual([])
})

test('Admin notifications open the matching report and gateway alert', async ({ page }, info) => {
  const { view, pageErrors } = await setup(page, info, 1440, { id: 1, fullName: 'Admin', roles: ['FarmAdministrator'] })
  const report = { id: 9, revision: 1, status: 'PENDING', complete: true, createdAt: timestamp, tripId: 1 }
  view.reports = [{ ...report, id: 10, createdAt: '2026-12-06T08:00:00Z' }, report]
  const items = [
    { id: 1, subject: 'Có báo cáo lắp đặt cần xử lý', message: 'Nhiệm vụ #41 sử dụng dữ liệu mẫu.', createdAt: timestamp, status: 'READ' },
    { id: 2, subject: 'GATEWAY_OFFLINE', message: 'Mất kết nối tại trại', alertId: 3, createdAt: timestamp, status: 'READ' },
  ]
  await page.route('**/api/**', route => {
    const path = new URL(route.request().url()).pathname
    const data = path === '/api/notifications' ? { items, unreadCount: 0 }
      : path === '/api/admin/installation-reports/41/9' ? report
      : path === '/api/installation-jobs/41/field-work/reports/9' ? { ...view, report, trip, images: [], arrivalImages: [] }
      : path === '/api/alerts/3' ? { id: 3, alertType: 'GATEWAY_OFFLINE', gatewayId: 7, severity: 'WARNING', status: 'OPEN', openedAt: timestamp, history: [] }
      : null
    return data ? route.fulfill({ json: { success: true, data } }) : route.fallback()
  })
  await page.goto('/app/installation-reports')
  await page.getByRole('button', { name: /^Thông báo/ }).first().click()
  await page.getByRole('link', { name: /Có báo cáo lắp đặt cần xử lý/ }).click()
  await expect(page).toHaveURL(/installation-reports\/41\/9$/)
  await page.screenshot({ path: info.outputPath('notice-report.png') })
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/app/notifications')
  await page.getByRole('link', { name: /Mất kết nối tại trại/ }).click()
  await expect(page.getByRole('dialog')).toContainText('Bộ thu dữ liệu #7')
  await page.screenshot({ path: info.outputPath('notice-alert.png') })
  expect(pageErrors).toEqual([])
})

test('Installation test history separates sample readings from flight results', async ({ page }, info) => {
  const { view, pageErrors } = await setup(page, info, 1440)
  view.samplePreviewId = 2
  const snapshot = { farmName: 'Farm A', zones: [], channels: [], configurations: [] }
  const sample = { state: 'Simulated', preparedAt: timestamp, snapshot: { ...snapshot, sampleDevices: [] },
    results: [1, 2, 3].map(() => ({ status: 'Passed' })) }
  await page.route('**/field-work/tests', route => route.fulfill({ json: { success: true, data: [
    { ...sample, id: 2, number: 2 }, { ...sample, id: 1, number: 1 },
    { id: 3, number: 0, state: 'SyncFailed', preparedAt: timestamp, snapshot, retriesUsed: 3 },
  ] } }))
  await page.goto(jobUrl + '?work=tests')
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 844 })
    await page.getByRole('button', { name: 'Xem lịch sử kiểm thử' }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByText('Mới nhất')).toHaveCount(1)
    await expect(dialog.getByText('3/3 lượt đồng bộ lại')).toBeVisible()
    await expect(dialog.getByText('3/3 cảm biến có dữ liệu mẫu')).toHaveCount(2)
    expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await dialog.screenshot({ path: info.outputPath('history-' + width + '.png') })
    await dialog.getByRole('button', { name: /Lần 1/ }).click()
    await expect(page.getByText(/Đang xem lịch sử/).first()).toBeVisible()
    await page.getByRole('button', { name: 'Về lần mới nhất' }).click()
  }
  expect(pageErrors).toEqual([])
})

test('Technician starts the return trip while a submitted report awaits review', async ({ page }, info) => {
  const { view, pageErrors } = await setup(page, info, 1440)
  view.status = 'REPORT_SUBMITTED'
  view.trips = [{ ...trip, installationCompletedAt: timestamp }]
  view.reports = [{ id: 9, revision: 4, tripId: trip.id, createdAt: timestamp, complete: true, status: 'PENDING' }]
  await page.route('**/api/installation-jobs/41', route => route.fulfill({ json: { success: true, data: {
    id: 41, status: view.status, technicianId: user.id, history: [], lines: [], trip: view.trips[0],
    farmName: 'Farm A', acceptanceDeadlineAt: timestamp, scheduledAt: timestamp, scheduledEndAt: timestamp,
  } } }))
  await page.goto(jobUrl)
  await expect(page.getByRole('button', { name: 'Bắt đầu quay về' }).first()).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem báo cáo' }).first()).toBeVisible()
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 844 })
    await page.getByRole('button', { name: 'Xem báo cáo' }).first().click({ trial: true })
    await page.locator('.report-versions').screenshot({ animations: 'disabled', path: info.outputPath('versions-' + width + '.png') })
  }
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.screenshot({ path: info.outputPath('submitted.png') })
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 844 })
    await page.getByRole('button', { name: 'Bắt đầu quay về' }).first().click()
    const dialog = page.getByRole('dialog')
    await expect(dialog).toContainText('rời Farm A')
    await expect(dialog).toContainText('Xác nhận đã về trụ sở')
    await expect(dialog.getByRole('button', { name: 'Xác nhận quay về' })).toBeInViewport()
    expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await dialog.screenshot({ path: info.outputPath('return-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Hủy' }).click()
    await expect(dialog).toBeHidden()
  }
  view.trips[0].returnStartedAt = timestamp
  await page.reload()
  await page.getByRole('button', { name: 'Xác nhận đã về trụ sở' }).first().click()
  await expect(page.getByRole('dialog')).toContainText('Chuyến này không có thiết bị cần đối soát.')
  view.stockRetainedAtFarm = 7
  view.stockReturns = [
    { serialId: 10, name: 'Cảm biến DHT11 – nhiệt độ và độ ẩm', serial: 'PILOT-DHT11-01-123-0003', condition: 'good' },
    { serialId: 11, name: 'Sensor Gateway – NodeMCU ESP8266 ESP-12E', serial: 'PILOT-SENSOR-GW-01-123-0002', condition: 'good', requiresMissingReason: true },
  ]
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 760 })
    await page.reload()
    await page.getByRole('button', { name: 'Xác nhận đã về trụ sở' }).first().click()
    const dialog = page.getByRole('dialog')
    const submit = dialog.getByRole('button', { name: 'Xác nhận về và hoàn trả' })
    await expect(submit).toBeDisabled()
    await expect(submit).toBeInViewport()
    await dialog.getByRole('button', { name: 'Đánh dấu 2 thiết bị còn tốt' }).click()
    await expect(submit).toBeEnabled()
    await dialog.getByRole('radio', { name: 'Bị hỏng' }).first().check()
    await expect(submit).toBeDisabled()
    await dialog.getByLabel('Nguyên nhân hỏng').fill('Hỏng đầu nối')
    await dialog.getByRole('radio', { name: 'Chưa thu hồi' }).last().check()
    await expect(submit).toBeDisabled()
    await dialog.getByLabel('Lý do chưa thu hồi hoặc thất lạc').fill('Đang tìm thiết bị')
    await expect(submit).toBeEnabled()
    await dialog.getByRole('radio', { name: 'Còn tốt' }).last().check()
    await expect(submit).toBeInViewport()
    expect(await dialog.locator('.stock-return__body').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await dialog.screenshot({ path: info.outputPath('stock-' + width + '.png') })
  }
  expect(pageErrors).toEqual([])
})

for (const width of [390, 768, 1440]) {
  test('Installation report uses the shared evidence picker at ' + width, async ({ page }, info) => {
    const { view, pageErrors } = await setup(page, info, width)
    view.canComplete = true
    await page.goto(jobUrl + '?work=reports')
    await page.getByRole('button', { name: 'Lập báo cáo hoàn thành' }).click()
    const dialog = page.getByRole('dialog', { name: 'Báo cáo lắp đặt' })
    const submit = dialog.getByRole('button', { name: 'Gửi báo cáo' })
    await expect(submit).toBeDisabled()
    await expect(dialog).toContainText('Cần ít nhất 1 ảnh minh chứng để gửi báo cáo.')
    await expect(dialog).not.toContainText('xác nhận đến nơi')
    const input = dialog.getByLabel('Chọn ảnh minh chứng')
    await input.setInputFiles({ name: 'invalid.txt', mimeType: 'text/plain', buffer: Buffer.from('text') })
    await expect(dialog.getByRole('alert')).toBeVisible()
    await expect(submit).toBeDisabled()
    const photo = { name: 'installation.png', mimeType: 'image/png', buffer: await dialog.locator('header').first().screenshot() }
    await input.setInputFiles(photo)
    await expect(submit).toBeEnabled()
    await dialog.getByLabel('Thay ảnh').setInputFiles({ ...photo, name: 'replacement.png' })
    await expect(dialog.getByText('replacement.png')).toBeVisible()
    await dialog.getByRole('button', { name: 'Xóa', exact: true }).click()
    await expect(submit).toBeDisabled()
    await expect(dialog.locator('.evidence-upload__count')).toContainText('0 / 5')
    expect(await dialog.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)
    await dialog.screenshot({ path: info.outputPath('report-picker-' + width + '.png') })
    expect(pageErrors).toEqual([])
  })
}

test('Technician reads previous trip reports without changing the current trip', async ({ page }, info) => {
  const { view, pageErrors } = await setup(page, info, 1440)
  const previous = { ...trip, installationCompletedAt: timestamp, returnedAt: timestamp }
  const current = { ...trip, id: 2, number: 2 }
  const first = { id: 9, revision: 1, tripId: 1, createdAt: timestamp, complete: false, status: 'APPROVED', notes: 'Còn thiếu cảm biến' }
  view.trips = [previous, current]
  view.canComplete = true
  view.reports = [first]
  await page.route('**/field-work/reports/9', route => route.fulfill({ json: { success: true, data: {
    ...view, report: first, trip: previous, images: [], arrivalImages: [], tests: [],
  } } }))
  await page.goto(jobUrl + '?work=reports')
  await expect(page.getByText('Chuyến 2 · Tiếp tục lắp đặt')).toBeVisible()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 900 })
    const list = page.getByRole('list', { name: 'Lịch sử báo cáo' })
    await expect(list).toContainText('Chuyến 1')
    await expect(list).toContainText('Chưa hoàn thành')
    await list.screenshot({ path: info.outputPath('report-history-' + width + '.png') })
    await list.getByRole('button', { name: 'Xem báo cáo' }).click()
    const dialog = page.getByRole('dialog', { name: 'Báo cáo lắp đặt' })
    await expect(dialog).toContainText('Phiên bản 1 · Chuyến 1')
    await expect(dialog).toContainText('Còn thiếu cảm biến')
    expect(await dialog.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)
    await dialog.screenshot({ path: info.outputPath('report-detail-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Kết quả kiểm thử' }).click()
    await expect(dialog).toContainText('Phiên bản báo cáo này chưa có dữ liệu')
    await expect(dialog).not.toContainText('Còn thiếu cảm biến')
    await dialog.getByRole('button', { name: 'Đóng', exact: true }).click()
    await expect(page.getByRole('button', { name: 'Lập báo cáo hoàn thành' })).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  }
  expect(pageErrors).toEqual([])
})
