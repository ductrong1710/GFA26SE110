import { expect, test } from '@playwright/test'
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { postFixtureAccount } from './account-mail'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation'

test('each role can navigate its Vietnamese workspace at desktop, tablet and phone widths', async ({ browser, request, baseURL }, testInfo) => {
  test.setTimeout(240_000)
  const api = process.env.E2E_API_URL
  await assertIsolatedApi(api)
  const marker = await request.get(baseURL + '/api/public-contacts')
  expect(marker.headers()['x-smartfarm-test-run']).toBe(process.env.SMARTFARM_TEST_RUN_ID)
  const cluster = dirname(process.env.E2E_MAILBOX)
  expect(cluster).toMatch(/postgres-[a-f0-9]{32}$/)
  const port = readFileSync(join(cluster, 'data', 'postmaster.pid'), 'utf8').split(/\r?\n/)[3]
  expect(process.env.TEST_POSTGRES_CONNECTION).toMatch(new RegExp('^Host=127\\.0\\.0\\.1;Port=' + port + ';Database=postgres;'))

  const password = process.env.SEED_ADMIN_PASSWORD
  async function login(email) {
    const response = await request.post(api + '/api/auth/login', { data: { email, password } })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  const admin = await login(process.env.SEED_ADMIN_EMAIL)
  const roles = [
    ['FarmAdministrator', 'Quản trị viên', '/app/users', 'Người dùng và vai trò'],
    ['FarmOwner', 'Chủ nông trại', '/app/device-incidents', 'Sự cố thiết bị'],
    ['FarmEngineer', 'Kỹ sư nông nghiệp', '/app/consultations', 'Công việc tư vấn được giao'],
    ['Technician', 'Kỹ thuật viên', '/app/service-jobs', 'Công việc dịch vụ'],
  ]
  for (const [role, label, route, title] of roles) {
    let session = admin
    if (role !== 'FarmAdministrator') {
      const email = 'vi-' + role.toLowerCase() + '@example.test'
      const created = await postFixtureAccount(request, api + '/api/users', {
        headers: { Authorization: 'Bearer ' + admin.accessToken },
        data: { email, password, fullName: label + ' kiểm thử', roles: [role] },
      })
      expect(created.status()).toBe(201)
      session = await login(email)
    }
    const context = await browser.newContext({ baseURL, locale: 'vi-VN' })
    try {
      await restrictBrowserApi(context, baseURL, api)
      const page = await context.newPage()
      const scheduleRequests = []
      if (role === 'FarmOwner') page.on('request', request => {
        if (new URL(request.url()).pathname === '/api/mf01/schedules') scheduleRequests.push(request.method())
      })
      await page.goto('/dang-nhap')
      await page.evaluate(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
      for (const width of [1440, 768, 390]) {
        await page.setViewportSize({ width, height: 900 })
        await page.goto('/app/dashboard')
        await expect(page.locator('html')).toHaveAttribute('lang', 'vi')
        await expect(page.getByRole('button', { name: /^Tài khoản / })).toHaveAccessibleName(new RegExp(label))
        if (role === 'Technician') {
          const work = page.getByRole('region', { name: 'Công việc của tôi' })
          await expect(work.getByRole('button', { name: 'Làm mới' })).toBeEnabled()
          await expect(work.getByText('Chưa có công việc đang mở')).toBeVisible()
          await expect(work.getByRole('alert')).toHaveCount(0)
          await expect(page.getByRole('navigation', { name: 'Danh sách theo loại công việc' }).getByRole('link')).toHaveCount(4)
          await work.getByRole('button', { name: /^Chờ tiếp nhận/ }).click()
          await expect(work.getByText('Không có phân công chờ tiếp nhận')).toBeVisible()
          await page.screenshot({ path: testInfo.outputPath('technician-dashboard-' + width + '.png'), animations: 'disabled' })
        }
        const menu = page.getByRole('button', { name: 'Mở thanh điều hướng', exact: true })
        if (await menu.isVisible()) await menu.click()
        const nav = page.locator('.app-sidebar-nav')
        await expect(nav).toBeVisible()
        await expect(nav).not.toContainText(/Workspace|Operations|Dashboard|Device incidents|Service jobs/)
        if (role === 'FarmAdministrator' || role === 'FarmOwner') {
          const search = page.locator('#app-sidebar').getByRole('searchbox')
          await search.fill('xyz-invalid')
          await expect(nav.getByRole('status')).toBeVisible()
          await search.fill(role === 'FarmAdministrator' ? 'nguoi dung' : 'su co')
          await expect(nav.getByRole('link')).toHaveCount(1)
        }
        const destination = nav.locator('a[href="' + route + '"]')
        await destination.click()
        await expect(page).toHaveURL(new RegExp(route + '$'))
        await expect(page.getByRole('heading', { name: title, exact: true }).first()).toBeVisible()
        await expect(page.getByText(/^Đang tải(?: dữ liệu)?(?:…|\.{3})$/)).toHaveCount(0)
        await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(1)
        await page.screenshot({ path: testInfo.outputPath(role + '-' + width + '.png'), animations: 'disabled' })
        if (role === 'FarmOwner') {
          const jobs = page.waitForResponse(response => new URL(response.url()).pathname === '/api/installation-jobs')
          await page.goto('/app/installation-jobs?needsAction=true')
          expect((await jobs).ok()).toBe(true)
          await expect(page.getByRole('heading', { name: 'Công việc lắp đặt' }).first()).toBeVisible()
          await expect(page.getByRole('group', { name: 'Lọc lịch công tác' })).toHaveCount(0)
          expect(scheduleRequests).toEqual([])
        }
      }
    } finally {
      await context.close()
    }
  }
})
