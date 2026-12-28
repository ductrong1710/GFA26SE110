import { expect, test } from '@playwright/test'

test('Admin manages technical fees on isolated PostgreSQL', async ({ page, request, browser, baseURL }, info) => {
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' ||
    !/^Host=127\.0\.0\.1;Port=(?!5432;)\d+;Database=postgres;Username=auth_test;/.test(process.env.TEST_POSTGRES_CONNECTION ?? '')) {
    throw new Error('Expected isolated PostgreSQL fixture')
  }
  const login = await request.post(api + '/api/auth/login', {
    data: { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD },
  })
  expect(login.ok()).toBe(true)
  const { data: session } = await login.json()
  const setup = async target => {
    await target.addInitScript(account => localStorage.setItem('smartfarm.api.session', JSON.stringify(account)), session)
    await target.goto('/app/service-pricing')
  }
  const technical = target => target.getByRole('tab', { name: 'Biểu phí kỹ thuật', exact: true })
  const editor = target => target.getByRole('dialog', { name: 'Chỉnh sửa biểu phí kỹ thuật' })
  const edit = target => target.getByRole('button', { name: 'Chỉnh sửa biểu phí kỹ thuật' }).click()
  const rate = modal => modal.getByRole('textbox', { name: /Phí tháo thiết bị/ })
  const reason = modal => modal.getByRole('textbox', { name: /Lý do thay đổi/ })
  async function save(modal) {
    await modal.getByRole('button', { name: 'Lưu thay đổi' }).click()
    await modal.getByRole('button', { name: 'Xác nhận áp dụng' }).click()
  }

  await setup(page)
  const pricingTabs = page.getByRole('tablist', { name: 'Biểu phí dịch vụ' })
  await expect(pricingTabs.getByRole('tab')).toHaveText([
    'Biểu phí di chuyển', 'Biểu phí kỹ thuật', 'Đặt cọc thuê thiết bị',
  ])
  await expect(page.getByRole('tab', { name: 'Đặt cọc thuê thiết bị', exact: true })).toBeVisible()
  await expect(page.getByRole('tab', { name: 'Biểu phí di chuyển' })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('table', { name: 'Biểu phí đang áp dụng' })).toBeVisible()
  await technical(page).click()
  const current = page.getByRole('table', { name: 'Biểu phí kỹ thuật đang áp dụng' })
  await expect(current).toContainText('15.000 VNĐ')
  await page.screenshot({ path: info.outputPath('technical-desktop.png'), animations: 'disabled' })
  await edit(page)
  const modal = editor(page)
  await expect(rate(modal)).toHaveValue('15000')
  await expect(modal.getByRole('textbox', { name: /Phí lắp đặt thiết bị/ })).toHaveValue('30000')
  await expect(modal.getByRole('textbox', { name: /Phí di dời thiết bị/ })).toHaveValue('25000')
  await expect(modal.getByRole('textbox', { name: /Phí cấu hình thiết bị/ })).toHaveValue('50000')
  await expect(modal.getByText('195.000 VNĐ', { exact: true })).toHaveCount(2)
  await rate(modal).fill('1.5')
  await expect(rate(modal)).toHaveAttribute('aria-invalid', 'true')
  await expect(modal.getByRole('table')).toHaveCount(0)
  await rate(modal).fill('20000')
  await reason(modal).fill('Thay đổi nháp')
  await expect(modal.getByText('205.000 VNĐ', { exact: true })).toBeVisible()
  // The native modal keeps the background tabs inert until the draft is resolved.
  expect(await page.locator('#pricing-tab-travel').evaluate(tab => {
    tab.focus()
    return document.activeElement === tab
  })).toBe(false)
  await expect(rate(modal)).toHaveValue('20000')
  await modal.getByRole('button', { name: 'Hủy', exact: true }).click()
  await modal.getByRole('button', { name: 'Tiếp tục chỉnh sửa' }).click()
  await expect(rate(modal)).toHaveValue('20000')
  await modal.getByRole('button', { name: 'Hủy', exact: true }).click()
  await modal.getByRole('button', { name: 'Bỏ thay đổi' }).click()
  await expect(current).toContainText('15.000 VNĐ')
  await page.getByRole('tab', { name: 'Biểu phí di chuyển' }).click()
  await expect(page.getByRole('table', { name: 'Biểu phí đang áp dụng' })).toBeVisible()
  await technical(page).click()

  const second = await browser.newPage({ baseURL })
  try {
    await setup(second)
    await technical(second).click()
    await edit(second)
    const stale = editor(second)
    await rate(stale).fill('21000')
    await reason(stale).fill('Giữ bản nhập')
    await edit(page)
    await rate(modal).fill('20000')
    await reason(modal).fill('Kiểm thử lưu')
    await page.route('**/api/admin/technical-fee-policies/current', route => route.abort(), { times: 1 })
    await save(modal)
    await expect(modal.getByRole('alert')).toBeVisible()
    await expect(rate(modal)).toHaveValue('20000')
    await expect(reason(modal)).toHaveValue('Kiểm thử lưu')
    await save(modal)
    await expect(modal).toHaveCount(0)
    await expect(current).toContainText('20.000 VNĐ')
    await save(stale)
    await expect(stale.getByRole('alert')).toContainText('đã được cập nhật')
    await expect(rate(stale)).toHaveValue('21000')
    await expect(reason(stale)).toHaveValue('Giữ bản nhập')
    await expect(stale.getByRole('table', { name: 'Biểu phí kỹ thuật mới nhất' })).toContainText('20.000 VNĐ')
    await stale.getByRole('button', { name: 'Dùng phiên bản mới để đối chiếu' }).click()
    await expect(rate(stale)).toHaveValue('21000')
    await expect(stale.getByRole('button', { name: 'Xác nhận áp dụng' })).toHaveCount(0)
  } finally { await second.close() }

  await page.reload()
  await technical(page).click()
  const history = page.getByRole('table', { name: 'Lịch sử biểu phí kỹ thuật' })
  await expect(history.getByRole('row', { name: /TECH-2/ })).toContainText('Đang áp dụng')
  const old = history.getByRole('row', { name: /TECH-1/ })
  await expect(old).toContainText('Đã thay thế')
  await old.getByRole('button', { name: 'Chi tiết', exact: true }).click()
  const detail = page.getByRole('dialog', { name: 'TECH-1', exact: true })
  const removalFee = detail.getByRole('row', { name: /^Tháo thiết bị/ })
  await expect(removalFee.getByRole('cell', { name: '15.000', exact: true })).toBeVisible()
  await expect(removalFee.getByRole('cell', { name: /^VNĐ\// })).toBeVisible()
  await expect(detail.getByRole('textbox')).toHaveCount(0)
  await page.keyboard.press('Escape')
  await page.setViewportSize({ width: 390, height: 844 })
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await edit(page)
  expect(await modal.evaluate(element => element.scrollWidth - element.clientWidth)).toBeLessThan(2)
  await modal.screenshot({ path: info.outputPath('technical-mobile.png'), animations: 'disabled' })
})
