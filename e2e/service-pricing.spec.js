import { postFixtureAccount } from './account-mail.js'
import { expect, test } from '@playwright/test'

test('Admin publishes a travel tariff and reopens its previous version', async ({ page, request, browser }, testInfo) => {
  const origin = process.env.E2E_API_URL
  if (origin !== 'http://127.0.0.1:5189' || !/^Host=127\.0\.0\.1;Port=(?!5432;)[0-9]+;Database=postgres;Username=auth_test;/.test(process.env.TEST_POSTGRES_CONNECTION ?? '')) {
    throw new Error('Expected the isolated PostgreSQL browser fixture')
  }
  const session = await request.post(origin + '/api/auth/login', {
    data: { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD },
  })
  expect(session.ok()).toBe(true)
  const { data: account } = await session.json()
  const headers = { Authorization: 'Bearer ' + account.accessToken }
  const endpoint = origin + '/api/admin/travel-fee-policies/current'
  const current = async () => {
    const response = await request.get(endpoint, { headers })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  const edit = target => target.getByRole('button', { name: 'Chỉnh sửa biểu phí' }).click()
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify(user)), account)
  await page.goto('/app/service-pricing')
  await expect(page.getByRole('heading', { name: 'Cấu hình giá dịch vụ' })).toBeVisible()
  await expect(page.locator('details').filter({ hasText: 'Quản trị' })
    .getByRole('link', { name: 'Cấu hình giá dịch vụ' })).toBeVisible()
  await expect(page.getByRole('table', { name: 'Biểu phí đang áp dụng' })).toContainText('100.000 đ')
  const original = await current()
  await edit(page)
  const editor = page.getByRole('dialog', { name: 'Chỉnh sửa biểu phí' })
  await expect(editor.getByRole('spinbutton')).toHaveCount(6)
  await expect(editor.getByLabel('Ngưỡng bắt đầu tính phí vượt (km)')).toHaveValue('100')
  await editor.getByLabel('Ngưỡng kết thúc miễn phí (km)').fill('75')
  await editor.getByLabel('Lý do thay đổi biểu phí').fill('Kiểm tra validation')
  await expect(editor.getByText('Nhập mốc tăng dần và mức phí hợp lệ để xem trước.')).toBeVisible()
  await expect(editor.getByRole('button', { name: 'Lưu thay đổi' })).toBeDisabled()
  await editor.getByRole('button', { name: 'Hủy', exact: true }).click()
  expect(await current()).toEqual(original)
  await edit(page)
  await editor.getByLabel('Lý do thay đổi biểu phí').fill('Kiểm tra lưu cấu hình cũ')
  await editor.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await editor.getByRole('button', { name: 'Xác nhận áp dụng' }).click()
  await expect(editor).toHaveCount(0)
  expect(await current()).toEqual(original)
  await edit(page)
  await editor.getByLabel('Đơn giá mỗi km vượt ngưỡng (VNĐ/km)').fill('1000000000')
  await editor.getByLabel('Lý do thay đổi biểu phí').fill('Kiểm tra lỗi từ API')
  await editor.getByRole('button', { name: 'Lưu thay đổi' }).click()
  const rejected = page.waitForResponse(response => response.url().endsWith('/travel-fee-policies/current') &&
    response.request().method() === 'PUT')
  await editor.getByRole('button', { name: 'Xác nhận áp dụng' }).click()
  expect((await rejected).status()).toBe(400)
  await expect(editor.getByRole('alert')).toBeVisible()
  await expect(editor.getByLabel('Đơn giá mỗi km vượt ngưỡng (VNĐ/km)')).toHaveValue('1000000000')
  await expect(editor.getByLabel('Lý do thay đổi biểu phí')).toHaveValue('Kiểm tra lỗi từ API')
  await expect(page.getByText('Đã cập nhật biểu phí', { exact: true })).toHaveCount(0)
  expect(await current()).toEqual(original)
  await editor.getByRole('button', { name: 'Hủy', exact: true }).click()

  const second = await browser.newPage({ baseURL: testInfo.project.use.baseURL })
  await second.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify(user)), account)
  await second.goto('/app/service-pricing')
  await edit(second)
  const stale = second.getByRole('dialog', { name: 'Chỉnh sửa biểu phí' })
  await stale.getByLabel('Mức phí thứ nhất (VNĐ)').fill('130000')
  await stale.getByLabel('Lý do thay đổi biểu phí').fill('Bản nháp của phiên thứ hai')

  await edit(page)
  await editor.getByLabel('Ngưỡng kết thúc miễn phí (km)').fill('30')
  await editor.getByLabel('Ngưỡng kết thúc mức phí thứ nhất (km)').fill('60')
  await editor.getByLabel('Mức phí thứ nhất (VNĐ)').fill('120000')
  await editor.getByLabel('Mức phí thứ hai (VNĐ)').fill('250000')
  await editor.getByLabel('Đơn giá mỗi km vượt ngưỡng (VNĐ/km)').fill('4000')
  await expect(editor.getByText('Từ 30 đến', { exact: true })).toBeVisible()
  const distance = await editor.getByLabel('Ngưỡng kết thúc mức phí thứ nhất (km)').boundingBox()
  const fee = await editor.getByLabel('Mức phí thứ nhất (VNĐ)').boundingBox()
  expect(distance.x).toBeLessThan(fee.x)
  expect(Math.abs(distance.y - fee.y)).toBeLessThan(2)
  await editor.getByLabel('Lý do thay đổi biểu phí').fill('Điều chỉnh kiểm thử')
  await expect(editor.getByRole('table', { name: 'Xem trước biểu phí' })).toContainText('120.000 đ')
  expect(await editor.locator('.app-ui-table-scroll').evaluate(table => table.scrollWidth - table.clientWidth)).toBeLessThan(2)
  await editor.screenshot({ path: testInfo.outputPath('service-pricing-editor.png'), animations: 'disabled' })
  expect(await current()).toEqual(original)
  await editor.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await expect(editor.getByRole('status')).toContainText('Những đề xuất đã gửi')
  await editor.getByRole('button', { name: 'Xác nhận áp dụng' }).click()
  await expect(editor).toHaveCount(0)
  await expect(page.getByRole('table', { name: 'Biểu phí đang áp dụng' })).toContainText('120.000 đ')
  await stale.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await stale.getByRole('button', { name: 'Xác nhận áp dụng' }).click()
  await expect(stale.getByRole('alert')).toContainText('Biểu phí đã thay đổi')
  await expect(stale.getByLabel('Mức phí thứ nhất (VNĐ)')).toHaveValue('130000')
  await expect(stale.getByLabel('Lý do thay đổi biểu phí')).toHaveValue('Bản nháp của phiên thứ hai')
  await stale.getByRole('button', { name: 'Tải lại biểu phí mới nhất' }).click()
  await expect(stale.getByLabel('Mức phí thứ nhất (VNĐ)')).toHaveValue('120000')
  expect((await current()).id).toBe(original.id + 1)
  await second.close()
  const history = page.getByRole('table', { name: 'Lịch sử thay đổi biểu phí' })
  await expect(history.getByRole('row', { name: /TRAVEL-2/ })).toContainText('Đang áp dụng')
  const previous = history.getByRole('row', { name: /ROAD-40-65-100-v3/ })
  await expect(previous).toContainText('Đã thay thế')
  const details = previous.getByRole('button', { name: 'Chi tiết', exact: true })
  await expect(details).toHaveCSS('white-space', 'nowrap')
  await details.click()
  const previousPolicy = page.getByRole('dialog', { name: 'ROAD-40-65-100-v3', exact: true })
  const firstTier = previousPolicy.getByRole('row', { name: /Mức phí thứ nhất/ })
  await expect(firstTier.getByRole('cell', { name: '100.000', exact: true })).toBeVisible()
  await expect(firstTier.getByRole('cell', { name: 'VNĐ', exact: true })).toBeVisible()
  await expect(previousPolicy.getByRole('spinbutton')).toHaveCount(0)
  await page.keyboard.press('Escape')
  const main = page.locator('#app-main')
  await main.evaluate(element => element.scrollTo(0, 0))
  await page.screenshot({ path: testInfo.outputPath('service-pricing-desktop.png'), animations: 'disabled' })
  await page.setViewportSize({ width: 390, height: 844 })
  await expect.poll(async () => (await page.locator('#app-sidebar').boundingBox()).x).toBeLessThan(-200)
  await main.evaluate(element => element.scrollTo(0, 0))
  await expect(page.getByRole('heading', { name: 'Cấu hình giá dịch vụ' })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  expect(await main.evaluate(element => element.scrollWidth - element.clientWidth)).toBeLessThan(2)
  expect(await page.locator('.service-pricing-tariff .app-ui-table-scroll')
    .evaluate(table => table.scrollWidth - table.clientWidth)).toBeLessThan(2)
  expect(await page.locator('.management-page .app-ui-table-scroll').evaluateAll(tables =>
    tables.every(table => table.scrollHeight - table.clientHeight < 2))).toBe(true)
  await page.screenshot({ path: testInfo.outputPath('service-pricing-small.png'), animations: 'disabled' })
  for (let version = 2; version <= 10; version++) {
    const response = await request.put(endpoint, { headers, data: {
      ...(await current()).tariff, expectedVersion: version,
      firstTierVnd: 120000 + version, changeReason: 'Phiên bản kiểm thử phân trang ' + version,
    } })
    expect(response.ok(), await response.text()).toBe(true)
  }
  await page.reload()
  await expect(history.getByRole('row', { name: /TRAVEL-11/ })).toContainText('Đang áp dụng')
  await expect(history.getByRole('row', { name: /ROAD-40-65-100-v3/ })).toHaveCount(0)
  await page.getByRole('button', { name: 'Trang tiếp theo' }).click()
  await expect(history.getByRole('row', { name: /ROAD-40-65-100-v3/ })).toContainText('Đã thay thế')

  await page.setViewportSize({ width: 1280, height: 850 })
  await page.goto('/app/site-visit-offices')
  const offices = page.getByRole('region', { name: 'Quản lý trụ sở' })
  await expect(offices).toBeVisible()
  await expect(page.getByRole('table', { name: 'Biểu phí đang áp dụng' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Chỉnh sửa biểu phí' })).toHaveCount(0)
  await offices.getByRole('textbox', { name: /Tên trụ sở/ }).fill('Trụ sở kiểm thử biểu phí')
  await offices.getByRole('textbox', { name: /Liên kết Google Maps/ }).fill('https://maps.google.com/?q=10.1,105.1')
  await offices.getByRole('button', { name: 'Thêm trụ sở' }).click()
  await expect(page.getByRole('cell', { name: 'Trụ sở kiểm thử biểu phí' })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('cell', { name: 'Trụ sở kiểm thử biểu phí' })).toBeVisible()
})

test('non-administrator roles cannot manage service pricing', async ({ request, browser, baseURL }) => {
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' || !/^Host=127\.0\.0\.1;Port=(?!5432;)[0-9]+;Database=postgres;Username=auth_test;/.test(process.env.TEST_POSTGRES_CONNECTION ?? '')) {
    throw new Error('Expected the isolated PostgreSQL browser fixture')
  }
  async function login(email, password) {
    const response = await request.post(api + '/api/auth/login', { data: { email, password } })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  const admin = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  for (const role of ['FarmEngineer', 'Technician', 'FarmOwner']) {
    const email = role.toLowerCase() + '-' + Date.now() + '@example.test'
    const password = 'Test-password-123!'
    const created = await postFixtureAccount(request, api + '/api/users', {
      headers: { Authorization: 'Bearer ' + admin.accessToken },
      data: { email, password, fullName: 'Menu test ' + role, roles: [role] },
    })
    expect(created.ok(), await created.text()).toBe(true)
    const account = await login(email, password)
    const actor = await browser.newPage({ baseURL })
    try {
      await actor.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify(user)), account)
      await actor.goto('/app/dashboard')
      await expect(actor.locator('#app-main')).toBeVisible()
      await expect(actor.getByRole('link', { name: 'Cấu hình giá dịch vụ' })).toHaveCount(0)
      const denied = await request.get(api + '/api/admin/travel-fee-policies/current', {
        headers: { Authorization: 'Bearer ' + account.accessToken },
      })
      expect(denied.status()).toBe(403)
    } finally {
      await actor.close()
    }
  }
})
