import { expect, test } from '@playwright/test'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'
import { verifyRepair } from './complete-service.js'

test('displays activated Farm and all Zone periods from the isolated backend', async ({ browser, request, baseURL }, testInfo) => {
  const contract = process.env.B942_FARM_CONTRACT
  const origin = process.env.E2E_API_URL
  test.skip(!/^\d+$/.test(contract ?? '') || origin !== 'http://127.0.0.1:5191', 'Requires the isolated B9.4.2 Farm fixture.')
  await assertIsolatedApi(origin)
  const response = await request.post(origin + '/api/auth/login', { data: { email: 'owner@example.com', password: 'Test-password-123!' } })
  expect(response.ok()).toBe(true)
  const session = (await response.json()).data
  const context = await browser.newContext({ baseURL, viewport: { width: 1440, height: 940 } })
  await restrictBrowserApi(context, baseURL, origin)
  const page = await context.newPage()
  await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
  try {
    await page.goto('/app/rental-contracts/electronic/' + contract)
    await expect(page.getByText('Hết hạn toàn nông trại')).toBeVisible()
    await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(0)
    for (const zone of ['Zone A', 'Zone B', 'Zone C']) await page.getByText(zone, { exact: true }).click()
    for (const zone of ['Zone A', 'Zone B', 'Zone C']) {
      const group = page.locator('details').filter({ has: page.getByText(zone, { exact: true }) })
      await expect(group.getByText(/Thời hạn từ/)).toBeVisible()
    }
    await expect(page.getByText('Thiết bị dùng chung cấp nông trại', { exact: true })).toBeVisible()
    if (process.env.E2E_PUBLIC_REPAIR_AUDIT === '1') {
      await verifyRepair({ browser, request, baseURL, origin, owner: page, session, electronicId: Number(contract), testInfo,
        technicianEmail: process.env.B943_FARM_TECHNICIAN, technicianPassword: 'Test-password-123!' })
      await page.goto('/app/rental-contracts/electronic/' + contract)
    }
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 940 })
      await page.getByText('Hết hạn toàn nông trại').scrollIntoViewIfNeeded()
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      await page.screenshot({ animations: 'disabled', path: testInfo.outputPath('owner-live-farm-' + width + '.png') })
      await page.getByRole('heading', { name: 'Danh sách thiết bị' }).evaluate(element => element.scrollIntoView({ block: 'start' }))
      await page.screenshot({ animations: 'disabled', path: testInfo.outputPath('owner-live-zones-' + width + '.png') })
    }
  } finally {
    await context.close()
  }
})
