import { expect, test } from '@playwright/test'

for (const width of [390, 1440]) {
  test('FarmOwner reads shared equipment and pending installation at ' + width, async ({ page }, testInfo) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 2, fullName: 'Chủ vườn thử nghiệm', email: 'owner@example.test', roles: ['FarmOwner'] }
    await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    const device = (productName, sku, monthlyRentVnd) => ({ snapshot: { productName, sku, quantity: 1, monthlyRentVnd } })
    const row = { id: 42, requestId: 8, rentalVnd: 252000, cropFlexVnd: 3600, depositVnd: 75600, balanceVnd: 176400,
      status: 'WAITING_INSTALLATION', document: { version: 1, acceptedAt: '2026-12-04T10:00:00Z' },
      snapshot: { farmName: 'Vườn Thanh Bình', customerName: user.fullName, address: 'Đồng Tháp', surveyZones: [],
        farmEquipment: { rentalMonths: 6, rentalTotalVnd: 144000,
          devices: [device('UAV khảo sát', 'UAV-1', 12000), device('Bộ thu UAV', 'GW-1', 12000)] },
        zones: [{ surveyZoneId: 1, name: 'Zone Bắc', rentalMonths: 3, rentalTotalVnd: 36000, devices: [device('Cảm biến đất', 'S-1', 12000)] },
          { surveyZoneId: 2, name: 'Zone Nam', rentalMonths: 6, rentalTotalVnd: 72000, devices: [device('Cảm biến đất', 'S-1', 12000)] }] } }
    await page.route(/^https?:\/\/[^/]+\/api\//, route => {
      const url = new URL(route.request().url())
      const data = url.pathname === '/api/auth/me' ? user : url.pathname === '/api/electronic-rentals/42' ? row : []
      return route.fulfill({ json: { success: true, data,
        pagination: url.searchParams.has('page') ? { page: 1, totalPages: 1, totalItems: 0, pageSize: 20 } : undefined } })
    })
    await page.goto('/app/rental-contracts/electronic/42')
    const equipment = page.getByRole('region', { name: 'Danh sách thiết bị' })
    const shared = equipment.locator('details').filter({ has: page.getByText('Thiết bị dùng chung cấp nông trại', { exact: true }) })
    const title = shared.locator('summary')
    await title.click()
    await expect(shared.getByText('Bộ thu UAV', { exact: true })).toBeVisible()
    await expect(equipment.getByText('Bộ thu UAV', { exact: true })).toHaveCount(1)
    await expect(page.getByText('Đã xác nhận hợp đồng · Đang chờ phân công kỹ thuật viên')).toBeVisible()
    const south = equipment.locator('details').filter({ has: page.getByText('Zone Nam', { exact: true }) })
    await south.locator('summary').click()
    await expect(south.getByText('Cảm biến đất', { exact: true })).toBeVisible()
    await title.scrollIntoViewIfNeeded()
    await page.screenshot({ path: testInfo.outputPath('farm-owner-' + width + '.png') })
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}

for (const width of [390, 1440]) {
  test('Admin reviews a multi-Zone report at ' + width, async ({ page }, testInfo) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 1, fullName: 'Admin thử nghiệm', email: 'admin@example.test', roles: ['FarmAdministrator'] }
    await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    const polygon = (west, east) => ({ type: 'Polygon', coordinates: [[[west, 10.1], [east, 10.1], [east, 10.11], [west, 10.11], [west, 10.1]]] })
    const content = { farmName: 'Vườn Thanh Bình', address: 'Đồng Tháp', declaredArea: 150, areaUnit: 'ha',
      boundary: polygon(105.1, 105.12), surveyChannel: 'ONLINE', requestedInstallationAt: '2031-01-01T00:00:00Z', images: [],
      zones: [{ key: 'north', name: 'Zone Bắc', crop: 'Xoài', boundary: polygon(105.1, 105.11), rentalMonths: 3, deviceRecommendations: [] },
        { key: 'south', name: 'Zone Nam', crop: 'Cam', boundary: polygon(105.11, 105.12), rentalMonths: 8,
          deviceRecommendations: [{ publicContentId: 7, quantity: 1, sku: 'GW', deploymentRole: 'SENSOR_GATEWAY', monthlyRentVnd: 12000 }] }],
      devicePoints: [{ key: 'device-1', zoneKey: 'south', publicContentId: 7, latitude: 10.105, longitude: 105.115 }],
      farmDevices: {
        devices: [
          { publicContentId: 21, productName: 'UAV khảo sát', quantity: 1, monthlyRentVnd: 150000, deploymentRole: 'UAV' },
          { publicContentId: 22, productName: 'Bộ thu UAV', quantity: 1, monthlyRentVnd: 50000, deploymentRole: 'UAV_GATEWAY' },
        ],
        landingPoints: [{ key: 'launch', publicContentId: 21, latitude: 10.105, longitude: 105.104 }],
        gatewayMounts: [{ publicContentId: 22, uavLandingPointKey: 'launch' }],
        pricing: { rentalMonths: 8, rentalTotalVnd: 1600000 },
      } }
    const latest = { id: 77, revision: 2, status: 'Pending', version: 2 }
    const old = { id: 76, revision: 1, status: 'Returned', reviewNote: 'Bổ sung vị trí thiết bị' }
    const focusIds = []
    const writes = []
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const url = new URL(route.request().url())
      const path = url.pathname
      if (route.request().method() !== 'GET') {
        writes.push({ path, method: route.request().method() })
        return route.abort()
      }
      let data = []
      if (path === '/api/auth/me') data = user
      if (path === '/api/consultations/42') data = { id: 42, customerName: 'Minh An', farmLocation: 'Đồng Tháp', status: 'IN_PROGRESS', history: [] }
      if (path === '/api/consultations/42/online-report') {
        const focus = url.searchParams.get('focusReportId')
        focusIds.push(focus)
        data = [{ ...latest, content, history: [latest, old] }]
        if (focus === '76') data.push({ ...old, content: { ...content, address: 'Địa chỉ trước' }, history: [latest, old] })
      }
      const pagination = path === '/api/notifications' || url.searchParams.has('page')
        ? { page: 1, totalPages: 1, totalItems: 0, pageSize: 20 } : undefined
      return route.fulfill({ json: { success: true, data, pagination } })
    })
    await page.goto('/app/consultations/42/survey/77')
    await expect(page.getByRole('heading', { name: 'Thông tin trang trại', exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Thông tin khu vực', exact: true }).click()
    await page.getByRole('button', { name: 'Zone Nam', exact: true }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Đóng hộp thoại' }).click()
    await expect(page.locator('summary').filter({ hasText: 'Tọa độ · Zone Nam' })).toBeVisible()
    await expect(page.locator('summary').filter({ hasText: 'Tọa độ · Zone Bắc' })).toHaveCount(0)
    await page.getByRole('button', { name: 'Phương án thuê', exact: true }).click()
    await expect(page.getByRole('table', { name: 'Phương án thuê theo khu vực' })).toBeVisible()
    const farmList = page.getByRole('list', { name: 'Thiết bị dùng chung cấp nông trại', exact: true })
    await expect(farmList.getByRole('listitem')).toHaveCount(2)
    await expect(farmList.getByText('Bộ thu UAV', { exact: true })).toHaveCount(1)
    await expect(farmList.getByRole('listitem').filter({ hasText: 'UAV khảo sát' })).toContainText('Số lượng 1 · 150.000 ₫/tháng mỗi thiết bị')
    await expect(farmList.getByRole('listitem').filter({ hasText: 'Bộ thu UAV' })).toContainText('Số lượng 1 · 50.000 ₫/tháng mỗi thiết bị')
    await expect(farmList.locator('..').getByText('Thời hạn thuê: 8 tháng · Thành tiền: 1.600.000 ₫', { exact: true })).toBeVisible()
    await farmList.scrollIntoViewIfNeeded()
    await page.screenshot({ path: testInfo.outputPath('farm-assets-' + width + '.png') })
    await page.getByRole('button', { name: 'Thông tin khu vực', exact: true }).click()
    await expect(page.locator('summary').filter({ hasText: 'Tọa độ · Zone Nam' })).toBeVisible()
    await expect(page.locator('summary').filter({ hasText: 'Tọa độ · Zone Bắc' })).toHaveCount(0)
    await page.screenshot({ path: testInfo.outputPath('zone-' + width + '.png') })
    await page.getByRole('button', { name: 'Lịch sử báo cáo', exact: true }).click()
    await expect(page.getByText('Bổ sung vị trí thiết bị')).toBeVisible()
    expect(focusIds).not.toContain('76')
    const historyResponse = page.waitForResponse(response => {
      const url = new URL(response.url())
      return url.pathname === '/api/consultations/42/online-report' && url.searchParams.get('focusReportId') === '76'
    })
    await page.getByText('So sánh nội dung với phiên bản 1').click()
    const history = await (await historyResponse).json()
    const historicalFarm = history.data.find(record => record.id === 76).content.farmDevices
    // Legacy farm positions remain in historical responses; reviewing must not rewrite them.
    expect(historicalFarm.landingPoints).toEqual([{ key: 'launch', publicContentId: 21, latitude: 10.105, longitude: 105.104 }])
    expect(historicalFarm.gatewayMounts).toEqual([{ publicContentId: 22, uavLandingPointKey: 'launch' }])
    await expect(page.locator('details').getByText('Địa chỉ', { exact: true })).toBeVisible()
    await page.getByRole('link', { name: 'Phiên bản 1', exact: true }).click()
    await expect(page).toHaveURL(/\/42\/survey\/76$/)
    await expect.poll(() => focusIds).toContain('76')
    expect(focusIds).toContain('77')
    expect(focusIds).not.toContain(null)
    expect(writes).toEqual([])
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}
