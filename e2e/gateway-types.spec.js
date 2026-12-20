import { expect, test } from '@playwright/test'

test('admin registers both gateway types and edits a fixed collector without a UAV assignment', async ({ page, request }, testInfo) => {
  if (process.env.E2E_API_URL !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION) throw new Error('Use the disposable browser harness.')
  await page.goto('/dang-nhap')
  await page.getByLabel('Email', { exact: true }).fill(process.env.SEED_ADMIN_EMAIL)
  await page.locator('input[type=password]').fill(process.env.SEED_ADMIN_PASSWORD)
  await Promise.all([page.waitForResponse(r => r.url().endsWith('/api/auth/login') && r.ok()), page.locator('button[type=submit]').click()])
  const session = await page.evaluate(() => JSON.parse(localStorage.getItem('smartfarm.api.session')))
  const headers = { Authorization: 'Bearer ' + session.accessToken }
  const api = process.env.E2E_API_URL + '/api'
  for (const role of ['UAV', 'UAV_GATEWAY', 'SENSOR_GATEWAY']) {
    const receipt = await request.post(api + '/admin/inventory/imports', { headers, data: {
      newType: true, quantity: role === 'SENSOR_GATEWAY' ? 2 : 1, entries: [{
        sku: 'BROWSER-' + role.replace('_', '-'), title: 'Station ' + role, deploymentRole: role, batchCode: 'BROWSERLOT',
        image: { contentType: 'image/png', dataBase64: 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=' },
      }],
    } })
    expect(receipt.ok(), await receipt.text()).toBe(true)
  }
  await page.goto('/app/devices')
  const dialog = page.getByRole('dialog')
  const candidates = '**/api/admin/inventory/registration-candidates?*'
  await page.route(candidates, route => route.fulfill({ status: 503, json: { success: false, message: 'Inventory unavailable' } }), { times: 1 })
  await page.getByRole('button', { name: '+ Đăng ký UAV' }).click()
  await expect(dialog.getByRole('alert')).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Lưu', exact: true })).toBeDisabled()
  await dialog.getByRole('button', { name: 'Thử lại' }).click()
  await expect(dialog.getByLabel('Tên', { exact: true })).toHaveValue('Station UAV')
  await dialog.getByRole('button', { name: 'Lưu', exact: true }).click()
  expect(await dialog.getByLabel('Mã giao tiếp IoT').evaluate(input => input.validity.valueMissing)).toBe(true)
  await dialog.getByLabel('Mã giao tiếp IoT').fill('AIRCRAFT-ONE')
  await dialog.getByLabel('Mẫu thiết bị').fill('Model A')
  await dialog.getByRole('button', { name: 'Lưu', exact: true }).click()
  await expect(dialog).toHaveCount(0)
  await page.getByRole('tab', { name: 'Bộ thu dữ liệu' }).click()
  for (const [type, code] of [['UAV_GATEWAY', 'BROWSER-FLIGHT'], ['SENSOR_GATEWAY', 'BROWSER-FIELD']]) {
    await page.getByRole('button', { name: '+ Đăng ký Bộ thu dữ liệu', exact: true }).click()
    const form = page.getByRole('dialog')
    await form.getByRole('combobox', { name: 'Loại bộ thu dữ liệu', exact: true }).selectOption(type)
    const width = type === 'UAV_GATEWAY' ? 1440 : 390
    await page.setViewportSize({ width, height: 900 })
    if (type === 'SENSOR_GATEWAY') {
      const picker = form.getByRole('combobox', { name: 'Chọn thiết bị từ kho' })
      const search = async term => {
        if (await picker.getAttribute('aria-expanded') !== 'true') await picker.press('ArrowDown')
        await expect(picker).toHaveAttribute('aria-expanded', 'true')
        const pending = page.waitForResponse(response => {
          const url = new URL(response.url())
          return response.request().method() === 'GET' && url.pathname === '/api/admin/inventory/registration-candidates' &&
            url.searchParams.get('deploymentRole') === type && url.searchParams.get('search') === term &&
            url.searchParams.get('page') === '1'
        })
        await picker.fill(term)
        const response = await pending
        expect(response.ok(), await response.text()).toBe(true)
        const result = await response.json()
        expect(result.success).toBe(true)
        return result.data
      }
      expect(await search('unmatched-test-serial')).toEqual([])
      await expect(form.getByRole('status')).toHaveText('Không có thiết bị chưa đăng ký phù hợp.')
      const serial = 'BROWSER-SENSOR-GATEWAY-BROWSERLOT-0002'
      expect(await search('BROWSERLOT-0002')).toEqual([expect.objectContaining({
        deviceCode: serial, deploymentRole: type, boardProfile: 'NODEMCU_V2_ESP12E',
      })])
      await expect(picker).toHaveAttribute('aria-expanded', 'true')
      const option = form.getByRole('listbox').getByRole('option', { name: new RegExp('^' + serial + '(?:\\s|$)') })
      await expect(option).toBeVisible({ timeout: 15000 })
      await option.click()
      await expect(option).toBeHidden()
      await expect(form.getByText('Sê-ri kho ' + serial + ' · Trong kho', { exact: true })).toBeVisible()
      await expect(form.getByText('Bo mạch NODEMCU_V2_ESP12E')).toBeVisible()
    }
    await expect(form.getByLabel('Tên', { exact: true })).toHaveValue('Station ' + type)
    expect(await form.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await form.screenshot({ animations: 'disabled', path: testInfo.outputPath('registration-' + width + '.png') })
    await expect(form.getByLabel('Thiết bị bay được gán')).toHaveCount(type === 'UAV_GATEWAY' ? 1 : 0)
    await form.getByLabel('Mã giao tiếp IoT').fill(code)
    await form.getByLabel('Tên', { exact: true }).fill(code)
    await form.getByLabel('Phiên bản phần mềm nhúng').fill('1.0')
    await form.getByRole('button', { name: 'Lưu', exact: true }).click()
    await expect(form).toHaveCount(0)
  }
  await page.getByRole('button', { name: 'Ghép nối Raspberry Pi' }).click()
  const pairing = page.getByRole('dialog', { name: 'Ghép nối Raspberry Pi' })
  const selector = pairing.getByRole('combobox')
  await expect(selector.locator('option')).toHaveCount(2)
  await expect(selector.locator('option:checked')).toContainText('BROWSER-UAV-GATEWAY-BROWSERLOT-0001')
  const download = page.waitForEvent('download')
  await pairing.getByRole('button', { name: 'Tải tệp nhận diện Pi' }).click()
  expect((await download).suggestedFilename()).toBe('smartfarm-pairing.json')
  await expect(pairing.getByText('Chờ Pi kết nối', { exact: true })).toBeVisible()
  await expect(pairing.getByRole('button', { name: 'Xác nhận ghép nối' })).toHaveCount(0)
  for (const width of [390, 768, 1440]) {
    await page.setViewportSize({ width, height: 900 })
    expect(await pairing.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await pairing.screenshot({ animations: 'disabled', path: testInfo.outputPath('pi-pairing-' + width + '.png') })
  }
  await pairing.getByRole('button', { name: 'Hủy phiên ghép nối' }).click()
  await expect(pairing.getByText('Đã hủy phiên ghép nối.')).toBeVisible()
  // Only stand in for a physical board after the real file-pairing workflow.
  const selectedGatewayId = Number(await selector.inputValue())
  const discovery = '**/api/gateways/discoveries'
  await page.route(discovery, route => route.fulfill({ json: { success: true, data: [{
    fingerprint: 'A'.repeat(64), model: 'Raspberry Pi 4 Model B Rev 1.5', boardSerial: '0000000022334455',
    targetId: selectedGatewayId, verificationId: '70ccba2e-3345-4d98-a920-e322071dcf01',
    verifyUntil: new Date(Date.now() + 120000).toISOString(), shown: true, canBlink: true,
  }] } }))
  await pairing.getByRole('button', { name: 'Tải lại', exact: true }).click()
  await expect(pairing.getByText('0000000022334455')).toBeVisible()
  await pairing.getByLabel('Số lần nháy của 4 nhóm').fill('1324')
  await expect(pairing.getByRole('button', { name: 'Xác nhận ghép nối' })).toBeEnabled()
  for (const width of [390, 768, 1440]) {
    await page.setViewportSize({ width, height: 900 })
    expect(await pairing.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await pairing.screenshot({ animations: 'disabled', path: testInfo.outputPath('pi-discovery-' + width + '.png') })
  }
  await page.unroute(discovery)
  await pairing.getByRole('button', { name: 'Đóng', exact: true }).click()

  // The browser harness uses HTTP. Simulate the HTTPS-only hardware challenge without exposing keys.
  const gatewayPath = '**/api/gateways/' + selectedGatewayId
  const credentialStatus = gatewayPath + '/credential/status'
  const identify = gatewayPath + '/discoveries/' + 'A'.repeat(64) + '/identify'
  let identifying = false
  let verificationId, verifyUntil
  await page.route(credentialStatus, route => route.fulfill({ json: { success: true,
    data: { gatewayId: selectedGatewayId, hasCredential: true, isActive: true } } }))
  await page.route(discovery, route => route.fulfill({ json: { success: true, data: [{
    fingerprint: 'A'.repeat(64), model: 'Raspberry Pi 4 Model B Rev 1.5', boardSerial: '0000000022334455',
    boundGatewayId: selectedGatewayId, canBlink: true,
    ...(identifying && { rePair: true, shown: true, targetId: selectedGatewayId,
      verificationId, verifyUntil }),
  }] } }))
  await page.route(identify, route => {
    expect(route.request().postDataJSON().rePair).toBe(true)
    identifying = true
    verificationId = crypto.randomUUID()
    verifyUntil = new Date(Date.now() + 120000).toISOString()
    return route.fulfill({ status: 204 })
  })
  await page.getByRole('button', { name: 'Ghép nối Raspberry Pi' }).click()
  await pairing.getByRole('button', { name: 'Ghép nối lại Raspberry Pi' }).click()
  const confirmAgain = pairing.getByRole('button', { name: 'Xác nhận ghép nối lại' })
  await expect(confirmAgain).toBeDisabled()
  const act = pairing.getByLabel('Số lần nháy của 4 nhóm')
  await expect(pairing.getByRole('timer')).toHaveText(/^(02:00|01:[0-5]\d)$/)
  await act.fill('1235')
  await expect(confirmAgain).toBeDisabled()
  await expect(act).toHaveAttribute('aria-invalid', 'true')
  await expect(pairing.getByRole('alert')).toContainText('mỗi chữ số từ 1 đến 4')
  await act.fill('1234')
  await expect(act).toHaveAttribute('aria-invalid', 'false')
  await expect(confirmAgain).toBeEnabled()
  await expect(pairing.getByText(/Khóa hiện tại và quyền thu thập ngoại tuyến/)).toBeVisible()
  for (const width of [390, 768, 1440]) {
    await page.setViewportSize({ width, height: 900 })
    expect(await pairing.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await pairing.screenshot({ animations: 'disabled', path: testInfo.outputPath('pi-repair-' + width + '.png') })
  }
  const confirmPath = gatewayPath + '/discoveries/' + 'A'.repeat(64) + '/confirm'
  const firstVerificationId = verificationId
  await page.route(confirmPath, route => {
    expect(route.request().postDataJSON()).toMatchObject({ rePair: true, verificationId, pattern: '1234' })
    identifying = false
    return route.fulfill({ status: 409, json: { success: false, message: 'Sai số lần nháy. Hãy bấm Nhận diện để thử lại.' } })
  })
  await confirmAgain.click()
  await expect(pairing.getByRole('alert')).toContainText('Sai số lần nháy.')
  const retry = pairing.getByRole('button', { name: 'Nhận diện lại' })
  await expect(retry).toBeVisible()
  await expect(act).toHaveCount(0)
  await retry.click()
  await expect(act).toHaveValue('')
  expect(verificationId).not.toBe(firstVerificationId)
  await expect(confirmAgain).toBeDisabled()
  await pairing.getByRole('button', { name: 'Đóng', exact: true }).click()
  await page.unroute(confirmPath)
  await page.unroute(credentialStatus)
  await page.unroute(identify)
  await page.unroute(discovery)
  await page.route(credentialStatus, route => route.fulfill({ json: { success: true, data: {
    gatewayId: selectedGatewayId, hasCredential: true, isActive: true,
    pairedAt: '2026-12-20T01:23:00Z', lastUsedAt: '2026-12-20T01:24:00Z',
  } } }))
  await page.getByRole('button', { name: 'Ghép nối Raspberry Pi' }).click()
  await expect(pairing.getByText('Ghép nối Raspberry Pi thành công!')).toBeVisible()
  await expect(pairing.getByText(/BROWSER-FLIGHT đã xác nhận lưu khóa/)).toBeVisible()
  await expect(pairing.getByText(/Chưa thấy Pi mới/)).toHaveCount(0)
  for (const width of [390, 768, 1440]) {
    await page.setViewportSize({ width, height: 900 })
    expect(await pairing.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await pairing.screenshot({ animations: 'disabled', path: testInfo.outputPath('pi-success-' + width + '.png') })
  }
  await pairing.getByRole('button', { name: 'Đóng', exact: true }).click()
  await page.unroute(credentialStatus)
  await page.getByRole('combobox', { name: 'Loại bộ thu dữ liệu', exact: true }).selectOption('SENSOR_GATEWAY')
  const row = page.getByRole('row').filter({ hasText: 'BROWSER-FIELD' })
  await expect(row.getByText('Không áp dụng')).toBeVisible()
  await expect(page.getByText('BROWSER-FLIGHT')).toHaveCount(0)
  await row.getByRole('button', { name: 'Chỉnh sửa', exact: true }).click()
  await expect(dialog.getByLabel('Phiên bản phần mềm nhúng')).toHaveValue('1.0')
  await dialog.getByLabel('Tên', { exact: true }).fill('Orchard collector')
  await dialog.getByRole('button', { name: 'Lưu', exact: true }).click()
  await row.getByRole('button', { name: 'Chi tiết', exact: true }).click()
  await expect(dialog.getByText('Orchard collector')).toBeVisible()
  await expect(dialog.getByText('Bộ thu dữ liệu cảm biến')).toBeVisible()
})
