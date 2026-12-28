import { expect, test } from '@playwright/test'

test('compares pricing versions across pagination and keeps the history dialog contained', async ({ page, baseURL }, testInfo) => {
  const origin = new URL(baseURL).origin
  const user = { id: 1, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
  const versions = Array.from({ length: 11 }, (_, index) => {
    const id = 11 - index
    return {
      id, versionCode: 'TECH-' + id, changeReason: 'Lý do phiên bản ' + id,
      updatedByName: 'Người thực hiện ' + id, effectiveAt: '2026-11-30T01:00:00Z',
      rates: { removalUnitPriceVnd: id === 1 ? 15000 : 2000, installationUnitPriceVnd: 30000,
        relocationUnitPriceVnd: 25000, configurationUnitPriceVnd: 50000 },
    }
  })
  const travel = versions.slice(-2).map(row => ({ ...row, effectiveFrom: row.effectiveAt, tariff: {
    version: 'TRAVEL-' + row.id, freeBelowKm: row.id === 1 ? 40 : 42, firstTierThroughKm: 65,
    baseThroughKm: 100, firstTierVnd: 100000, baseVnd: 200000, extraVndPerKm: 3000,
  } }))
  const deposit = [{ id: 1, versionCode: 'DEPOSIT-1', rateBps: 3000, changeReason: 'Initial policy',
    effectiveAt: '2026-11-30T01:00:00Z' }]
  const writes = []
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), route => {
    const request = route.request()
    if (request.method() !== 'GET') { writes.push(request.method()); return route.abort() }
    const path = new URL(request.url()).pathname
    const data = path === '/api/auth/me' ? user : path.endsWith('/travel-fee-policies') ? travel
      : path.endsWith('/technical-fee-policies') ? versions
      : path.endsWith('/rental-deposit-policies') ? deposit
      : path === '/api/farms' ? { items: [], pagination: { totalPages: 1 } } : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/app/service-pricing')
  const dialog = page.getByRole('dialog')
  const close = () => dialog.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  async function open(version) {
    await page.getByRole('tabpanel').getByRole('row').filter({ has: page.getByText(version, { exact: true }) })
      .getByRole('button', { name: 'Chi tiết', exact: true }).click()
  }
  await open('TRAVEL-2')
  await expect(dialog.getByText('+2 km', { exact: true })).toBeVisible()
  await expect(dialog.getByRole('row')).toHaveCount(7)
  await close()
  await page.getByRole('tab', { name: 'Biểu phí kỹ thuật' }).click()
  await open('TECH-2')
  await expect(dialog.getByText('TECH-1', { exact: true })).toBeVisible()
  await expect(dialog.getByText('-13.000 VNĐ/Thiết bị', { exact: true })).toBeVisible()
  await expect(dialog.getByText('Không đổi', { exact: true })).toHaveCount(3)
  await expect(dialog).toContainText('Người thực hiện 2')
  await expect(dialog).toContainText('Lý do phiên bản 2')
  await expect(dialog).toContainText('1/4')
  await page.setViewportSize({ width: 390, height: 844 })
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth + 1)).toBe(true)
  await close()
  await page.getByRole('tabpanel').getByRole('button', { name: 'Trang 2', exact: true }).click()
  await open('TECH-1')
  await expect(dialog.getByText('Phiên bản khởi tạo', { exact: true })).toBeVisible()
  await expect(dialog.getByRole('columnheader', { name: 'Giá trị cũ' })).toHaveCount(0)
  await close()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 900 })
    await expect(page.getByRole('tab', { name: /CropFlex/ })).toHaveCount(0)
    await page.getByRole('tab', { name: 'Đặt cọc thuê thiết bị' }).click()
    await expect(page.getByRole('tab', { name: 'Đặt cọc thuê thiết bị' })).toHaveAttribute('aria-selected', 'true')
    await expect(page.getByRole('button', { name: 'Chỉnh sửa tỷ lệ đặt cọc' })).toBeVisible()
    await page.screenshot({ path: testInfo.outputPath('rental-pricing-' + width + '.png') })
  }
  await page.getByRole('button', { name: 'Chỉnh sửa tỷ lệ đặt cọc' }).click()
  await dialog.getByLabel('Tỷ lệ đặt cọc (%)').fill('0')
  await expect(dialog.getByRole('button', { name: 'Lưu cấu hình' })).toBeDisabled()
  await expect(dialog.getByText(/CropFlex/)).toHaveCount(0)
  expect(writes).toEqual([])
})
