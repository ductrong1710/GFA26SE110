import { completeFixtureAccount } from './account-mail.js'
import { expect, test } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'

test.use({ actionTimeout: 12000 })

test('Engineer submits route preparation time and Admin reads the report', async ({ page, browser, request }) => {
  const fixture = process.env.E2E_SITE_VISIT_UI_FIXTURE === '1'
  const api = fixture ? process.env.E2E_API_URL : process.env.CONSULTATION_DOCKER_TEST_API
  const password = fixture ? process.env.SEED_ADMIN_PASSWORD : process.env.CONSULTATION_DOCKER_TEST_PASSWORD
  test.skip(api !== (fixture ? 'http://127.0.0.1:5191' : 'http://127.0.0.1:5189') || !password,
    'Requires an isolated site-visit API with routing and PostgreSQL')
  await assertIsolatedApi(api)
  const call = async (path, data, account, method = 'POST') => {
    const response = await request.fetch(api + path, { method, data,
      headers: account ? { Authorization: 'Bearer ' + account.accessToken } : {} })
    expect(response.ok(), await response.text()).toBe(true)
    if (response.status() !== 204) return (await response.json()).data
  }
  const email = 'route-ae-' + Date.now() + '@example.test'
  // The disposable database intentionally includes the sample administrator migration.
  const admin = await call('/api/auth/login', { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD })
  const user = await call('/api/users', { email, fullName: 'AE Docker kiểm thử', roles: ['FarmEngineer'] }, admin)
  await completeFixtureAccount(email, password)
  const engineer = await call('/api/auth/login', { email, password })
  const office = await call('/api/site-visit-offices', { name: 'Đại học FPT · kiểm thử Docker',
    mapsUrl: fixture ? 'https://maps.google.com/?q=10.1,105.1' : 'https://maps.app.goo.gl/hyFbZSjY5LMg2VGz9' }, admin)
  expect(office.coordinates.isValid).toBe(true)
  const { id } = await call('/api/consultations', { customerName: 'Hồ sơ kiểm thử Docker', phone: '0901234567',
    email: 'route-farm@example.test', farmLocation: 'Thành phố Hồ Chí Minh', farmArea: 1, cropType: 'Xoài',
    serviceNeed: 'Giám sát', content: 'Kiểm thử tuyến', preferredChannel: 'ONLINE' })
  const lead = '/api/consultations/' + id
  const url = '/app/consultations/' + id
  await call(lead + '/assign', { engineerId: user.id }, admin)
  await page.addInitScript(account => {
    if (!localStorage.getItem('smartfarm.api.session')) localStorage.setItem('smartfarm.api.session', JSON.stringify(account))
  }, engineer)
  await page.route(url => ['tile.openstreetmap.org', 'services.arcgisonline.com'].includes(url.hostname), route => route.abort())
  await page.goto(url)
  await page.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
  await page.getByRole('button', { name: 'Đổi hình thức' }).click()
  await page.getByRole('radio', { name: 'Tư vấn tại vườn' }).check()
  await page.getByRole('button', { name: 'Xác nhận thay đổi' }).click()
  const current = await call(lead + '/site-visit', undefined, engineer, 'GET')
  expect(current.roadRoutingEnabled).toBe(true)
  expect(current.tariff).toMatchObject({ version: 'ROAD-40-65-100-v3', freeBelowKm: 40, firstTierThroughKm: 65 })
  const map = page.getByRole('region', { name: 'Bản đồ tuyến đường khảo sát' })
  await expect(map).toBeVisible()
  await expect(map.getByLabel('Nền bản đồ')).toHaveValue('street')
  await expect(map.getByLabel('Nền bản đồ')).toContainText('Bản đồ đường phố')
  const drivingTime = page.getByRole('term').filter({ hasText: /^Thời gian di chuyển chiều đi$/ }).locator('..').getByRole('definition')
  await expect(drivingTime).toHaveText('—')
  await expect(page.getByLabel('Quãng đường một chiều (km)', { exact: true })).toHaveCount(0)
  await page.getByLabel('Trụ sở xuất phát').selectOption(office.code)
  const link = map.getByRole('combobox', { name: 'Tìm địa chỉ hoặc liên kết Google Maps' })
  await link.fill(fixture ? 'https://maps.google.com/?q=10.25,106.75' : 'https://www.google.com/maps?q=10.808,106.713')
  let previews = 0
  page.on('request', req => { if (req.url().endsWith('/fee-preview')) previews++ })
  const routed = page.waitForResponse(response => response.url().endsWith('/fee-preview'))
  await link.press('Enter')
  const quote = (await (await routed).json()).data
  expect(quote?.status, quote?.routeError).toBe('CALCULATED')
  expect(quote.route.systemRoute.geometry.length).toBeGreaterThan(1)
  expect(quote.route.systemRoute.distanceMeters).toBe(quote.route.appliedDistanceMeters)
  expect(quote.route.systemRoute.durationSeconds).toBe(quote.route.appliedDurationSeconds)
  await expect(map.locator('.leaflet-overlay-pane path')).toHaveCount(1)
  await expect(map.locator('.visit-route-pin--a')).toHaveCount(1)
  await expect(map.locator('.visit-route-pin--b')).toHaveCount(1)
  await page.getByRole('button', { name: 'Điều chỉnh khoảng cách và thời gian' }).click()
  const adjust = page.getByRole('dialog')
  await adjust.getByLabel('Khoảng cách tham khảo (km)').fill('40')
  await adjust.getByLabel('Nguồn tham khảo').selectOption('CUSTOMER')
  await adjust.getByLabel('Lý do điều chỉnh').fill('Đối chiếu tuyến đi vào vườn')
  await adjust.getByRole('button', { name: 'Áp dụng' }).click()
  await expect(page.locator('.visit-proposal-fee .visit-route-fee__total')).toHaveText('100.000 đ')
  await expect(drivingTime).not.toHaveText('—')
  const date = new Date(Date.now() + 9 * 86400000).toISOString().slice(0, 10)
  const appointmentDate = page.getByRole('textbox', { name: 'Ngày tư vấn tại vườn dự kiến', exact: true })
  await appointmentDate.fill(date.split('-').reverse().join('/'))
  await appointmentDate.blur()
  await page.getByRole('textbox', { name: 'Giờ khảo sát', exact: true }).fill('09:30')
  await page.getByRole('textbox', { name: 'Thời gian chuẩn bị và dự phòng', exact: true }).fill('02:30')
  await page.getByRole('textbox', { name: 'Thời lượng khảo sát dự kiến', exact: true }).fill('01:00')
  const cutoff = Date.parse(date + 'T09:30+07:00') - (quote.route.systemRoute.durationSeconds + 9000) * 1000
  expect(previews).toBe(2)
  await page.getByRole('button', { name: 'Gửi báo cáo' }).click()
  await expect(page.getByRole('button', { name: 'Xem chi tiết báo cáo' })).toBeVisible()
  const submitted = await call(lead + '/site-visit', undefined, admin, 'GET')
  expect(submitted.current.preparationDurationSeconds).toBe(9000)
  expect(Date.parse(submitted.current.paymentDeadlineAt)).toBeCloseTo(cutoff, -1)
  expect(submitted.current.amountVnd).toBe(100000)
  const adminPage = await browser.newPage({ baseURL: new URL(page.url()).origin })
  await adminPage.addInitScript(account => localStorage.setItem('smartfarm.api.session', JSON.stringify(account)), admin)
  await adminPage.goto(url + '?section=visit')
  await adminPage.getByRole('button', { name: 'Xem chi tiết báo cáo' }).click()
  const dialog = adminPage.getByRole('dialog')
  await expect(dialog.getByRole('region', { name: 'Bản đồ tuyến đường khảo sát' })).toBeVisible()
  await expect(dialog.getByRole('searchbox')).toHaveCount(0)
  await expect(dialog.getByText('Chuẩn bị và dự phòng', { exact: true })).toBeVisible()
  await expect(dialog.getByText('Hạn thanh toán cuối cùng')).toBeVisible()
  await expect(dialog.getByRole('table')).toContainText('100.000 đ')
})
