import { expect, test } from '@playwright/test'

test.use({ actionTimeout: 8000 })

for (const width of [390, 1440]) {
  test('survey context, draft and withdrawal at ' + width, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 4, fullName: 'Kỹ sư thử nghiệm', email: 'ae@example.test', roles: ['FarmEngineer'] }
    await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user, accessToken: 'test', refreshToken: 'test' })), user)
    let withdrawn = false
    let attempts = 0
    const reason = 'Khách muốn trao đổi trực tuyến'
    const proposal = { revision: 1, channel: 'ON_SITE', reviewStatus: 'PENDING', proposedAt: '2030-01-17T01:30:00Z',
      amountVnd: 100000, paymentStatus: 'UNPAID', gardenAddress: 'Đồng Tháp' }
    const lead = id => ({ id, customerName: id === 42 ? 'Nguyễn Minh An' : 'Trần Thanh Hà', farmLocation: 'Đồng Tháp',
      preferredChannel: 'ON_SITE', channel: withdrawn && id === 42 ? 'ONLINE' : 'ON_SITE', engineerId: 4, status: 'IN_PROGRESS',
      history: withdrawn && id === 42 ? [{ id: 10, action: 'FOLLOW_UP', contactResult: 'SITE_VISIT_WITHDRAWN',
        notes: 'Phiên bản 1 (PENDING): ' + reason, createdAt: '2029-01-01T01:00:00Z' }] : [] })
    function visit(id) {
      return { revision: id === 42 ? 1 : 0, processingVersion: withdrawn && id === 42 ? 1 : 0,
        channel: lead(id).channel, processingChannel: lead(id).channel, canChangeProcessingChannel: true,
        current: id !== 42 ? null : withdrawn ? { ...proposal, reviewStatus: 'WITHDRAWN' } : proposal, offices: [], history: [] }
    }
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const request = route.request()
      const path = new URL(request.url()).pathname
      const match = path.match(/^\/api\/consultations\/(42|43)(?:\/(.+))?$/)
      if (request.method() === 'PUT') {
        expect(path).toBe('/api/consultations/42/channel')
        expect(request.postDataJSON()).toEqual({ channel: 'ONLINE', expectedRevision: 1, expectedProcessingVersion: 0, reason })
        if (++attempts === 1) return route.fulfill({ status: 409, json: { success: false, message: 'Cần đối soát giao dịch PayOS.' } })
        withdrawn = true
        return route.fulfill({ json: { success: true, data: visit(42) } })
      }
      const data = path === '/api/auth/me' ? user : path === '/api/consultations' ? [lead(42), lead(43)] : !match ? []
        : match[2] === 'site-visit' ? visit(Number(match[1])) : match[2] ? [] : lead(Number(match[1]))
      const paging = path === '/api/consultations' ? { pagination: { page: 1, pageSize: 20, totalItems: 2, totalPages: 1 } } : {}
      return route.fulfill({ json: { success: true, data, ...paging } })
    })

    await page.goto('/app/consultations/43?section=visit')
    const notes = page.getByLabel('Ghi chú địa chỉ cụ thể', { exact: false })
    await notes.fill('Gặp chủ vườn tại cổng')
    await page.getByRole('button', { name: 'Thông tin yêu cầu', exact: true }).click()
    await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
    await expect(notes).toHaveValue('Gặp chủ vườn tại cổng')
    await page.getByRole('link', { name: 'Công việc được giao', exact: true }).click()
    await expect(page.getByRole('dialog', { name: 'Đề xuất chưa lưu' })).toBeVisible()
    await page.getByRole('button', { name: 'Rời hồ sơ' }).click()
    await page.getByRole('row').filter({ hasText: 'Nguyễn Minh An' }).getByRole('link', { name: 'Chi tiết', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'Công việc tư vấn', exact: true })).toBeVisible()
    await expect(page.getByRole('navigation', { name: 'Đường dẫn', exact: true }).getByText('Công việc tư vấn #42', { exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
    const channel = page.getByRole('region', { name: 'Hình thức tư vấn', exact: true })
    for (const label of ['Hình thức khách hàng yêu cầu ban đầu', 'Hình thức tư vấn hiện tại']) {
      const fact = channel.locator('dl > div').filter({ has: page.getByText(label, { exact: true }) })
      await expect(fact.locator('dd')).toHaveText('Tại vườn')
    }
    await expect(notes).toHaveCount(0)

    await page.getByRole('button', { name: 'Đổi hình thức' }).click()
    await page.getByRole('radio', { name: 'Tư vấn trực tuyến' }).check()
    const confirm = page.getByRole('button', { name: 'Xác nhận thay đổi' })
    await expect(confirm).toBeDisabled()
    await page.getByLabel('Lý do thu hồi', { exact: false }).fill(reason)
    await confirm.click()
    await expect(page.getByRole('dialog').getByRole('alert')).toContainText('Cần đối soát giao dịch PayOS')
    await expect(page.getByLabel('Lý do thu hồi', { exact: false })).toHaveValue(reason)
    await confirm.click()
    await expect(page.getByText('Đã thu hồi', { exact: true })).toBeVisible()
    await expect(page.getByText(reason, { exact: false })).toBeVisible()
    await page.getByRole('button', { name: 'Khảo sát và báo cáo' }).click()
    await expect(page).toHaveURL(/section=survey/)
    await page.reload()
    await expect(page.getByRole('button', { name: 'Khảo sát và báo cáo' })).toHaveAttribute('aria-pressed', 'true')
    await expect(page.getByRole('heading', { name: 'Báo cáo tư vấn trực tuyến' })).toBeVisible()
    await page.goto('/app/consultations/42/survey/77')
    await expect(page.getByText('Không tìm thấy báo cáo trong yêu cầu tư vấn này.')).toBeVisible()
    await page.getByRole('link', { name: /Quay lại chi tiết yêu cầu/ }).click()
    await expect(page).toHaveURL(/consultations\/42\?section=survey$/)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}

test('FarmOwner keeps list page and gets a warning before leaving a new request', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  const user = { id: 5, fullName: 'Chủ vườn thử nghiệm', email: 'owner@example.test', roles: ['FarmOwner'] }
  const request = { id: 61, status: 'NEW', farmLocation: 'Vườn phía nam', preferredChannel: 'ONLINE' }
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
    const url = new URL(route.request().url())
    const path = url.pathname
    const data = path === '/api/auth/me' ? user : path.endsWith('/new-garden/contact') ? { ...user, phone: '0900000000' }
      : path.endsWith('/my/61') ? request : path.endsWith('/consultations/my') ? [request] : []
    const paging = path.endsWith('/consultations/my')
      ? { pagination: { page: Number(url.searchParams.get('page')), totalPages: 2, pageSize: 20, totalItems: 21 } } : {}
    return route.fulfill({ json: { success: true, data, ...paging } })
  })
  await page.goto('/app/my-consultations?page=2')
  await page.getByRole('link', { name: '#61' }).click()
  const breadcrumb = page.getByRole('navigation', { name: 'Đường dẫn' })
  await expect(breadcrumb.getByText('Chi tiết tư vấn #61')).toBeVisible()
  await expect(page.getByText(request.farmLocation, { exact: true })).toBeVisible()
  await breadcrumb.getByRole('link', { name: 'Lịch sử tư vấn' }).click()
  await expect(page).toHaveURL(/my-consultations\?page=2$/)
  await page.getByRole('link', { name: 'Tạo yêu cầu', exact: true }).click()
  await expect(page.getByLabel('Số điện thoại')).toHaveValue('0900000000')
  await page.getByLabel('Vị trí vườn').fill('Địa chỉ chưa gửi')
  await breadcrumb.getByRole('link', { name: 'Gửi yêu cầu' }).click()
  const dialog = page.getByRole('dialog', { name: 'Yêu cầu chưa gửi' })
  await expect(dialog).toBeVisible()
  await dialog.getByRole('button', { name: 'Tiếp tục nhập' }).click()
  await expect(page.getByLabel('Vị trí vườn')).toHaveValue('Địa chỉ chưa gửi')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
})
