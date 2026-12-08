import { expect, test } from '@playwright/test'

test.use({
  trace: 'on',
  launchOptions: { executablePath: process.env.E2E_BROWSER_EXECUTABLE, ignoreDefaultArgs: ['--hide-scrollbars'] },
})

for (const role of ['admin', 'engineer', 'technician', 'owner']) {
  test(`loads the ${role} inbox in cursor pages without scrolling the workspace`, async ({ page, request }, testInfo) => {
    test.setTimeout(100_000)
    const origin = process.env.E2E_API_URL
    test.skip(process.env.B942_SCROLL_VERIFY !== '1' || origin !== 'http://127.0.0.1:5191', 'Requires the isolated inbox fixture.')
    const login = await request.post(origin + '/api/auth/login', {
      data: { email: 'scroll-' + role + '@example.test', password: 'Test-password-123!' },
    })
    expect(login.ok()).toBe(true)
    const session = (await login.json()).data
    const headers = { Authorization: 'Bearer ' + session.accessToken }
    const inbox = origin + '/api/notifications?feed=true'
    const sizes = []
    let loads = 0
    let rejectNext = false
    let holdNext = false
    let resumeNext
    page.on('response', async response => {
      const url = new URL(response.url())
      if (url.pathname !== '/api/notifications' || url.searchParams.get('summary') === 'true' ||
          url.searchParams.get('unreadOnly') === 'true' || !response.ok()) return
      const body = await response.json().catch(() => null)
      if (body) sizes.push(body.data.items.length)
    })
    await page.route('**/api/notifications?*', async route => {
      const url = new URL(route.request().url())
      if (!url.searchParams.has('beforeId')) return route.continue()
      loads++
      if (rejectNext) {
        rejectNext = false
        return route.abort()
      }
      const response = await route.fetch()
      if (holdNext) {
        holdNext = false
        await new Promise(resolve => { resumeNext = resolve })
      } else if (role === 'admin') {
        await new Promise(resolve => setTimeout(resolve, 600))
      }
      await route.fulfill({ response }).catch(() => {})
    })
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
    await page.setViewportSize({ width: 1440, height: 900 })
    await page.goto('/app')
    const trigger = page.getByRole('button', { name: /^Thông báo/ })
    await trigger.click()
    const panel = page.getByRole('region', { name: 'Thông báo', exact: true })
    const list = panel.getByRole('group', { name: 'Danh sách thông báo' })
    const rows = list.getByRole('listitem')
    const heading = panel.getByRole('heading', { name: 'Thông báo' })
    const all = panel.getByRole('button', { name: 'Tất cả', exact: true })
    const unread = panel.getByRole('button', { name: 'Chưa đọc', exact: true })
    const options = panel.getByRole('button', { name: 'Tùy chọn thông báo' })
    await expect(rows).toHaveCount(10)
    await expect.poll(() => sizes.slice()).toEqual([10])
    const summary = (await (await request.get(inbox + '&summary=true', { headers })).json()).data
    expect(summary.unreadCount).toBe(28)
    await expect(rows.first()).toContainText('22:31 ngày 05/12/2026')
    await expect(rows.first()).toContainText('115.500 ₫')
    await expect(rows.first()).not.toContainText(/\/api\/|Mở hồ sơ:/)
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 900 })
      const box = await panel.boundingBox()
      expect(box.x).toBeGreaterThanOrEqual(0)
      expect(box.x + box.width).toBeLessThanOrEqual(width + 1)
      expect(box.y + box.height).toBeLessThanOrEqual(900)
      expect(await list.evaluate(el => el.scrollHeight > el.clientHeight)).toBe(true)
      await page.screenshot({ path: testInfo.outputPath(role + '-inbox-' + width + '.png'), animations: 'disabled' })
    }
    const scrollDown = () => list.evaluate(el => { el.scrollTop = el.scrollHeight })
    const layout = async () => [(await heading.boundingBox()).y, (await all.boundingBox()).y, (await options.boundingBox()).y]
    if (role === 'admin') {
      const created = await request.post(origin + '/api/consultations', { data: {
        customerName: 'Khách kiểm thử thông báo', phone: '0901234567', email: 'scroll-customer@example.test',
        farmLocation: 'Cần Thơ', farmArea: 3, cropType: 'Cà phê', preferredChannel: 'ONLINE',
        serviceNeed: 'Theo dõi độ ẩm', content: 'Trang trại cần tư vấn quản lý độ ẩm',
      } })
      expect(created.ok()).toBe(true)
      const updated = await request.get(inbox + '&summary=true', { headers })
      expect((await updated.json()).data.unreadCount).toBe(29)
    }
    const background = () => page.evaluate(() => [window.scrollY, document.querySelector('main')?.scrollTop ?? 0])
    const outside = await background()
    const footer = panel.getByRole('link', { name: 'Xem tất cả thông báo' })
    if (role === 'admin' && page.context().browser()?.browserType().name() === 'chromium') {
      await page.setViewportSize({ width: 1440, height: 900 })
      const fixed = async () => [...await layout(), (await footer.boundingBox()).y]
      const desktopControls = await fixed()
      const scrollbar = await list.evaluate(el => {
        const bounds = el.getBoundingClientRect()
        return {
          width: el.offsetWidth - el.clientWidth,
          x: bounds.right - 4,
          y: bounds.top + 18,
        }
      })
      expect(scrollbar.width).toBe(8)
      await page.mouse.move(scrollbar.x, scrollbar.y)
      await page.mouse.down()
      await page.mouse.move(scrollbar.x, scrollbar.y + 25, { steps: 6 })
      await page.mouse.up()
      await expect.poll(() => list.evaluate(el => el.scrollTop)).toBeGreaterThan(0)
      expect(await fixed()).toEqual(desktopControls)
      const afterDrag = await list.evaluate(el => el.scrollTop)
      await list.hover()
      await page.mouse.wheel(0, 75)
      await expect.poll(() => list.evaluate(el => el.scrollTop)).toBeGreaterThan(afterDrag)
      expect(await fixed()).toEqual(desktopControls)
      await list.evaluate(el => { el.scrollTop = 0 })
      await page.setViewportSize({ width: 390, height: 900 })
      const touch = await page.context().newCDPSession(page)
      const mobile = await list.boundingBox()
      const mobileControls = await fixed()
      try {
        await touch.send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 1 })
        const x = Math.round(mobile.x + mobile.width / 2)
        const y = Math.round(mobile.y + mobile.height / 2)
        await touch.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y }] })
        for (const distance of [20, 40, 60, 80, 100, 120]) {
          await touch.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x, y: y - distance }] })
          await page.evaluate(() => new Promise(resolve => requestAnimationFrame(resolve)))
        }
        await touch.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] })
        await expect.poll(() => list.evaluate(el => el.scrollTop)).toBeGreaterThan(0)
        expect(await fixed()).toEqual(mobileControls)
        expect(await background()).toEqual(outside)
        await page.screenshot({ path: testInfo.outputPath('admin-inbox-touch-390.png') })
      } finally {
        await touch.send('Emulation.setTouchEmulationEnabled', { enabled: false })
        await touch.detach()
      }
    }
    const before = await layout()
    await scrollDown()
    if (role === 'admin') {
      await expect(panel.getByRole('status', { name: 'Đang tải thêm thông báo' })).toBeVisible()
      await scrollDown()
      await page.screenshot({ path: testInfo.outputPath('admin-skeleton-390.png') })
    }
    await expect(rows).toHaveCount(20)
    expect(await list.evaluate(el => el.scrollTop)).toBeGreaterThan(0)
    expect(await layout()).toEqual(before)
    expect(await background()).toEqual(outside)
    if (role === 'admin') {
      await page.screenshot({ path: testInfo.outputPath('admin-appended-390.png') })
      rejectNext = true
      await scrollDown()
      await expect(panel.getByRole('alert')).toContainText('Không tải được thông báo tiếp theo.')
      await expect(rows).toHaveCount(20)
      await panel.getByRole('button', { name: 'Thử lại' }).click()
    } else await scrollDown()
    await expect(rows).toHaveCount(30)
    await scrollDown()
    await expect(rows).toHaveCount(35)
    await expect.poll(() => sizes.slice()).toEqual([10, 10, 10, 5])
    if (role === 'admin') await expect(rows.getByText('Yêu cầu tư vấn mới', { exact: true })).toHaveCount(0)
    expect(await rows.locator('strong').allTextContents()).toEqual(
      Array.from({ length: 35 }, (_, index) => expect.stringMatching(new RegExp(' #' + (35 - index) + '$'))))
    await scrollDown()
    await expect(panel.getByRole('status').filter({ hasText: 'Bạn đã xem hết thông báo' })).toBeVisible()
    const finished = loads
    await list.hover()
    await page.mouse.wheel(0, 500)
    expect(loads).toBe(finished)
    expect(await background()).toEqual(outside)
    await page.screenshot({ path: testInfo.outputPath(role + '-end-390.png') })

    await unread.click()
    await expect(rows).toHaveCount(10)
    if (role === 'admin') await expect(rows.first()).toContainText('Yêu cầu tư vấn mới')
    // Consultation notices navigate; use the first in-place read action to keep this cursor page open.
    const firstUnread = rows.getByRole('button').first()
    await firstUnread.click()
    await expect(rows).toHaveCount(9)
    if (role === 'admin') {
      holdNext = true
      await scrollDown()
      await expect.poll(() => Boolean(resumeNext)).toBe(true)
      await all.click()
      await expect(rows).toHaveCount(10)
      resumeNext()
      await expect(all).toHaveAttribute('aria-pressed', 'true')
    }


    await all.click()
    await expect(rows).toHaveCount(10)
    await panel.getByRole('link', { name: 'Xem tất cả thông báo' }).click()
    await expect(page).toHaveURL(/\/app\/notifications$/)
    await page.reload()
    await expect(page.getByRole('navigation', { name: 'Đường dẫn' })).toContainText('Thông báo')
    const full = page.locator('.notification-page')
    const fullRows = full.getByRole('listitem')
    const search = full.getByRole('searchbox', { name: 'Tìm kiếm thông báo' }).or(full.getByRole('textbox', { name: 'Tìm kiếm thông báo' }))
    await expect(fullRows).toHaveCount(10)
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 900 })
      const box = await full.boundingBox()
      expect(box.x + box.width).toBeLessThanOrEqual(width)
      await page.screenshot({ path: testInfo.outputPath(role + '-notification-page-' + width + '.png'), animations: 'disabled' })
    }

    await full.getByRole('button', { name: 'Đánh dấu tất cả đã đọc', exact: true }).click()
    await expect(trigger).toHaveAccessibleName('Thông báo')
    await expect(fullRows).toHaveCount(10)
    const remaining = await request.get(inbox + '&summary=true', { headers })
    expect((await remaining.json()).data.unreadCount).toBe(0)

    const scrollPage = () => page.locator('.app-main').evaluate(el => { el.scrollTop = el.scrollHeight })
    await scrollPage()
    if (role === 'admin') {
      const skeleton = full.getByRole('status', { name: 'Đang tải thêm thông báo' })
      await expect(skeleton).toBeVisible()
      await scrollPage()
      await page.screenshot({ path: testInfo.outputPath('page-skeleton-390.png') })
    }
    await expect(fullRows).toHaveCount(20)
    expect(await page.locator('.app-main').evaluate(el => el.scrollTop)).toBeGreaterThan(0)
    await scrollPage()
    await expect(fullRows).toHaveCount(30)
    if (role === 'admin') rejectNext = true
    await scrollPage()
    if (role === 'admin') {
      await expect(full.getByRole('alert')).toContainText('Không tải được thông báo tiếp theo.')
      await expect(fullRows).toHaveCount(30)
      await full.getByRole('button', { name: 'Thử lại' }).click()
    }
    await expect(fullRows).toHaveCount(role === 'admin' ? 36 : 35)
    await expect(full.getByText('Bạn đã xem hết thông báo')).toBeVisible()
    expect(new Set(await fullRows.locator('strong').allTextContents()).size).toBe(role === 'admin' ? 36 : 35)

    for (const term of ['nghiem thu ho so #6', 'Nghiệm thu hồ sơ #6']) {
      const query = page.waitForResponse(response => {
        const url = new URL(response.url())
        return url.pathname === '/api/notifications' && url.searchParams.get('term') === term && response.ok()
      })
      await search.fill(term)
      await query
      await expect(fullRows).toHaveCount(1)
      await expect(fullRows.first()).toContainText('Nghiệm thu hồ sơ #6')
    }
    await full.getByRole('combobox', { name: 'Nhóm nghiệp vụ' }).click()
    await page.getByText('Lắp đặt', { exact: true }).last().click()
    await expect(fullRows).toHaveCount(1)
    const rowMenu = full.getByRole('button', { name: 'Tùy chọn Nghiệm thu hồ sơ #6' })
    await rowMenu.click()
    await page.screenshot({ path: testInfo.outputPath(role + '-page-filter-menu-390.png'), animations: 'disabled' })
    await page.getByRole('menuitem', { name: 'Đánh dấu chưa đọc' }).click()
    await expect(page).toHaveURL(/\/app\/notifications$/)
    await expect(trigger).toHaveAccessibleName('Thông báo, có thông báo chưa đọc')
    if (role === 'admin') {
      await trigger.click()
      await unread.click()
      await expect(rows).toHaveCount(1)
      expect(await list.evaluate(el => el.scrollHeight === el.clientHeight && el.offsetWidth === el.clientWidth)).toBe(true)
      await page.screenshot({ path: testInfo.outputPath('admin-inbox-short-390.png') })
      await trigger.click()
    }
    await full.getByText('Chưa đọc (1)', { exact: true }).click()
    await expect(fullRows).toHaveCount(1)
    await expect(fullRows.first()).toContainText('Nghiệm thu hồ sơ #6')
    await full.getByRole('button', { name: 'Đánh dấu tất cả đã đọc', exact: true }).click()
    await expect(full.getByText('Không tìm thấy thông báo phù hợp.')).toBeVisible()
    await expect(trigger).toHaveAccessibleName('Thông báo')

  })
}
