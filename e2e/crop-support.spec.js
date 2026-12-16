import { completeFixtureAccount } from './account-mail.js'
import { test, expect } from '@playwright/test'

test.use({ actionTimeout: 15_000, navigationTimeout: 30_000 })

test('Owner season journal → Admin assignment → Engineer advice → follow-up → closure → review → reopen', async ({ browser, request }) => {
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION) throw new Error('Use the disposable PostgreSQL browser harness.')
  const password = process.env.SEED_ADMIN_PASSWORD
  async function post(path, body, token) {
    const response = await request.post(`${api}${path}`, { data: body, headers: token ? { Authorization: `Bearer ${token}` } : {} })
    expect(response.ok(), `${path}: ${response.status()}`).toBeTruthy()
    return (await response.json()).data
  }
  // The disposable database includes the explicitly retained sample-admin migration.
  const admin = await post('/api/auth/login', { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD })
  const inboxPath = '/api/notifications?feed=true&summary=true'
  async function unreadCount(token) {
    const response = await request.get(api + inboxPath, { headers: { Authorization: `Bearer ${token}` } })
    expect(response.ok(), 'The notification summary endpoint must be available').toBeTruthy()
    const { data } = await response.json()
    expect(data, 'The checked-out Backend must support the B9.4.2 notification feed contract')
      .toMatchObject({ items: [], unreadCount: expect.any(Number) })
    return data.unreadCount
  }
  await unreadCount(admin.accessToken)

  const suffix = Date.now()
  const owner = await post('/api/users', { email: `browser-owner-${suffix}@example.com`, fullName: 'Browser Owner', roles: ['FarmOwner'] }, admin.accessToken)
  const assigned = await post('/api/users', { email: `browser-engineer-${suffix}@example.com`, fullName: 'Browser Engineer', roles: ['FarmEngineer'] }, admin.accessToken)
  await Promise.all([owner.email, assigned.email].map(email => completeFixtureAccount(email, password)))
  const farm = await post('/api/farms', { name: 'Browser rice farm' }, admin.accessToken)
  await post(`/api/farms/${farm.id}/members`, { userId: owner.id }, admin.accessToken)
  const contexts = []
  async function login(email, loginPassword = password) {
    const context = await browser.newContext({ baseURL: 'http://127.0.0.1:5179' })
    contexts.push(context)
    const page = await context.newPage()
    await page.goto('/dang-nhap')
    await page.getByLabel('Email', { exact: true }).fill(email)
    await page.locator('input[name="password"]').fill(loginPassword)
    await page.locator('button[type="submit"]').click()
    await expect(page).toHaveURL(/\/app/)
    await page.getByRole('link', { name: 'Hỗ trợ cây trồng', exact: true }).click()
    return { context, page }
  }
  try {
    const { ownerUi, engineerUi, adminUi } = await test.step('Sign in as the owner, assigned engineer and administrator', async () => ({
      ownerUi: await login(owner.email),
      engineerUi: await login(assigned.email),
      adminUi: await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD),
    }))
    const page = ownerUi.page
    const engineer = engineerUi.page
    const adminPage = adminUi.page
    const id = await test.step('Owner records a season inspection and submits the linked crop report', async () => {
      await page.getByRole('link', { name: 'Mùa vụ', exact: true }).click()
      await page.getByRole('button', { name: 'Tạo mùa vụ', exact: true }).click()
      await page.getByRole('combobox', { name: 'Nông trại', exact: true }).selectOption(String(farm.id))
      await page.getByLabel('Tên mùa vụ', { exact: true }).fill('Browser autumn')
      await page.getByLabel('Cây trồng', { exact: true }).fill('Rice')
      await page.getByRole('button', { name: 'Lưu mùa vụ', exact: true }).click()
      await page.getByRole('button', { name: 'Ghi hoạt động', exact: true }).click()
      await page.getByLabel('Ngày thực hiện').fill(new Date().toISOString().slice(0, 10))
      await page.getByLabel('Loại hoạt động').selectOption('INSPECTION')
      await page.getByLabel('Mô tả', { exact: true }).fill('Journal inspection before crop report')
      const activity = page.waitForResponse(response => response.request().method() === 'POST' &&
        /^\/api\/crop-seasons\/\d+\/activities$/.test(new URL(response.url()).pathname))
      await page.getByRole('button', { name: 'Lưu hoạt động', exact: true }).click()
      const saved = await activity
      expect(saved.ok(), await saved.text()).toBeTruthy()
      await page.getByRole('button', { name: 'Báo cáo dấu hiệu bất thường của cây trồng', exact: true }).click()
      await expect(page.getByLabel('Cây trồng', { exact: true })).toHaveValue('Rice')
      const observed = await page.evaluate(() => {
        const at = new Date(Date.now() - 3600000)
        return new Date(at.getTime() - at.getTimezoneOffset() * 60000).toISOString().slice(0, 16)
      })
      await page.getByLabel('Thời điểm quan sát (giờ địa phương)').fill(observed)
      await page.getByLabel('Triệu chứng', { exact: true }).fill('Yellow leaves observed this morning')
      const creation = page.waitForResponse(response => response.request().method() === 'POST' &&
        new URL(response.url()).pathname === '/api/crop-condition-reports')
      await page.getByRole('button', { name: 'Gửi báo cáo cây trồng', exact: true }).click()
      const response = await creation
      expect(response.ok(), await response.text()).toBeTruthy()
      const report = (await response.json()).data
      await expect(page.getByRole('heading', { name: /(?:Báo cáo cây trồng #)/ })).toBeVisible()
      const heading = await page.getByRole('heading', { name: /(?:Báo cáo cây trồng #)/ }).innerText()
      expect(Number(heading.match(/#(\d+)/)[1])).toBe(report.id)
      return report.id
    })
    const history = rolePage => rolePage.getByRole('region', { name: `Báo cáo cây trồng #${id}`, exact: true }).getByRole('article')
    await test.step('Administrator assigns the report and records the assignment in its history', async () => {
      await adminPage.reload()
      await adminPage.getByRole('button', { name: `Mở báo cáo cây trồng #${id}` }).click()
      await adminPage.getByLabel('Kỹ sư phụ trách').selectOption(String(assigned.id))
      await adminPage.getByRole('button', { name: 'Phân công kỹ sư', exact: true }).click()
      await expect(history(adminPage).getByText('Đã phân công', { exact: true })).toBeVisible()
    })
    await test.step('Engineer requests information and the owner replies', async () => {
      await engineer.reload()
      await engineer.getByRole('button', { name: `Mở báo cáo cây trồng #${id}` }).click()
      await expect(engineer.getByText('Journal inspection before crop report', { exact: true })).toBeVisible()
      await engineer.getByLabel('Ghi chú tư vấn').fill('Please describe irrigation')
      await engineer.getByRole('button', { name: 'Yêu cầu bổ sung thông tin' }).click()
      await expect(history(engineer).getByText('Đã yêu cầu bổ sung thông tin', { exact: true })).toBeVisible()
      await page.getByRole('button', { name: 'Tải lại báo cáo' }).click()
      await page.getByLabel('Ghi chú tư vấn').fill('Watered yesterday')
      await page.getByRole('button', { name: 'Gửi thông tin bổ sung' }).click()
      await expect(page.getByLabel('Ghi chú tư vấn')).toHaveCount(0)
    })
    await test.step('Engineer recommends a survey and the owner links a care activity', async () => {
      await engineer.getByRole('button', { name: 'Tải lại báo cáo' }).click()
      await engineer.getByLabel('Ghi chú tư vấn').fill('Inspect roots and adjust irrigation after inspection')
      await engineer.getByLabel('Đề xuất khảo sát tại vườn').check()
      await engineer.getByRole('button', { name: 'Lưu đề xuất' }).click()
      await expect(history(engineer).getByText('Đã đề xuất khảo sát tại vườn.', { exact: true })).toBeVisible()
      await engineer.getByLabel('Ghi chú tư vấn').fill('Advice provided; case resolved')
      await page.getByRole('button', { name: 'Tải lại báo cáo' }).click()
      await page.getByLabel('Loại phản hồi').selectOption('ACTION_TAKEN')
      await page.getByLabel('Ghi chú tư vấn').fill('Performed follow-up care')
      await page.getByLabel('Hoạt động chăm sóc liên kết (tùy chọn)').selectOption({ index: 1 })
      const followUp = page.waitForResponse(response => response.request().method() === 'POST' &&
        new URL(response.url()).pathname === `/api/crop-condition-reports/${id}/follow-ups`)
      await page.getByRole('button', { name: 'Gửi phản hồi', exact: true }).click()
      const submitted = await followUp
      expect(submitted.ok(), await submitted.text()).toBeTruthy()
      await expect(history(page).getByText('Performed follow-up care', { exact: true })).toBeVisible()
    })
    await test.step('A stale resolve receives 409 and preserves the draft until its revision is adopted', async () => {
      const conflict = engineer.waitForResponse(response => response.request().method() === 'POST' && response.url().endsWith(`/api/crop-condition-reports/${id}/resolve`))
      await engineer.getByRole('button', { name: 'Hoàn tất xử lý báo cáo' }).click()
      expect((await conflict).status()).toBe(409)
      await expect(engineer.getByLabel('Ghi chú tư vấn')).toHaveValue('Advice provided; case resolved')
      await engineer.getByRole('button', { name: 'Tải lại báo cáo' }).click()
      await expect(engineer.getByRole('button', { name: 'Dùng phiên bản mới nhất cho bản nháp' })).toBeVisible()
      await expect(engineer.getByLabel('Ghi chú tư vấn')).toHaveValue('Advice provided; case resolved')
      await expect(engineer.getByRole('button', { name: 'Hoàn tất xử lý báo cáo' })).toBeDisabled()
      await engineer.getByRole('button', { name: 'Dùng phiên bản mới nhất cho bản nháp' }).click()
      await engineer.getByRole('button', { name: 'Hoàn tất xử lý báo cáo' }).click()
      await expect(engineer.getByRole('button', { name: 'Mở lại báo cáo và ghi lý do' })).toBeVisible()
    })
    await test.step('Owner requests review and the engineer reopens the same report', async () => {
      await page.getByRole('button', { name: 'Tải lại báo cáo' }).click()
      await expect(page.getByText('Advice provided; case resolved', { exact: true })).toBeVisible()
      await expect(page.getByText('Watered yesterday', { exact: true })).toBeVisible()
      await page.getByLabel('Ghi chú tư vấn').fill('Still no improvement')
      await page.getByRole('button', { name: 'Báo chưa cải thiện và yêu cầu xem xét' }).click()
      await expect(history(page).getByText('Đã yêu cầu xem xét', { exact: true })).toBeVisible()
      await engineer.getByRole('button', { name: 'Tải lại báo cáo' }).click()
      await engineer.getByLabel('Ghi chú tư vấn').fill('Reopening to review continued symptoms')
      await engineer.getByRole('button', { name: 'Mở lại báo cáo và ghi lý do' }).click()
      await expect(engineer.getByRole('button', { name: 'Lưu đề xuất' })).toBeVisible()
    })
    const ownerAuth = await post('/api/auth/login', { email: owner.email, password })
    await test.step('Verify the report status, unchanged season revision and documented follow-up contract', async () => {
      const detailResponse = await request.get(`${api}/api/crop-condition-reports/${id}`, { headers: { Authorization: `Bearer ${ownerAuth.accessToken}` } })
      const detail = (await detailResponse.json()).data
      expect(detail.status).toBe('IN_REVIEW')
      const seasonResponse = await request.get(`${api}/api/crop-seasons/${detail.cropSeasonId}`, { headers: { Authorization: `Bearer ${ownerAuth.accessToken}` } })
      const season = (await seasonResponse.json()).data
      expect(season.status).toBe('ACTIVE'); expect(season.revision).toBe(2)
      const swagger = await (await request.get(`${api}/swagger/v1/swagger.json`)).json()
      expect(swagger.paths['/api/crop-condition-reports/{id}/follow-ups'].post.description).toContain('NOT_IMPROVED')
    })
    await test.step('Owner reads one notification and then marks the remaining notifications as read', async () => {
      await page.reload()
      await page.getByRole('button', { name: 'Thông báo, có thông báo chưa đọc', exact: true }).click()
      const notifications = page.getByRole('region', { name: 'Thông báo', exact: true })
      await expect(notifications.getByRole('listitem').first()).toBeVisible()
      const previousUnread = await unreadCount(ownerAuth.accessToken)
      const read = page.waitForResponse(response => response.request().method() === 'PATCH' &&
        /\/api\/notifications\/\d+\/read$/.test(response.url()), { timeout: 10_000 })
      await notifications.locator('.notification-row[data-unread=true]').first().click()
      expect((await read).ok()).toBeTruthy()
      await expect.poll(() => unreadCount(ownerAuth.accessToken)).toBe(previousUnread - 1)
      await notifications.getByRole('button', { name: 'Tùy chọn thông báo' }).click()
      await expect(page.getByRole('menuitem', { name: 'Đánh dấu tất cả là đã đọc', exact: true })).toBeEnabled()
      const [bulkRead] = await Promise.all([
        page.waitForResponse(response => response.request().method() === 'PATCH' &&
          response.url().endsWith('/api/notifications/read'), { timeout: 10_000 }),
        page.getByRole('menuitem', { name: 'Đánh dấu tất cả là đã đọc', exact: true }).click(),
      ])
      expect(bulkRead.ok()).toBeTruthy()
      await expect.poll(() => unreadCount(ownerAuth.accessToken)).toBe(0)
      await expect(page.getByRole('button', { name: 'Thông báo', exact: true })).toBeVisible()
      await page.reload()
      await page.getByRole('button', { name: 'Thông báo', exact: true }).click()
      await notifications.getByRole('button', { name: 'Tùy chọn thông báo' }).click()
      await expect(page.getByRole('menuitem', { name: 'Đánh dấu tất cả là đã đọc', exact: true })).toHaveAttribute('aria-disabled', 'true')
      await expect(notifications.locator('.notification-row[data-unread=true]')).toHaveCount(0)
    })
  } finally {
    // The browser fixture also owns these contexts; teardown must preserve the failing step.
    await Promise.allSettled(contexts.map(context => context.close()))
  }
})
