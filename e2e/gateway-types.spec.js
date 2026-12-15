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
