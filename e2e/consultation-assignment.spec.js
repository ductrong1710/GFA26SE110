import { expect, test } from '@playwright/test'

test('consultation payment layout and archive at supported widths', async ({ page }, testInfo) => {
  const user = { id: 1, fullName: 'Quản trị viên', email: 'admin@example.test', roles: ['FarmAdministrator'] }
  await page.addInitScript(user => {
    localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'test-access', refreshToken: 'test-refresh' }))
  }, user)
  const history = Array.from({ length: 50 }, (_, i) => ({
    id: i + 1, action: 'FOLLOW_UP', actorName: 'Lê Thanh Bình', status: 'IN_PROGRESS',
    createdAt: '2030-01-15T02:00:00Z', notes: `Lần liên hệ ${i + 1}: Đã trao đổi về địa điểm đặt cảm biến.`,
  }))
  await page.route(/^https?:\/\/[^/]+\/api\//, route => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/notifications' || path === '/api/farms') return route.fulfill({ json: { success: true, data: [], pagination: { totalPages: 1 } } })
    if (route.request().method() !== 'GET') return route.abort()
    const data = path === '/api/auth/me' ? user : path === '/api/consultations/1' ? {
      id: 1, customerName: 'Nguyễn Minh An', phone: '0900000000', email: 'minh.an@example.test',
      farmLocation: 'Xã Tân Phú, Đồng Tháp', serviceNeed: 'Giám sát độ ẩm đất và tưới tiêu', farmArea: 4.5,
      cropType: 'Xoài', preferredChannel: 'ON_SITE', content: 'Tôi cần tư vấn bố trí cảm biến độ ẩm đất cho hai khu vực trồng xoài.\nVườn có hai tuyến tưới độc lập.',
      status: 'IN_PROGRESS', engineerId: 4, engineerName: 'Lê Thanh Bình', createdAt: '2030-01-14T03:30:00Z',
      assignment: { id: 2, status: 'ACCEPTED', responseDeadline: '2030-01-14T08:30:00Z' }, history,
    } : path === '/api/consultations/1/site-visit' ? {
      channel: 'ON_SITE', revision: 1, payOsEnabled: true,
      current: { revision: 1, channel: 'ON_SITE', reviewStatus: 'APPROVED', paymentStatus: 'UNPAID',
        amountVnd: 418000, proposedAt: '2030-01-18T01:30:00Z', officeLabel: 'Trụ sở Đồng Tháp',
        gardenAddress: 'Xã Tân Phú, Đồng Tháp', distanceKm: 156, manualReason: page.viewportSize().width === 390 ? 'Lý do báo giá riêng. '.repeat(70) : null, mapsUrl: 'https://www.google.com/maps/search/?api=1&query=Tan+Phu',
        ...(page.viewportSize().width === 1920 ? { payOs: { status: 'PENDING', orderCode: 1001,
          checkoutUrl: 'https://pay.example.test/checkout', qrCode: 'test-qr' } } : {}) },
    } : []
    return route.fulfill({ json: { success: true, data } })
  })

  for (const [width, height] of [[390, 844], [768, 1024], [1366, 768], [1440, 900], [1920, 1080]]) {
    await page.setViewportSize({ width, height })
    await page.goto('/app/consultations/1')
    await page.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
    const checkout = page.getByRole('button', { name: 'Tạo liên kết thanh toán PayOS', exact: true })
    await expect(checkout).toBeVisible()
    if ([390, 1440].includes(width)) {
      const phase = process.env.CONSULTATION_LAYOUT_BASELINE ? 'before' : 'after'
      await page.screenshot({ path: testInfo.outputPath(`${phase}-${width}.png`) })
    }
    if (process.env.CONSULTATION_LAYOUT_BASELINE) continue
    if (width >= 1440) await expect(checkout).toBeInViewport()
    const report = page.getByRole('region', { name: 'Báo cáo chi phí và lịch khảo sát', exact: true })
    const payment = page.getByRole('region', { name: 'Thanh toán phí tư vấn tại vườn', exact: true })
    const reportBounds = await report.boundingBox()
    const paymentBounds = await payment.boundingBox()
    if (width >= 1280) {
      expect(reportBounds.y).toBeCloseTo(paymentBounds.y, 0)
      expect(reportBounds.x + reportBounds.width).toBeLessThan(paymentBounds.x)
    } else {
      expect(reportBounds.y + reportBounds.height).toBeLessThan(paymentBounds.y)
    }
    if (width === 1920) await expect(payment.getByText('Mã QR thanh toán PayOS')).toBeVisible()
    const reportDetails = report.getByRole('button', { name: 'Xem chi tiết báo cáo' })
    await reportDetails.click()
    const modal = page.getByRole('dialog', { name: 'Hồ sơ tư vấn #1 · Phiên bản 1 Báo cáo chi phí và lịch khảo sát', exact: true })
    await expect(modal.getByText('Trụ sở Đồng Tháp')).toBeVisible()
    const bounds = await modal.boundingBox()
    const expectedWidth = width === 390 ? width - 24 : width === 768 ? width * .94 : Math.min(960, width * .9)
    expect(Math.abs(bounds.width - expectedWidth)).toBeLessThan(1)
    expect(Math.abs(bounds.x - (width - bounds.width) / 2)).toBeLessThan(1)
    expect(bounds.y).toBeGreaterThanOrEqual(0)
    expect(bounds.height).toBeLessThanOrEqual(Math.min(height * .85, 850) + 1)
    await expect(page.locator('#app-main')).toHaveCSS('overflow', 'hidden')
    expect(await modal.evaluate(node => node.scrollWidth <= node.clientWidth + 1)).toBe(true)
    const groups = await modal.locator('.consultation-visit__detail-grid > section').all()
    expect(groups).toHaveLength(3)
    await expect(modal.locator('.consultation-visit__detail-grid > section > h3, .visit-report-schedule__heading > h3'))
      .toHaveText(['Địa điểm khảo sát', 'Thời gian di chuyển', 'Lịch trình công tác dự kiến'])
    const [first, second] = await Promise.all(groups.slice(0, 2).map(group => group.boundingBox()))
    if (width === 390) {
      expect(second.y).toBeGreaterThan(first.y)
      expect(await modal.locator('.consultation-visit__report-dialog-body').evaluate(node => node.scrollHeight > node.clientHeight)).toBe(true)
      await expect(modal.getByRole('button', { name: 'Đóng', exact: true })).toBeInViewport()
    } else {
      expect(first.y).toBeCloseTo(second.y, 0)
    }
    await expect(modal.getByText('156 km')).toBeVisible()
    await expect(modal.getByRole('link', { name: 'Xem trên Google Maps', exact: true })).toHaveAttribute('href', /google.com\/maps/)
    expect((await report.boundingBox()).height).toBeCloseTo(reportBounds.height, 0)
    if (width === 390) await modal.getByRole('button', { name: 'Đóng', exact: true }).click()
    else if (width === 768) await modal.getByRole('button', { name: 'Đóng hộp thoại' }).click()
    else await page.keyboard.press('Escape')
    await expect(modal).toBeHidden()
    await expect(reportDetails).toBeFocused()
    await expect(page.locator('#app-main')).toHaveCSS('overflow', 'auto')
    if (width === 390) {
      await checkout.scrollIntoViewIfNeeded()
      await page.screenshot({ path: testInfo.outputPath('after-payment-390.png') })
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
    await page.getByRole('button', { name: 'Lịch sử xử lý', exact: true }).click()
    await expect(page.getByRole('region', { name: 'Lịch sử xử lý', exact: true })
      .getByRole('heading', { name: 'Lịch sử xử lý 50', exact: true })).toBeVisible()
    const timeline = page.getByRole('region', { name: 'Bản ghi xử lý' })
    await expect(timeline.locator('.consultation-history__timeline > li')).toHaveCount(50)
    expect(await timeline.evaluate(element => element.scrollHeight <= element.clientHeight + 1)).toBe(true)
    await expect(timeline.locator('li').first()).toContainText(history.at(-1).notes)
    await expect(timeline.locator('li').last()).toContainText(history[0].notes)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  }
})

for (const width of [390, 768, 1440]) {
  test(`assignment modal fits at ${width}px, scrolls candidates, and restores focus`, async ({ page }) => {
    await page.setViewportSize({ width, height: 800 })
    const user = { id: 1, fullName: 'Admin', email: 'admin@example.com', roles: ['FarmAdministrator'] }
    let assignable = true
    let releaseDetail
    const detailReady = new Promise(resolve => { releaseDetail = resolve })
    let releaseCandidates
    const candidatesReady = new Promise(resolve => { releaseCandidates = resolve })
    const writes = []
    await page.addInitScript(user => {
      localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'test-access', refreshToken: 'test-refresh' }))
    }, user)
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const path = new URL(route.request().url()).pathname
      if (route.request().method() === 'POST') {
        expect(path).toBe('/api/consultations/42/assign')
        writes.push(route.request().postDataJSON())
        assignable = false
        return width === 390
          ? route.fulfill({ status: 409, json: { message: 'Hồ sơ đã thay đổi.' } })
          : route.fulfill({ status: 204 })
      }
      if (path === '/api/consultations/42') await detailReady
      if (path === '/api/consultations/42/assignment-candidates') await candidatesReady
      if (path === '/api/notifications' || path === '/api/farms') return route.fulfill({ json: { success: true, data: [], pagination: { totalPages: 1 } } })
      const data = path === '/api/auth/me' ? user : path === '/api/consultations/42' ? {
        id: 42, customerName: 'Khách hàng', status: 'NEW', canAssignNormally: assignable, history: [],
      } : path === '/api/consultations/42/assignment-candidates' ? Array.from({ length: 24 }, (_, index) => ({
        id: index + 2, fullName: `Kỹ sư ${index + 1}`, openCount: 0, capacity: 10, availability: 'AVAILABLE', canAssign: true,
      })) : []
      return route.fulfill({ json: { success: true, data } })
    })
    const pendingDetail = page.waitForRequest(request => new URL(request.url()).pathname === '/api/consultations/42')
    await page.goto('/app/consultations/42', { waitUntil: 'domcontentloaded' })
    const trigger = page.getByRole('button', { name: 'Phân công AE', exact: true })
    try {
      await pendingDetail
      await expect(trigger).toHaveCount(0)
    } finally {
      releaseDetail()
    }
    await trigger.click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByRole('searchbox')).toBeFocused()
    try {
      await expect(dialog.getByRole('button', { name: 'Phân công', exact: true })).toBeDisabled()
      await expect(dialog.getByRole('radio')).toHaveCount(0)
      expect(writes).toEqual([])
    } finally {
      releaseCandidates()
    }
    await expect(dialog.getByRole('radio')).toHaveCount(24)
    const bounds = await dialog.boundingBox()
    expect(bounds.x).toBeGreaterThanOrEqual(0)
    expect(bounds.x + bounds.width).toBeLessThanOrEqual(width)
    expect(bounds.y + bounds.height).toBeLessThanOrEqual(800)
    const list = dialog.getByRole('group', { name: 'Danh sách kỹ sư' })
    expect(await list.evaluate(node => node.scrollHeight > node.clientHeight)).toBe(true)
    await expect(dialog.getByRole('button', { name: 'Hủy' })).toBeInViewport()
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()
    await expect(trigger).toBeFocused()
    await trigger.click()
    await dialog.getByRole('radio').first().check()
    await dialog.getByRole('button', { name: 'Phân công', exact: true }).click()
    if (width === 390) {
      await expect(dialog.getByText('Hồ sơ đã thay đổi.')).toBeVisible()
      await expect(dialog.getByRole('button', { name: 'Phân công', exact: true })).toBeDisabled()
      await dialog.getByRole('button', { name: 'Hủy', exact: true }).click()
    }
    await expect(dialog).toBeHidden()
    await expect(trigger).toHaveCount(0)
    expect(writes).toEqual([{ engineerId: 2, expectedEngineerId: null }])
  })
}

for (const admin of [true, false]) {
  test('AE return journey and task status, admin=' + admin, async ({ page, baseURL }) => {
    const user = { id: admin ? 1 : 4, fullName: 'Kỹ sư kiểm thử', roles: [admin ? 'FarmAdministrator' : 'FarmEngineer'] }
    const base = '/api/consultations/42'
    let status = 'WAITING_RETURN'
    let legacy = false
    let approved = true
    let assignmentAllowed
    let adjustment = null
    let posts = 0
    const visit = () => ({
      processingChannel: 'ON_SITE', channel: 'ON_SITE', revision: 1, serverNow: '2030-01-18T05:30:00Z',
      current: { channel: 'ON_SITE', revision: 1, reviewStatus: 'APPROVED', scheduledAt: '2030-01-17T01:00:00Z',
        proposedAt: '2030-01-18T02:00:00Z', surveyCompletedAt: '2030-01-18T03:00:00Z', workStatus: status,
        surveyDurationMinutes: legacy ? null : 60, returnDurationSeconds: legacy ? null : 3600,
        expectedReturnAt: legacy ? null : '2030-01-18T04:00:00Z',
        returnStartedAt: legacy || status === 'WAITING_RETURN' ? null : '2030-01-18T03:30:00Z',
        returnedAt: !legacy && status === 'COMPLETED' ? '2030-01-18T05:00:00Z' : null },
    })
    await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user, accessToken: 'mock', refreshToken: 'mock' })), user)
    await page.route('**/*', async route => {
      const url = new URL(route.request().url())
      if (url.origin !== new URL(baseURL).origin) return route.abort()
      if (!url.pathname.startsWith('/api/')) return route.continue()
      const reply = data => route.fulfill({ json: { success: true, data } })
      if (route.request().method() === 'POST') {
        posts++
        expect(route.request().postDataJSON()).toMatchObject({ expectedRevision: 1 })
        expect(url.pathname).toBe(base + '/site-visit/' + (status === 'WAITING_RETURN' ? 'start-return' : 'finish-return'))
        status = status === 'WAITING_RETURN' ? 'RETURNING' : 'COMPLETED'
        return reply(visit())
      }
      return reply({
        '/api/auth/me': user,
        [base]: { id: 42, status: 'IN_PROGRESS', engineerId: 4, engineerName: 'Kỹ sư phụ trách',
          customerName: 'Khách', channel: 'ON_SITE', engineerTaskCompleted: status === 'COMPLETED' && approved,
          canAssignNormally: assignmentAllowed, rentalAdjustment: adjustment, history: [
            { id: 1, action: approved ? 'SURVEY_REPORT_APPROVED' : 'SURVEY_REPORT_SUBMITTED', status: 'IN_PROGRESS' },
            { id: 2, action: 'PROPOSAL_CREATED', status: 'IN_PROGRESS' },
          ] },
        [base + '/site-visit']: visit(),
        [base + '/proposals']: { items: [{ id: 7 }] },
        [base + '/proposals/7']: { id: 7, consultationId: 42, sourceReportId: 1, status: 'WAITING_DEPOSIT', zones: [] },
        [base + '/assignment-candidates']: [{ id: 4, fullName: 'Kỹ sư cũ', canAssign: true, openCount: 9, capacity: 10 }],
      }[url.pathname] ?? [])
    })
    await page.setViewportSize({ width: 390, height: 850 })
    await page.goto('/app/consultations/42')
    await page.getByRole('button', { name: admin ? 'Lịch khảo sát' : 'Khảo sát và báo cáo', exact: true }).click()
    const start = page.getByRole('button', { name: 'Bắt đầu quay về', exact: true })
    const finish = page.getByRole('button', { name: 'Xác nhận đã về trụ sở', exact: true })
    const confirm = () => page.getByRole('dialog').getByRole('button', { name: 'Xác nhận', exact: true }).click()
    await expect(page.getByText('Thời gian di chuyển về dự kiến', { exact: true })).toBeVisible()
    await expect(start).toHaveCount(admin ? 0 : 1)
    await expect(page.getByRole('button', { name: 'Phân công lại', exact: true })).toHaveCount(0)
    if (admin) {
      status = 'RETURNING'
      assignmentAllowed = false
      await page.reload()
      await page.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
    } else {
      await start.click()
      await confirm()
    }
    await expect(page.getByText('Thời gian đã di chuyển về', { exact: true })).toBeVisible()
    await expect(page.getByText('02:00:00', { exact: true }).first()).toBeVisible()
    await page.reload()
    if (admin) await page.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
    await expect(page.getByText('02:00:00', { exact: true }).first()).toBeVisible()
    await expect(page.getByText('Đã quá thời điểm về trụ sở dự kiến.')).toBeVisible()
    await expect(finish).toHaveCount(admin ? 0 : 1)
    for (const width of [390, 1280]) {
      await page.setViewportSize({ width, height: 850 })
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width + 1)
    }
    if (admin) {
      status = 'COMPLETED'
      await page.reload()
      await page.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
    } else {
      await finish.click()
      await confirm()
    }
    if (!admin) await expect(page.getByText('Đã hoàn thành nhiệm vụ', { exact: true })).toBeVisible()
    if (admin) {
      const summary = page.getByText('Tiến độ công tác tại vườn · Đã hoàn thành công tác', { exact: true })
      await expect(summary).toBeVisible()
      await expect(page.getByText('Tổng thời gian di chuyển về thực tế')).toBeHidden()
      await summary.click()
    }
    await expect(page.getByText('01:30:00', { exact: true }).first()).toBeVisible()
    await expect(page.getByText('Về muộn 1 giờ 0 phút 0 giây')).toBeVisible()
    await expect(finish).toHaveCount(0)
    if (!admin) {
      approved = false
      await page.reload()
      await expect(page.getByText('Đang chờ duyệt báo cáo khảo sát', { exact: true })).toBeVisible()
      await expect(page.getByText('Đã hoàn thành nhiệm vụ', { exact: true })).toHaveCount(0)
      legacy = true
      approved = true
      await page.reload()
      await expect(page.getByText('Chuyến công tác lịch sử chưa có dữ liệu theo dõi chiều về.')).toBeVisible()
      await expect(page.getByText('Chưa ghi nhận', { exact: true }).first()).toBeVisible()
      await expect(finish).toHaveCount(0)
    } else {
      adjustment = { status: 'WAITING_ASSIGNMENT' }
      await page.reload()
      await page.getByRole('button', { name: 'Phân công lại AE', exact: true }).click()
      await expect(page.getByRole('dialog')).toContainText('9/10')
    }
    expect(posts).toBe(admin ? 0 : 2)
  })
}
