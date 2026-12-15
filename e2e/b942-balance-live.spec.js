import { expect, test } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'

test('checks live owner balance, administrator renewal and overdue cancellation', async ({ browser, request, baseURL }, testInfo) => {
  const contract = process.env.B942_BALANCE_CONTRACT
  const origin = process.env.E2E_API_URL
  test.skip(!/^\d+$/.test(contract ?? '') || origin !== 'http://127.0.0.1:5191', 'Requires the isolated B9.4.2 HTTP fixture.')
  await assertIsolatedApi(origin)
  const route = '/app/rental-contracts/electronic/' + contract
  const api = '/api/electronic-rentals/' + contract
  const contexts = []
  async function open(email, start = route) {
    const response = await request.post(origin + '/api/auth/login', { data: { email, password: 'Test-password-123!' } })
    expect(response.ok()).toBe(true)
    const session = (await response.json()).data
    const context = await browser.newContext({ baseURL, viewport: { width: 1440, height: 940 } })
    contexts.push(context)
    const page = await context.newPage()
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
    await page.goto(start)
    return page
  }
  async function capture(page, name) {
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 940 })
      await page.getByRole('heading', { name: /Thanh toán đợt 2/ }).scrollIntoViewIfNeeded()
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      await page.screenshot({ animations: 'disabled', path: testInfo.outputPath(name + '-' + width + '.png') })
    }
  }
  try {
    const acceptanceJob = process.env.B942_ACCEPTANCE_JOB
    const owner = await open('owner@example.com', acceptanceJob ? '/app/installation-jobs/' + acceptanceJob + '/acceptance' : '/app/rental-contracts')
    if (acceptanceJob) {
      await owner.getByRole('button', { name: 'Xác nhận nghiệm thu', exact: true }).click()
      const dialog = owner.getByRole('dialog')
      await dialog.getByRole('checkbox', { name: /đồng ý nghiệm thu/ }).check()
      await dialog.getByRole('button', { name: 'Xác nhận nghiệm thu' }).click()
      const selected = owner.getByRole('link', { name: 'Xem hợp đồng và tình trạng thanh toán' })
      await expect(selected).toHaveAttribute('href', route)
      await selected.click()
      await expect(owner.getByRole('link', { name: 'Mở liên kết thanh toán' })).toBeVisible()
    }
    const activeDeadline = (await owner.getByText(/^Hiệu lực đến/).innerText()).match(/(\d{2}:\d{2}).*(\d{2}\/\d{2}\/\d{4})/)
    expect(activeDeadline).not.toBeNull()
    const feed = owner.waitForResponse(response => {
      const url = new URL(response.url())
      return url.pathname === '/api/notifications' && url.searchParams.has('feed') && !url.searchParams.has('summary')
    })
    await owner.getByRole('button', { name: /^Thông báo/ }).click()
    const response = await feed
    expect(response.ok(), await response.text()).toBe(true)
    const items = (await response.json()).data.items
    const notification = items.find(item =>
      item.subject === 'Link thanh toán tiền thuê đã sẵn sàng' && item.navigationPath === route)
    expect(notification).toMatchObject({ status: 'UNREAD', channel: 'WEB' })
    expect(notification.message).toContain('HĐ-' + contract)
    const notice = owner.getByRole('link', { name: /Liên kết thanh toán tiền thuê đã sẵn sàng/ }).filter({ hasText: 'HĐ-' + contract })
    await expect(notice).toHaveAttribute('href', route)
    await expect(notice).toContainText('hạn ' + activeDeadline[1] + ' ' + activeDeadline[2])
    const notificationDeadline = (await notice.innerText()).match(/hạn (\d{2}:\d{2}) (\d{2}\/\d{2}\/\d{4})/)
    expect(notificationDeadline).not.toBeNull()
    await owner.getByRole('button', { name: 'Chưa đọc', exact: true }).click()
    await expect(notice).toBeVisible()
    await owner.getByRole('button', { name: 'Tất cả', exact: true }).click()
    for (const width of [1440, 768, 390]) {
      await owner.setViewportSize({ width, height: 940 })
      await expect(notice).toBeVisible()
      await owner.screenshot({ animations: 'disabled', path: testInfo.outputPath('balance-notice-' + width + '.png') })
    }
    await expect(notice).toHaveAttribute('data-unread', 'true')
    const read = owner.waitForResponse(response => response.url().endsWith('/api/notifications/' + notification.id + '/read'))
    await notice.click()
    expect((await read).ok()).toBe(true)
    await expect(owner).toHaveURL(new RegExp(route + '$'))
    const admin = await open('admin@example.com')
    const checkout = owner.getByRole('link', { name: 'Mở liên kết thanh toán' })
    await expect(checkout).toBeVisible()
    const shownDeadline = await owner.getByText(/^Hiệu lực đến/).innerText()
    expect(shownDeadline).toContain(notificationDeadline[1])
    expect(shownDeadline).toContain(notificationDeadline[2])
    await owner.screenshot({ animations: 'disabled', path: testInfo.outputPath('balance-notice-destination.png') })
    const oldLink = await checkout.getAttribute('href')
    await capture(owner, 'owner-live-balance')
    await owner.reload()
    await expect(checkout).toHaveAttribute('href', oldLink)
    await expect(checkout).toHaveCount(0, { timeout: 45_000 })
    await expect(owner.getByRole('button', { name: /Cấp lại liên kết|Hủy hợp đồng/ })).toHaveCount(0)
    await expect(owner.getByText('Vui lòng liên hệ quản trị viên để được hỗ trợ thanh toán.')).toBeVisible()

    const reconcile = admin.getByRole('button', { name: 'Kiểm tra thanh toán với PayOS' })
    const retry = admin.getByRole('button', { name: 'Cấp lại liên kết thanh toán' })
    await expect(reconcile.or(retry).first()).toBeVisible({ timeout: 45_000 })
    if (await reconcile.isVisible()) await reconcile.click()
    await retry.click()
    const newCheckout = admin.getByRole('link', { name: 'Mở liên kết thanh toán' })
    await expect(newCheckout).toBeVisible()
    expect(await newCheckout.getAttribute('href')).not.toBe(oldLink)
    await expect(newCheckout).toHaveCount(0, { timeout: 25_000 })

    await admin.getByRole('button', { name: 'Hủy hợp đồng' }).click()
    await admin.getByLabel('Kết quả liên hệ').selectOption('UNREACHABLE')
    await admin.getByRole('button', { name: 'Xác nhận hủy' }).click()
    expect(await admin.getByLabel('Lý do hủy').evaluate(input => input.validity.valueMissing)).toBe(true)
    await admin.getByLabel('Lý do hủy').fill('Customer could not be reached in the isolated test')
    await capture(admin, 'admin-live-cancellation')
    const cancellation = admin.waitForResponse(response => response.url().endsWith(api + '/cancel'))
    await admin.getByRole('button', { name: 'Xác nhận hủy' }).click()
    expect((await cancellation).ok()).toBe(true)
    await expect(admin.getByRole('heading', { name: 'Đã hủy – Chờ thu hồi thiết bị' })).toBeVisible()
    await expect(admin.getByText(/Phạm vi ghi lúc hủy · Yêu cầu #/)).toBeVisible()
    await capture(admin, 'admin-live-retrieval')
    await owner.reload()
    await expect(owner.getByRole('heading', { name: 'Đã hủy – Chờ thu hồi thiết bị' })).toBeVisible()
    await expect(owner.getByText(/Phạm vi ghi lúc hủy · Yêu cầu #/)).toHaveCount(0)
  } finally {
    await Promise.all(contexts.map(context => context.close()))
  }
})
