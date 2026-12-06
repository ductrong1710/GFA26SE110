import { expect, test } from '@playwright/test'

test('Admin manages CropFlex policies on isolated PostgreSQL', async ({ page, request, browser, baseURL }, info) => {
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' ||
    !/^Host=127\.0\.0\.1;Port=(?!5432;)\d+;Database=postgres;Username=auth_test;/.test(process.env.TEST_POSTGRES_CONNECTION ?? '')) {
    throw new Error('Expected isolated PostgreSQL fixture')
  }
  const endpoint = api + '/api/admin/crop-flex-policies/current'
  const login = await request.post(api + '/api/auth/login', {
    data: { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD },
  })
  expect(login.ok()).toBe(true)
  const { data: session } = await login.json()
  const headers = { Authorization: 'Bearer ' + session.accessToken }
  async function setup(target) {
    await target.addInitScript(account => localStorage.setItem('smartfarm.api.session', JSON.stringify(account)), session)
    await target.goto('/app/service-pricing')
  }
  const tab = target => target.getByRole('tab', { name: 'Gói dịch vụ CropFlex' })
  const modal = target => target.getByRole('dialog', { name: 'Cập nhật chính sách CropFlex' })
  const open = target => target.getByRole('button', { name: 'Cập nhật chính sách', exact: true }).click()
  const fee = dialog => dialog.getByRole('group', { name: 'CropFlex Basic' }).getByRole('textbox', { name: /Tỷ lệ phí đăng ký/ })
  const reason = dialog => dialog.getByRole('textbox', { name: /Lý do thay đổi/ })
  async function confirm(dialog) {
    await dialog.getByRole('button', { name: 'Lưu thay đổi' }).click()
    await dialog.getByRole('button', { name: 'Xác nhận áp dụng' }).click()
  }
  async function current() {
    const response = await request.get(endpoint, { headers })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  await setup(page)
  await expect(page.getByRole('tab')).toHaveCount(4)
  await expect(page.getByRole('tab', { name: 'Đặt cọc thuê thiết bị' })).toBeVisible()
  await expect(page.getByRole('tab', { name: 'Biểu phí di chuyển' })).toHaveAttribute('aria-selected', 'true')
  const loading = page.waitForResponse(response => response.url().endsWith('/api/admin/crop-flex-policies') && response.ok())
  await tab(page).click()
  await loading
  const table = page.getByRole('table', { name: 'Cấu hình gói CropFlex' })
  const seed = await current()
  for (const [tier, rate, support, limit] of [['Basic', '5%', '20%', '2 lần'], ['Standard', '10%', '50%', '3 lần'], ['Premium', '15%', '100%', '3 lần']]) {
    const row = table.getByRole('row', { name: new RegExp(tier) })
    for (const value of [rate, support, limit]) await expect(row.getByRole('cell', { name: value, exact: true })).toBeVisible()
  }
  await page.screenshot({ path: info.outputPath('crop-flex-desktop.png'), animations: 'disabled' })
  await open(page)
  const dialog = modal(page)
  for (const [tier, ...values] of [['Basic', '5', '20', '2'], ['Standard', '10', '50', '3'], ['Premium', '15', '100', '3']]) {
    const inputs = dialog.getByRole('group', { name: 'CropFlex ' + tier }).getByRole('textbox')
    for (const [index, value] of values.entries()) await expect(inputs.nth(index)).toHaveValue(value)
  }
  const preview = dialog.getByRole('table', { name: 'Kết quả theo chính sách đang chỉnh sửa' })
  const rental = dialog.getByRole('textbox', { name: /Tổng tiền thuê thiết bị giả định/ })
  await expect(rental).toHaveValue('6000000')
  for (const [tier, ...values] of [['Basic', '300.000', '600.000', '6.300.000'], ['Standard', '600.000', '1.800.000', '6.600.000'], ['Premium', '900.000', '2.700.000', '6.900.000']]) {
    const row = preview.getByRole('row', { name: new RegExp(tier) })
    for (const value of values) await expect(row.getByRole('cell', { name: value + ' VNĐ', exact: true })).toBeVisible()
  }
  await reason(dialog).fill('Bản nhập thử')
  await fee(dialog).fill('5,123')
  await expect(fee(dialog)).toHaveAttribute('aria-invalid', 'true')
  await expect(dialog.getByRole('button', { name: 'Lưu thay đổi' })).toBeDisabled()
  await fee(dialog).fill('5,12')
  await rental.fill('8000000')
  await expect(preview.getByRole('cell', { name: '409.600 VNĐ', exact: true })).toBeVisible()
  await expect(preview.getByRole('cell', { name: '819.200 VNĐ', exact: true })).toBeVisible()
  await expect(preview.getByRole('cell', { name: '8.409.600 VNĐ', exact: true })).toBeVisible()
  expect(await page.locator('#pricing-tab-travel').evaluate(el => { el.focus(); return el === document.activeElement })).toBe(false)
  await expect(fee(dialog)).toHaveValue('5,12')
  await dialog.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await expect(dialog.getByText(/5% → 5,12%/)).toBeVisible()
  await dialog.getByRole('button', { name: 'Quay lại' }).click()
  await dialog.getByRole('button', { name: 'Hủy', exact: true }).click()
  await dialog.getByRole('button', { name: 'Bỏ thay đổi' }).click()
  expect(await current()).toEqual(seed)
  const second = await browser.newPage({ baseURL })
  try {
    await setup(second)
    await tab(second).click()
    await open(second)
    const stale = modal(second)
    await fee(stale).fill('7')
    await reason(stale).fill('Giữ nguyên lý do')
    await open(page)
    await fee(dialog).fill('6')
    await reason(dialog).fill('Kiểm thử lưu')
    await page.route('**/api/admin/crop-flex-policies/current', route => route.abort(), { times: 1 })
    await confirm(dialog)
    await expect(dialog.getByRole('alert')).toBeVisible()
    await expect(fee(dialog)).toHaveValue('6')
    await expect(reason(dialog)).toHaveValue('Kiểm thử lưu')
    await confirm(dialog)
    await expect(dialog).toHaveCount(0)
    await expect(table.getByRole('cell', { name: '6%', exact: true })).toBeVisible()
    await confirm(stale)
    await expect(stale.getByRole('alert')).toContainText('đã được cập nhật')
    await expect(fee(stale)).toHaveValue('7')
    await expect(reason(stale)).toHaveValue('Giữ nguyên lý do')
    await expect(stale.getByRole('table', { name: 'Chính sách CropFlex mới nhất' })).toContainText('6%')
    await stale.getByRole('button', { name: 'Dùng phiên bản mới để đối chiếu' }).click()
    await expect(fee(stale)).toHaveValue('7')
    expect((await current()).versionCode).toBe('CROPFLEX-2')
  } finally { await second.close() }
  await page.reload()
  await tab(page).click()
  const history = page.getByRole('table', { name: 'Lịch sử chính sách CropFlex' })
  await expect(history.getByRole('row', { name: /CROPFLEX-2/ })).toContainText('Đang áp dụng')
  const old = history.getByRole('row', { name: /CROPFLEX-1/ })
  await old.getByRole('button', { name: 'Xem chi tiết' }).click()
  const detail = page.getByRole('dialog', { name: 'CROPFLEX-1', exact: true })
  const snapshot = detail.getByRole('table', { name: 'Thông số phiên bản' })
  await expect(snapshot.locator('tbody tr')).toHaveCount(9)
  await expect(snapshot.getByRole('row', { name: /CropFlex Basic.*Tỷ lệ phí đăng ký/ })).toContainText('5')
  await expect(detail.getByRole('textbox')).toHaveCount(0)
  await page.keyboard.press('Escape')
  await page.setViewportSize({ width: 390, height: 844 })
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await open(page)
  expect(await dialog.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThan(2)
  await dialog.screenshot({ path: info.outputPath('crop-flex-mobile.png'), animations: 'disabled' })
  await dialog.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  for (let i = 2; i <= 10; i++) {
    const { packages } = await current()
    const response = await request.put(endpoint, { headers, data: {
      ...packages, basic: { ...packages.basic, packageRateBps: 600 + i }, expectedVersion: i, changeReason: 'Kiểm tra phân trang',
    } })
    expect(response.ok()).toBe(true)
  }
  await page.reload()
  await tab(page).click()
  await expect(history.getByRole('row', { name: /CROPFLEX-11/ })).toContainText('Đang áp dụng')
  await expect(history.getByRole('row')).toHaveCount(11)
  await page.getByRole('button', { name: 'Trang tiếp theo' }).click()
  await expect(history.getByRole('row', { name: /CROPFLEX-1\b/ })).toContainText('Đã thay thế')
})
