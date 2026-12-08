import { completeFixtureAccount } from './account-mail.js'
import { test, expect } from '@playwright/test'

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

  const owner = await post('/api/users', { email: 'browser-owner@example.com', fullName: 'Browser Owner', roles: ['FarmOwner'] }, admin.accessToken)
  const assigned = await post('/api/users', { email: 'browser-engineer@example.com', fullName: 'Browser Engineer', roles: ['FarmEngineer'] }, admin.accessToken)
  await Promise.all(['browser-owner@example.com', 'browser-engineer@example.com'].map(email => completeFixtureAccount(email, password)))
  const farm = await post('/api/farms', { name: 'Browser rice farm' }, admin.accessToken)
  await post(`/api/farms/${farm.id}/members`, { userId: owner.id }, admin.accessToken)
  async function login(email, loginPassword = password) {
    const context = await browser.newContext({ baseURL: 'http://127.0.0.1:5179' })
    const page = await context.newPage()
    await page.goto('/dang-nhap')
    await page.getByLabel('Email', { exact: true }).fill(email)
    await page.locator('input[name="password"]').fill(loginPassword)
    await page.locator('button[type="submit"]').click()
    await expect(page).toHaveURL(/\/app/)
    await page.getByRole('link', { name: 'Hỗ trợ cây trồng', exact: true }).click()
    return { context, page }
  }
  const ownerUi = await login(owner.email)
  const engineerUi = await login('browser-engineer@example.com')
  const adminUi = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  try {
    const page = ownerUi.page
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
    await page.getByRole('button', { name: 'Lưu hoạt động', exact: true }).click()
    await page.getByRole('button', { name: 'Báo tình trạng cây bất thường' }).click()
    await expect(page.getByLabel('Cây trồng', { exact: true })).toHaveValue('Rice')
    await page.getByLabel('Thời điểm phát hiện (giờ địa phương)').fill(new Date(Date.now() - 3600000).toISOString().slice(0, 16))
    await page.getByLabel('Triệu chứng', { exact: true }).fill('Yellow leaves observed this morning')
    await page.getByRole('button', { name: 'Gửi báo cáo cây trồng', exact: true }).click()
    await expect(page.getByRole('heading', { name: /(?:Báo cáo cây trồng #)/ })).toBeVisible()
    const heading = await page.getByRole('heading', { name: /(?:Báo cáo cây trồng #)/ }).innerText()
    const id = Number(heading.match(/#(\d+)/)[1])
    const adminPage = adminUi.page
    await adminPage.reload()
    await adminPage.getByRole('button', { name: `Mở báo cáo cây trồng #${id}` }).click()
    await adminPage.getByLabel('Kỹ sư phụ trách').selectOption(String(assigned.id))
    await adminPage.getByRole('button', { name: 'Phân công kỹ sư', exact: true }).click()
    await expect(adminPage.getByText('ASSIGNED', { exact: true })).toBeVisible()
    const engineer = engineerUi.page
    await engineer.reload()
    await engineer.getByRole('button', { name: `Mở báo cáo cây trồng #${id}` }).click()
    await expect(engineer.getByText('Journal inspection before crop report', { exact: true })).toBeVisible()
    await engineer.getByLabel('Nội dung tư vấn').fill('Please describe irrigation')
    await engineer.getByRole('button', { name: 'Yêu cầu bổ sung thông tin' }).click()
    await expect(engineer.getByText('INFORMATION_REQUESTED', { exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Tải lại báo cáo' }).click()
    await page.getByLabel('Nội dung tư vấn').fill('Watered yesterday')
    await page.getByRole('button', { name: 'Gửi thông tin bổ sung' }).click()
    await expect(page.getByLabel('Nội dung tư vấn')).toHaveCount(0)
    await engineer.getByRole('button', { name: 'Tải lại báo cáo' }).click()
    await engineer.getByLabel('Nội dung tư vấn').fill('Inspect roots and adjust irrigation after inspection')
    await engineer.getByLabel('Đề nghị khảo sát tại nông trại').check()
    await engineer.getByRole('button', { name: 'Lưu đề xuất' }).click()
    await expect(engineer.getByText('Đã đề nghị khảo sát tại nông trại.', { exact: true })).toBeVisible()
    await engineer.getByLabel('Nội dung tư vấn').fill('Advice provided; case resolved')
    await page.getByRole('button', { name: 'Tải lại báo cáo' }).click()
    await page.getByLabel('Loại phản hồi').selectOption('ACTION_TAKEN')
    await page.getByLabel('Nội dung tư vấn').fill('Performed follow-up care')
    await page.getByLabel('Hoạt động chăm sóc liên kết (không bắt buộc)').selectOption({ index: 1 })
    await page.getByRole('button', { name: 'Gửi phản hồi', exact: true }).click()
    await expect(page.getByText('Performed follow-up care', { exact: true })).toBeVisible()
    const conflict = engineer.waitForResponse(response => response.request().method() === 'POST' && response.url().endsWith(`/api/crop-condition-reports/${id}/resolve`))
    await engineer.getByRole('button', { name: 'Hoàn tất xử lý báo cáo' }).click()
    expect((await conflict).status()).toBe(409)
    await expect(engineer.getByLabel('Nội dung tư vấn')).toHaveValue('Advice provided; case resolved')
    await engineer.getByRole('button', { name: 'Tải lại báo cáo' }).click()
    await expect(engineer.getByRole('button', { name: 'Dùng phiên bản mới nhất cho bản nháp' })).toBeVisible()
    await expect(engineer.getByLabel('Nội dung tư vấn')).toHaveValue('Advice provided; case resolved')
    await expect(engineer.getByRole('button', { name: 'Hoàn tất xử lý báo cáo' })).toBeDisabled()
    await engineer.getByRole('button', { name: 'Dùng phiên bản mới nhất cho bản nháp' }).click()
    await engineer.getByRole('button', { name: 'Hoàn tất xử lý báo cáo' }).click()
    await expect(engineer.getByRole('button', { name: 'Mở lại báo cáo kèm lý do' })).toBeVisible()
    await page.getByRole('button', { name: 'Tải lại báo cáo' }).click()
    await expect(page.getByText('Advice provided; case resolved', { exact: true })).toBeVisible()
    await expect(page.getByText('Watered yesterday', { exact: true })).toBeVisible()
    await page.getByLabel('Nội dung tư vấn').fill('Still no improvement')
    await page.getByRole('button', { name: 'Báo chưa cải thiện / yêu cầu xem xét' }).click()
    await expect(page.getByText('REVIEW_REQUESTED', { exact: true })).toBeVisible()
    await engineer.getByRole('button', { name: 'Tải lại báo cáo' }).click()
    await engineer.getByLabel('Nội dung tư vấn').fill('Reopening to review continued symptoms')
    await engineer.getByRole('button', { name: 'Mở lại báo cáo kèm lý do' }).click()
    await expect(engineer.getByRole('button', { name: 'Lưu đề xuất' })).toBeVisible()
    const ownerAuth = await post('/api/auth/login', { email: owner.email, password })
    const detailResponse = await request.get(`${api}/api/crop-condition-reports/${id}`, { headers: { Authorization: `Bearer ${ownerAuth.accessToken}` } })
    const detail = (await detailResponse.json()).data
    expect(detail.status).toBe('IN_REVIEW')
    const seasonResponse = await request.get(`${api}/api/crop-seasons/${detail.cropSeasonId}`, { headers: { Authorization: `Bearer ${ownerAuth.accessToken}` } })
    const season = (await seasonResponse.json()).data
    expect(season.status).toBe('ACTIVE'); expect(season.revision).toBe(2)
    const swagger = await (await request.get(`${api}/swagger/v1/swagger.json`)).json()
    expect(swagger.paths['/api/crop-condition-reports/{id}/follow-ups'].post.description).toContain('NOT_IMPROVED')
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
  } finally { await ownerUi.context.close(); await engineerUi.context.close(); await adminUi.context.close() }
})
