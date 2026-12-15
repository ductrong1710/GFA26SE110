import { expect, test } from '@playwright/test'

const image = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=', 'base64')
const driver = { code: 'DHT11', label: 'DHT11', signal: 'DIGITAL', measurements: ['air_temperature', 'air_humidity'] }

for (const width of [1440, 768, 390]) {
  test('Three-sheet preview keeps firmware binding and the selected workbook after import failure at ' + width, async ({ page }, info) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 1, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
    await page.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    let posts = 0
    let failed = false
    const preview = {
      categories: [{ row: 2, code: 'SENSOR', name: 'Sensors', exists: false }],
      products: [{ row: 2, sku: 'TEST-SKU', categoryCode: 'SENSOR', title: 'Test sensor', deploymentRole: 'SENSOR',
        driverCode: driver.code, measurements: driver.measurements, exists: false }],
      serials: [{ row: 2, receiptCode: 'RECEIPT-TEST', importDate: '2026-12-01', sku: 'TEST-SKU', batchCode: 'LOT', quantity: 1, unitVnd: '10000', totalVnd: '10000' }],
      issues: [], validDevices: 1, totalDevices: 1, totalPurchaseVnd: '10000',
    }
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const request = route.request()
      const path = new URL(request.url()).pathname
      const ok = data => route.fulfill({ json: { success: true, data } })
      if (request.method() === 'POST') posts++
      if (path === '/api/auth/me') return ok(user)
      expect(path).not.toBe('/api/admin/sensor-drivers')
      if (path.endsWith('/excel/preview')) return ok(preview)
      if (path.endsWith('/excel')) {
        expect(request.postData()).toContain('firmware-workbook.xlsx')
        if (!failed) {
          failed = true
          return route.fulfill({ status: 409, json: { success: false, message: 'Tệp nhập kho đã thay đổi. Vui lòng kiểm tra và nhập lại.' } })
        }
        return ok({ alreadyImported: false, receipts: [{ id: 1, code: 'RECEIPT-TEST', quantity: 1 }] })
      }
      return ok([])
    })
    await page.goto('/app/inventory')
    await page.getByRole('button', { name: 'Nhập kho', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Nhập kho', exact: true })
    await expect(dialog.getByLabel('Trình điều khiển IoT tương thích')).toHaveCount(0)
    expect(posts).toBe(0)
    await dialog.getByLabel('Tệp Excel').setInputFiles({ name: 'firmware-workbook.xlsx', mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', buffer: Buffer.from('mock workbook; API parser is tested in Backend integration tests') })
    await dialog.getByRole('button', { name: 'Kiểm tra dữ liệu', exact: true }).click()
    await dialog.getByRole('tab', { name: 'San_Pham', exact: true }).click()
    await expect(dialog.getByRole('columnheader', { name: 'Loại cảm biến', exact: true })).toBeVisible()
    await expect(dialog.getByRole('cell', { name: 'DHT11', exact: true })).toBeVisible()
    await dialog.screenshot({ path: info.outputPath('workbook-binding-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho', exact: true }).click()
    await expect(dialog.getByText('Tệp nhập kho đã thay đổi. Vui lòng kiểm tra và nhập lại.', { exact: true })).toBeVisible()
    await expect(dialog.getByLabel('Tệp Excel')).toHaveValue(/firmware-workbook.xlsx$/)
    await expect(dialog.getByRole('cell', { name: 'DHT11', exact: true })).toBeVisible()
    await dialog.screenshot({ path: info.outputPath('workbook-retry-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho', exact: true }).click()
    await expect(dialog.getByText('Đã nhập kho thành công.', { exact: true })).toBeVisible()
    await dialog.getByRole('button', { name: 'Hoàn tất', exact: true }).click()
    await expect(dialog).toHaveCount(0)
    expect(posts).toBe(3)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })

  test('Admin selects SKU firmware, retries safely and inherits it for serials at ' + width, async ({ page }, info) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 1, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
    await page.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    let products = []
    let catalogState = 'error'
    let importFails = true
    const attempts = []
    let skuUpdate
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const request = route.request()
      const url = new URL(request.url())
      const path = url.pathname
      const ok = data => route.fulfill({ json: { success: true, data } })
      if (path === '/api/auth/me') return ok(user)
      expect(path).not.toBe('/api/admin/sensor-drivers')
      if (path === '/api/installations/hardware-catalog') {
        if (catalogState === 'error') return route.fulfill({ status: 503, json: { success: false, message: 'Catalog unavailable' } })
        return ok({ drivers: catalogState === 'empty' ? [] : [driver], boards: [] })
      }
      if (path === '/api/admin/inventory/imports/1') return ok({ id: 1, quantity: 1, devices: [{ id: 1, deviceCode: 'TEST-SKU-' + attempts.at(-1).entries[0].batchCode + '-0001' }] })
      if (path === '/api/admin/inventory/products') return ok(products)
      if (path === '/api/admin/inventory/imports' && request.method() === 'POST') {
        attempts.push(request.postDataJSON())
        if (importFails) return route.fulfill({ status: 503, json: { success: false, message: 'Chưa thể nhập kho. Vui lòng thử lại.' } })
        products = [{ id: 1, sku: 'TEST-SKU', title: 'Test sensor', deploymentRole: 'SENSOR', driverCode: driver.code,
          total: 1, availableQuantity: 1, measurementsJson: JSON.stringify(driver.measurements) }]
        return ok(1)
      }
      if (path === '/api/admin/inventory/products/1' && request.method() === 'PUT') {
        skuUpdate = request.postDataJSON()
        if (skuUpdate.deploymentRole === 'UAV') {
          expect(skuUpdate.driverCode).toBe('')
          expect(skuUpdate.measurements).toEqual([])
        }
        return route.fulfill({ status: 409, json: { success: false, message: 'Phiên bản thiết bị đã thay đổi.' } })
      }
      if (path.endsWith('/devices')) return route.fulfill({ json: { success: true, data: [], pagination: { page: 1, totalPages: 1, totalCount: 0 } } })
      return ok([])
    })
    await page.goto('/app/inventory')
    await page.getByRole('button', { name: 'Nhập kho', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Nhập kho', exact: true })
    await dialog.getByRole('button', { name: 'Nhập thủ công' }).click()
    const role = dialog.getByLabel('Vai trò triển khai')
    await role.selectOption('SENSOR')
    const sensor = dialog.getByLabel('Loại cảm biến')
    await expect(dialog.getByText(/Chưa tải được danh sách loại cảm biến/)).toBeVisible()
    await expect(sensor).toBeDisabled()
    await dialog.getByLabel('Tên thiết bị').fill('Test sensor')
    await dialog.getByLabel('Mã loại thiết bị (SKU)').fill('TEST-SKU')
    await dialog.getByLabel('Mã lô').fill('LOT')
    await dialog.getByLabel('Giá nhập').fill('10000')
    catalogState = 'empty'
    await dialog.getByRole('button', { name: 'Thử lại', exact: true }).click()
    await expect(sensor).toContainText('Chưa có dữ liệu')
    await expect(dialog.getByRole('button', { name: 'Xác nhận nhập kho' })).toBeDisabled()
    catalogState = 'active'
    await role.selectOption('OTHER')
    await role.selectOption('SENSOR')
    await sensor.selectOption(driver.code)
    await expect(dialog.getByText('Chức năng đo · Nhiệt độ không khí · Độ ẩm không khí')).toBeVisible()
    await dialog.screenshot({ path: info.outputPath('driver-selection-' + width + '.png') })
    await dialog.locator('input[type=file]').setInputFiles({ name: 'test.png', mimeType: 'image/png', buffer: image })
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
    await expect(dialog.getByRole('alert')).toBeVisible()
    await expect(dialog.getByLabel('Tên thiết bị')).toHaveValue('Test sensor')
    await expect(sensor).toHaveValue(driver.code)
    const [initialImport] = attempts
    expect(initialImport).toMatchObject({ newType: true, quantity: 1, entries: [
      { sku: 'TEST-SKU', batchCode: 'LOT', deploymentRole: 'SENSOR', driverCode: driver.code, measurements: driver.measurements },
    ] })
    expect(initialImport.requestId).toBeTruthy()
    expect(initialImport.entries[0]).not.toHaveProperty('deviceCode')
    expect(initialImport.entries[0]).not.toHaveProperty('firmwareDriverId')
    await dialog.screenshot({ path: info.outputPath('create-retry-' + width + '.png') })
    importFails = false
    await dialog.getByRole('button', { name: 'Thử lại cùng yêu cầu' }).click()
    await expect.poll(() => attempts.length).toBe(2)
    expect(attempts[1]).toEqual(attempts[0])
    await expect(dialog.getByText('TEST-SKU-LOT-0001', { exact: true }).first()).toBeVisible()
    await dialog.getByRole('button', { name: 'Hoàn tất' }).click()
    await expect(dialog).toHaveCount(0)
    await page.getByRole('button', { name: 'Chỉnh sửa', exact: true }).click()
    const edit = page.getByRole('dialog', { name: 'Chỉnh sửa loại thiết bị' })
    await expect(edit.getByLabel('Loại cảm biến')).toHaveValue(driver.code)
    await edit.getByLabel('Tên thiết bị').fill('Retained draft')
    await edit.getByRole('button', { name: 'Lưu thay đổi' }).click()
    await expect(edit.getByText('Phiên bản thiết bị đã thay đổi.', { exact: true })).toBeVisible()
    await expect(edit.getByLabel('Tên thiết bị')).toHaveValue('Retained draft')
    await edit.getByLabel('Loại nghiệp vụ').selectOption('UAV')
    await edit.getByRole('button', { name: 'Lưu thay đổi' }).click()
    await expect(edit.getByLabel('Loại cảm biến')).toHaveCount(0)
    await expect.poll(() => skuUpdate?.deploymentRole).toBe('UAV')
    await expect(edit.getByText('Phiên bản thiết bị đã thay đổi.', { exact: true })).toBeVisible()
    await edit.screenshot({ path: info.outputPath('edit-incompatible-' + width + '.png') })
    await edit.getByRole('button', { name: 'Hủy', exact: true }).click()
    await page.getByRole('link', { name: 'Xem chi tiết', exact: true }).click()
    await page.getByRole('button', { name: 'Nhập thêm thiết bị', exact: true }).click()
    const serial = page.getByRole('dialog', { name: 'Nhập thêm thiết bị' })
    await expect(serial.getByLabel('Trình điều khiển IoT tương thích')).toHaveCount(0)
    await serial.getByLabel('Mã lô').fill('LOT2')
    await serial.getByLabel('Giá nhập').fill('10000')
    const nextImport = page.waitForRequest(request => request.method() === 'POST' &&
      new URL(request.url()).pathname === '/api/admin/inventory/imports')
    await serial.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
    const [entry] = (await nextImport).postDataJSON().entries
    expect(entry.batchCode).toBe('LOT2')
    expect(entry).not.toHaveProperty('firmwareDriverId')
    expect(entry).not.toHaveProperty('driverCode')
    expect(entry).not.toHaveProperty('deviceCode')
    await expect(serial.getByText('TEST-SKU-LOT2-0001', { exact: true })).toBeVisible()
    await serial.getByRole('button', { name: 'Hoàn tất' }).click()
    await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Quản lý kho' }).click()
    await expect(page).toHaveURL(/\/app\/inventory$/)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}
