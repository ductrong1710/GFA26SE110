import { expect, test } from '@playwright/test'

const image = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=', 'base64')
const driver = { id: 91, driverCode: 'NEW_FIRMWARE_DRIVER', driverVersion: '1.0.0', boardType: 'TEST_BOARD', firmwareVersion: '2.0.0', displayName: 'Cảm biến kiểm thử', status: 'ACTIVE' }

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
        driverCode: 'DHT11', firmwareDriverId: 91, measurements: ['TEMPERATURE'], exists: false }],
      serials: [{ row: 2, receiptCode: 'RECEIPT-TEST', importDate: '2026-12-01', sku: 'TEST-SKU', serial: 'TEST-001', purchasePrice: 10000 }],
      issues: [], validDevices: 1, totalDevices: 1, totalPurchaseValue: 10000,
    }
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const request = route.request()
      const path = new URL(request.url()).pathname
      const ok = data => route.fulfill({ json: { success: true, data } })
      if (request.method() === 'POST') posts++
      if (path === '/api/auth/me') return ok(user)
      if (path === '/api/admin/sensor-drivers') return route.fulfill({ json: { success: true, data: [driver], pagination: { page: 1, totalPages: 1 } } })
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
    await dialog.getByText('Tra cứu trình điều khiển phần mềm nhúng cho Excel', { exact: true }).click()
    await dialog.getByLabel('Trình điều khiển IoT tương thích').selectOption('91')
    await expect(dialog.getByText(/ID 91/)).toBeVisible()
    expect(posts).toBe(0)
    await dialog.getByLabel('Tệp Excel').setInputFiles({ name: 'firmware-workbook.xlsx', mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', buffer: Buffer.from('mock workbook; API parser is tested in Backend integration tests') })
    await dialog.getByRole('button', { name: 'Kiểm tra dữ liệu', exact: true }).click()
    await dialog.getByRole('tab', { name: 'San_Pham', exact: true }).click()
    await expect(dialog.getByRole('columnheader', { name: 'Mã định danh trình điều khiển', exact: true })).toBeVisible()
    await expect(dialog.getByRole('cell', { name: '91', exact: true })).toBeVisible()
    await dialog.screenshot({ path: info.outputPath('workbook-binding-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho', exact: true }).click()
    await expect(dialog.getByText('Tệp nhập kho đã thay đổi. Vui lòng kiểm tra và nhập lại.', { exact: true })).toBeVisible()
    await expect(dialog.getByLabel('Tệp Excel')).toHaveValue(/firmware-workbook.xlsx$/)
    await expect(dialog.getByLabel('Trình điều khiển IoT tương thích')).toHaveValue('91')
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
    let submitted
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const request = route.request()
      const url = new URL(request.url())
      const path = url.pathname
      const ok = data => route.fulfill({ json: { success: true, data } })
      if (path === '/api/auth/me') return ok(user)
      if (path === '/api/installations/hardware-catalog') return ok({ drivers: [], boards: [] })
      if (path === '/api/admin/sensor-drivers') {
        if (catalogState === 'error') return route.fulfill({ status: 503, json: { success: false, message: 'Catalog unavailable' } })
        return route.fulfill({ json: { success: true, data: catalogState === 'empty' ? [] : [{ ...driver, status: catalogState === 'deprecated' ? 'DEPRECATED' : 'ACTIVE' }], pagination: { page: 1, totalPages: 1, totalCount: 1, pageSize: 100 } } })
      }
      if (path === '/api/admin/inventory/imports/1') return ok({ id: 1, quantity: 1, devices: submitted.serials.map(deviceCode => ({ id: 1, deviceCode })) })
      if (path === '/api/admin/inventory/products') return ok(products)
      if (path === '/api/admin/inventory/imports' && request.method() === 'POST') {
        submitted = request.postDataJSON()
        if (importFails) return route.fulfill({ status: 409, json: { success: false, message: 'Chưa thể nhập kho. Vui lòng thử lại.' } })
        products = [{ id: 1, sku: 'TEST-SKU', title: 'Test sensor', deploymentRole: 'SENSOR', driverCode: null,
          firmwareDriverId: 91, firmwareDriver: driver, total: 1, availableQuantity: 1, measurementsJson: '[]' }]
        return ok(1)
      }
      if (path === '/api/admin/inventory/products/1' && request.method() === 'PUT') {
        submitted = request.postDataJSON()
        return route.fulfill({ status: 409, json: { success: false, message: 'Phiên bản thiết bị đã thay đổi.' } })
      }
      if (path.endsWith('/devices')) return route.fulfill({ json: { success: true, data: [], pagination: { page: 1, totalPages: 1, totalCount: 0 } } })
      return ok([])
    })
    await page.goto('/app/inventory')
    await page.getByRole('button', { name: 'Nhập kho', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Nhập kho', exact: true })
    await dialog.getByRole('button', { name: 'Nhập thủ công' }).click()
    await expect(dialog.getByText(/Không tải được catalog trình điều khiển/)).toBeVisible()
    await dialog.getByLabel('Tên thiết bị').fill('Test sensor')
    await dialog.getByLabel('Mã loại thiết bị (SKU)').fill('TEST-SKU')
    await dialog.getByLabel('Cách cấp mã').selectOption('list')
    await dialog.getByLabel('Mã số sê-ri', { exact: true }).fill('TEST-001')
    catalogState = 'empty'
    await dialog.getByRole('button', { name: 'Tải lại catalog trình điều khiển', exact: true }).click()
    await expect(dialog.getByText(/Chưa có trình điều khiển được phát hành/)).toBeVisible()
    catalogState = 'active'
    await dialog.getByRole('button', { name: 'Tải lại catalog trình điều khiển', exact: true }).click()
    await dialog.getByLabel('Trình điều khiển IoT tương thích').selectOption('91')
    await dialog.getByLabel('Trình điều khiển IoT tương thích').scrollIntoViewIfNeeded()
    await dialog.screenshot({ path: info.outputPath('driver-selection-' + width + '.png') })
    await dialog.locator('input[type=file]').setInputFiles({ name: 'test.png', mimeType: 'image/png', buffer: image })
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
    await expect(dialog.getByText('Chưa thể nhập kho. Vui lòng thử lại.', { exact: true })).toBeVisible()
    await expect(dialog.getByLabel('Tên thiết bị')).toHaveValue('Test sensor')
    await expect(dialog.getByLabel('Trình điều khiển IoT tương thích')).toHaveValue('91')
    expect(submitted.entries[0]).toMatchObject({ firmwareDriverId: 91, driverCode: null })
    await dialog.screenshot({ path: info.outputPath('create-retry-' + width + '.png') })
    importFails = false
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
    await expect(dialog.getByText('TEST-001', { exact: true }).first()).toBeVisible()
    await dialog.getByRole('button', { name: 'Hoàn tất' }).click()
    await expect(dialog).toHaveCount(0)
    catalogState = 'deprecated'
    await page.getByRole('button', { name: 'Chỉnh sửa', exact: true }).click()
    const edit = page.getByRole('dialog', { name: 'Chỉnh sửa loại thiết bị' })
    await expect(edit.getByText(/Trình điều khiển đã ngừng chọn mới/)).toBeVisible()
    await edit.getByLabel('Tên thiết bị').fill('Retained draft')
    await edit.getByRole('button', { name: 'Lưu thay đổi' }).click()
    await expect(edit.getByText('Phiên bản thiết bị đã thay đổi.', { exact: true })).toBeVisible()
    await expect(edit.getByLabel('Tên thiết bị')).toHaveValue('Retained draft')
    await edit.getByLabel('Loại nghiệp vụ').selectOption('UAV')
    await edit.getByRole('button', { name: 'Lưu thay đổi' }).click()
    await expect(edit.getByText('Bỏ liên kết trình điều khiển phần mềm thiết bị trước khi đổi sang loại khác.', { exact: true })).toBeVisible()
    await edit.getByText('Bỏ liên kết trình điều khiển phần mềm thiết bị trước khi đổi sang loại khác.', { exact: true }).scrollIntoViewIfNeeded()
    await edit.screenshot({ path: info.outputPath('edit-incompatible-' + width + '.png') })
    await edit.getByRole('button', { name: 'Hủy', exact: true }).click()
    await page.getByRole('link', { name: 'Xem chi tiết', exact: true }).click()
    await page.getByRole('button', { name: 'Nhập thêm thiết bị', exact: true }).click()
    const serial = page.getByRole('dialog', { name: 'Nhập thêm thiết bị' })
    await expect(serial.getByLabel('Trình điều khiển IoT tương thích')).toHaveCount(0)
    await serial.getByLabel('Cách cấp mã').selectOption('list')
    await serial.getByLabel('Mã số sê-ri').fill('TEST-002')
    await serial.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
    await expect.poll(() => submitted.serials?.[0]).toBe('TEST-002')
    expect(submitted.entries[0].firmwareDriverId).toBeUndefined()
    await serial.getByRole('button', { name: 'Hoàn tất' }).click()
    await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Quản lý kho' }).click()
    await expect(page).toHaveURL(/\/app\/inventory$/)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}
