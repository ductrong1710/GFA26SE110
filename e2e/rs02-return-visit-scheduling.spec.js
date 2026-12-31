import { expect, test } from '@playwright/test'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'
import { verifyReturnVisitSchedule } from './installation-return-visit.js'

test('Technician moves the same supplemental installation trip and keeps issued serials', async ({ browser, request, baseURL }, testInfo) => {
  const api = process.env.E2E_API_URL
  await assertIsolatedApi(api)
  expect(process.env.E2E_TEST_DATABASE).toMatch(/^farm_auth_tests_[a-f0-9]{16}$/)
  expect((await request.get(baseURL + '/api/auth/me')).headers()['x-smartfarm-test-run']).toBe(process.env.SMARTFARM_TEST_RUN_ID)
  const id = process.env.MF03_RETURN_JOB
  expect(Number(id)).toBeGreaterThan(0)
  async function login(email, password) {
    const response = await request.post(api + '/api/auth/login', { data: { email, password } })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  const technician = await login(process.env.MF03_RETURN_TECHNICIAN, 'Test-password-123!')
  const job = '/installation-jobs/' + id
  const field = job + '/field-work'
  async function read(path) {
    const response = await request.get(api + '/api' + path, { headers: { Authorization: 'Bearer ' + technician.accessToken } })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  async function open(account) {
    const page = await browser.newPage({ baseURL })
    await restrictBrowserApi(page.context(), baseURL, api)
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), account)
    return page
  }
  const adminAccount = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  if ((await read(field)).trips.length === 1) {
    const admin = await open(adminAccount)
    await verifyReturnVisitSchedule({ api, request, admin, adminAccount, technician, field, testInfo })
    await admin.close()
  }
  async function post(account, path, data) {
    const response = await request.post(api + '/api' + path, { headers: { Authorization: 'Bearer ' + account.accessToken }, data })
    expect(response.ok(), path + ' ' + response.status()).toBe(true)
  }
  const stock = job + '/stock-preparation'
  await post(technician, stock + '/quantities', { expectedRevision: (await read(field)).revision, spares: [] })
  const { report } = await read(stock)
  await post(adminAccount, '/admin/inventory/stock-requests/' + report.id + '/review',
    { expectedVersion: report.version, expectedJobRevision: (await read(field)).revision, approve: true })
  await post(technician, stock + '/receive', { expectedRevision: (await read(field)).revision, reportId: report.id, receivedInFull: true })
  const before = await read(job)
  const inventory = async () => {
    const { report, receivedAt } = await read(stock)
    expect(report.status).toBe('Approved')
    expect(receivedAt).toBeTruthy()
    return { report, receivedAt, serials: report.entries.flatMap(x => x.serials).sort() }
  }
  const issued = await inventory()
  expect(issued.serials.length).toBeGreaterThan(0)
  const page = await open(technician)
  await page.goto('/app' + job)
  const panel = page.getByRole('region', { name: 'Điều phối lịch hẹn' })
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 940 })
    await panel.scrollIntoViewIfNeeded()
    await expect(panel).toBeInViewport()
    await page.screenshot({ path: '.local/rs23-ktv-' + width + '.png', animations: 'disabled' })
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1)).toBe(true)
  }
  await panel.getByText('Hẹn lại lịch').click()
  const dialog = page.getByRole('dialog')
  const newTime = new Date(Date.parse(before.scheduledAt) + 31 * 3600000).toISOString().slice(0, 16)
  await dialog.getByLabel('Ngày giờ hẹn mới').fill(newTime)
  await dialog.getByText('Xem trước lịch').click()
  await expect(dialog.getByText('Xác nhận lịch mới')).toBeVisible()
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 940 })
    await page.screenshot({ path: '.local/rs23-ktv-preview-' + width + '.png' })
  }
  await dialog.getByText('Xác nhận lịch mới').click()
  await expect(panel.getByText(/Đã chốt lịch mới/)).toBeVisible()
  const after = await read(job)
  expect(after.schedule.tripId).toBe(before.schedule.tripId)
  expect(after.revision).toBeGreaterThan(before.revision)
  expect(Date.parse(after.scheduledAt)).toBe(Date.parse(newTime + '+07:00'))
  expect(await inventory()).toEqual(issued)
  expect((await read(field)).trips.map(t => t.number)).toEqual([1, 2])
  await page.close()
  const admin = await open(adminAccount)
  await admin.goto('/app' + job)
  await admin.getByRole('region', { name: 'Điều phối lịch hẹn' }).getByRole('button', { name: 'Phân công lại', exact: true }).click()
  const assignment = admin.getByRole('dialog', { name: 'Phân công lại kỹ thuật viên' })
  await expect(assignment).toBeVisible()
  for (const width of [1440, 390]) {
    await admin.setViewportSize({ width, height: 940 })
    expect(await assignment.evaluate(el => el.scrollWidth <= el.clientWidth + 1)).toBe(true)
    await admin.screenshot({ path: '.local/rs23-ktv-assign-' + width + '.png' })
  }
  await admin.close()
})
