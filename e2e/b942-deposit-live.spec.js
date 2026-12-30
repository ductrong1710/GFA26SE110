import { ensureRentalTemplate } from './rental-template.js'
import { readdir, readFile } from 'node:fs/promises'
import { join } from 'node:path'
import { expect, test } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'
import { publishRentalFixture } from './rental-report-flow.js'

test('shows the shared notification panel to engineers and technicians', async ({ browser, request, baseURL }, testInfo) => {
  const origin = process.env.E2E_API_URL
  test.skip(process.env.B942_STAFF_NOTICES !== '1' || origin !== 'http://127.0.0.1:5191', 'Requires the isolated notification fixture.')
  for (const role of ['engineer', 'technician']) {
    const response = await request.post(origin + '/api/auth/login', {
      data: { email: 'staff-' + role + '@example.test', password: 'Test-password-123!' },
    })
    expect(response.ok()).toBe(true)
    const session = (await response.json()).data
    const context = await browser.newContext({ baseURL })
    try {
      const page = await context.newPage()
      await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
      await page.goto('/app')
      await page.getByRole('button', { name: /^Thông báo/ }).click()
      const panel = page.getByRole('region', { name: 'Thông báo', exact: true })
      const notice = panel.getByRole('button', { name: /Nhắc kiểm tra hồ sơ/ })
      await expect(notice).toBeEnabled()
      await panel.getByRole('button', { name: 'Chưa đọc', exact: true }).click()
      for (const width of [1440, 768, 390]) {
        await page.setViewportSize({ width, height: 940 })
        expect(await panel.evaluate(el => {
          const rect = el.getBoundingClientRect()
          return rect.left >= 0 && rect.right <= innerWidth && el.scrollWidth <= el.clientWidth
        })).toBe(true)
        await page.screenshot({ animations: 'disabled', path: testInfo.outputPath(role + '-notice-' + width + '.png') })
      }
      await panel.getByRole('button', { name: 'Tùy chọn thông báo' }).click()
      await page.getByRole('menuitem', { name: 'Đánh dấu tất cả là đã đọc' }).click()
      await expect(panel.getByText('Không có thông báo chưa đọc.')).toBeVisible()
    } finally {
      await context.close()
    }
  }
})

test('approves an online rental, observes automatic checkout and retains stock on expiry', async ({ browser, request, baseURL }, testInfo) => {
  const origin = process.env.E2E_API_URL
  const fromHarness = process.env.B942_DEPOSIT_FIXTURE === '1'
  const suppliedSeeds = [process.env.B942_DEPOSIT_0, process.env.B942_DEPOSIT_1]
  test.skip(origin !== 'http://127.0.0.1:5191' ||
    (!fromHarness && !suppliedSeeds.every(value => /^\d+:\d+$/.test(value ?? ''))), 'Requires the isolated deposit fixture.')
  await assertIsolatedApi(origin)
  const login = await request.post(origin + '/api/auth/login', { data: { email: 'admin@example.com', password: 'Test-password-123!' } })
  expect(login.ok()).toBe(true)
  const session = (await login.json()).data
  const headers = { Authorization: 'Bearer ' + session.accessToken }
  await ensureRentalTemplate(request, origin, session, testInfo)
  async function seedReports() {
    const aeLogin = await request.post(origin + '/api/auth/login', {
      data: { email: 'engineer@example.com', password: 'Test-password-123!' },
    })
    expect(aeLogin.ok()).toBe(true)
    const { data: engineer } = await aeLogin.json()
    const write = async (account, path, data, method = 'POST') => {
      const response = await request.fetch(origin + '/api' + path, { method, data,
        headers: account ? { Authorization: 'Bearer ' + account.accessToken } : {} })
      expect(response.ok(), method + ' ' + path + ' ' + await response.text()).toBe(true)
      return response.status() === 204 ? null : (await response.json()).data
    }
    const read = (account, path) => write(account, path, undefined, 'GET')
    const rental = await publishRentalFixture({ admin: session, read, write, suffix: 'DEPOSIT', monthlyRent: 25000 })
    const seeds = []
    for (const index of [0, 1]) {
      const { id } = await write(null, '/consultations', { customerName: 'Khách đặt cọc ' + (index + 1),
        phone: '0901234567', email: `deposit-${index}@example.test`, farmLocation: 'Cần Thơ', farmArea: 3,
        cropType: 'Lúa', preferredChannel: 'ONLINE', serviceNeed: 'Theo dõi độ ẩm', content: 'Tư vấn tại trang trại' })
      const visit = '/consultations/' + id
      const assignment = await write(session, visit + '/assign', { engineerId: engineer.user.id })
      await write(engineer, visit + '/assignment-response', { assignmentId: assignment.assignment.id, accept: true })
      const { processingVersion } = await read(engineer, visit + '/site-visit')
      const saved = await write(engineer, visit + '/online-report/draft', {
        expectedVersion: 0, expectedProcessingVersion: processingVersion,
        content: { farmName: 'Vườn thử đặt cọc', address: 'Cần Thơ', declaredArea: 3, areaUnit: 'ha',
          crop: 'Lúa', description: 'Vườn đang canh tác', monitoringNeeds: 'Nhiệt độ và độ ẩm', verification: 'CUSTOMER',
          requestedInstallationAt: new Date(Date.now() + 7 * 86400000).toISOString(),
          boundary: { type: 'Polygon', coordinates: [[[106.8, 10.7], [106.81, 10.7], [106.8, 10.71], [106.8, 10.7]]] },
          zones: [{ key: crypto.randomUUID(), name: 'Zone A', declaredAreaHa: 1, crop: 'Lúa', growth: 'Đẻ nhánh',
            description: 'Luống thấp', cropCondition: 'Sinh trưởng tốt', power: 'GRID', notes: 'Kiểm tra theo định kỳ',
            verification: 'UNVERIFIED', rentalMonths: 3, deviceRecommendations: [{
              publicContentId: rental.product.id, quantity: 1, monthlyRentVnd: 25000, priceRevision: 2,
            }] }],
        },
      }, 'PUT')
      const submitted = await write(engineer, visit + '/online-report/submit', {
        expectedVersion: saved.version, expectedProcessingVersion: processingVersion,
      })
      seeds.push(id + ':' + submitted.id)
    }
    return seeds
  }
  const [firstSeed, secondSeed] = fromHarness ? await seedReports() : suppliedSeeds
  const context = await browser.newContext({ baseURL, viewport: { width: 1440, height: 940 } })
  const page = await context.newPage()
  await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
  async function approve(value) {
    const [id, report] = value.split(':')
    await page.goto('/app/consultations/' + id + '/survey/' + report)
    await page.getByRole('button', { name: 'Phê duyệt báo cáo' }).click()
    const approval = page.waitForResponse(response => response.url().endsWith('/online-report/review') &&
      response.request().method() === 'POST')
    await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận', exact: true }).click()
    expect((await approval).ok()).toBe(true)
    let plan
    await expect.poll(async () => {
      const result = await request.get(origin + '/api/consultations/' + id + '/proposals?page=1&pageSize=10', { headers })
      plan = (await result.json()).data?.[0]
      return plan?.id
    }).toBeTruthy()
    await page.goto('/app/payments/rental-deposits/' + id + '/' + plan.id)
    return '/api/consultations/' + id + '/proposals/' + plan.id
  }
  async function openNotice(subject, name) {
    const exactPath = new URL(page.url()).pathname
    await page.goto('/app/payments')
    await page.getByRole('button', { name: /^Thông báo/ }).click()
    const notice = page.getByRole('listitem').filter({ has: page.getByText(subject, { exact: true }) }).first()
    const destination = notice.getByRole('link', { name: new RegExp(subject, 'i') })
    await expect(destination).toHaveAttribute('href', exactPath)
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 940 })
      const panel = page.getByRole('region', { name: 'Thông báo', exact: true })
      await expect(panel).toBeVisible()
      expect(await panel.evaluate(el => {
        const rect = el.getBoundingClientRect()
        return rect.left >= 0 && rect.right <= innerWidth && el.scrollWidth <= el.clientWidth
      })).toBe(true)
      await page.screenshot({ animations: 'disabled', path: testInfo.outputPath(name + '-source-' + width + '.png') })
    }
    await page.setViewportSize({ width: 1440, height: 940 })
    if (name.includes('checkout-failed')) {
      await page.getByRole('link', { name: 'Xem tất cả thông báo' }).click()
      await expect(page).toHaveURL(/\/app\/notifications$/)
      await page.locator('.notification-page').getByRole('link', { name: new RegExp(subject, 'i') }).first().click()
    } else await destination.click()
    await expect(page).toHaveURL(new RegExp(exactPath + '$'))
    await expect(page.getByRole('heading', { name: 'Thông tin thanh toán' })).toBeVisible()
    await page.screenshot({ animations: 'disabled', path: testInfo.outputPath(name + '-destination.png') })
  }
  async function capture(name) {
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 940 })
      await page.getByRole('heading', { name: 'Thông tin thanh toán' }).scrollIntoViewIfNeeded()
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      await page.screenshot({ animations: 'disabled', path: testInfo.outputPath(name + '-' + width + '.png') })
    }
  }
  try {
    const first = await approve(firstSeed)
    const link = page.getByRole('link', { name: 'Mở liên kết thanh toán' })
    await expect(link).toBeVisible()
    const old = await link.getAttribute('href')
    await capture('admin-deposit-pending')
    await expect(page.getByText('Thiết bị vẫn được giữ', { exact: false })).toBeVisible({ timeout: 40_000 })
    await expect(link).toHaveCount(0)
    const before = await request.get(origin + first + '/deposit-payment/details', { headers })
    const retained = (await before.json()).data.currentHoldId
    expect(retained).toBeTruthy()
    await capture('admin-deposit-retained')
    if (process.env.B942_NOTICE_VERIFY === '1') {
      await openNotice('Đặt cọc hết hạn, chờ xử lý', 'deposit-expired-notice')
      await openNotice('Cần đối soát đặt cọc hết hạn', 'deposit-reconcile-notice')
      const loginOwner = await request.post(origin + '/api/auth/login', {
        data: { email: 'owner@example.com', password: 'Test-password-123!' },
      })
      expect(loginOwner.ok()).toBe(true)
      const owner = (await loginOwner.json()).data
      const denied = await request.get(origin + first + '/deposit-payment/details', {
        headers: { Authorization: 'Bearer ' + owner.accessToken },
      })
      expect(denied.status()).toBe(403)
    }
    await page.getByRole('button', { name: 'Cấp lại liên kết đặt cọc' }).click()
    await page.getByRole('button', { name: 'Xác nhận tiếp tục' }).click()
    await expect(link).toBeVisible()
    expect(await link.getAttribute('href')).not.toBe(old)
    const after = await request.get(origin + first + '/deposit-payment/details', { headers })
    expect((await after.json()).data.currentHoldId).toBe(retained)

    const second = await approve(secondSeed)
    if (process.env.B942_NOTICE_VERIFY === '1')
      await openNotice('Chưa tạo được liên kết đặt cọc thuê thiết bị', 'deposit-checkout-failed-notice')
    await expect(link).toHaveCount(0)
    await expect(page.getByText('Cần kiểm tra với PayOS trước khi thực hiện thao tác khác.')).toBeVisible()
    await page.getByRole('button', { name: 'Kiểm tra thanh toán với PayOS' }).click()
    await expect(page.getByRole('button', { name: 'Thử tạo lại liên kết' })).toBeVisible()
    await page.getByRole('button', { name: 'Thử tạo lại liên kết' }).click()
    await expect(link).toBeVisible()

    if (process.env.B942_MAILBOX) {
      const mailbox = process.env.B942_MAILBOX
      const checkoutUrl = await link.getAttribute('href')
      let message
      await expect.poll(async () => {
        const letters = await Promise.all((await readdir(mailbox)).map(async file => JSON.parse(await readFile(join(mailbox, file), 'utf8'))))
        message = letters.find(item => item.Recipient === 'deposit-1@example.test' && item.Body.includes(checkoutUrl))
        return Boolean(message)
      }).toBe(true)
      const checkoutLink = message.Body.match(/Thanh toán ngay:\s*(https:\/\/\S+)/)?.[1]
      expect(checkoutLink).toBe(checkoutUrl)
      const result = await request.get(origin + second + '/deposit-payment/details', { headers })
      const details = (await result.json()).data
      const order = details.currentCheckout
      const visitor = await browser.newContext()
      try {
        const guest = await visitor.newPage()
        await guest.route(checkoutLink, route => route.fulfill({ contentType: 'text/html', body: '<button>Pay in mock checkout</button>' }))
        await guest.goto(checkoutLink)
        expect(await guest.evaluate(() => localStorage.getItem('smartfarm.api.session'))).toBeNull()
        await guest.getByRole('button', { name: 'Pay in mock checkout' }).click()
        const webhook = await request.post(origin + '/api/payments/payos/webhook', { data: {
          Success: true, Code: '00', OrderCode: order.orderCode, Amount: details.depositOverview.initialPaymentVnd,
          PaymentLinkId: order.paymentLinkId, Reference: 'mailbox-payment', TransactionDateTime: new Date().toISOString(),
        } })
        expect(webhook.ok()).toBe(true)
        await page.reload()
        await expect(page.getByText('Đã thanh toán', { exact: true }).first()).toBeVisible()
      } finally { await visitor.close() }
    }

    const ids = first.match(/consultations\/(\d+)\/proposals\/(\d+)/)
    await page.goto('/app/payments/rental-deposits/' + ids[1] + '/' + ids[2])
    await expect(page.getByText('Thiết bị vẫn được giữ', { exact: false })).toBeVisible({ timeout: 40_000 })
    await page.getByRole('button', { name: 'Hủy phương án thuê' }).click()
    const dialog = page.getByRole('dialog')
    const confirm = dialog.getByRole('button', { name: 'Xác nhận hủy' })
    await expect(confirm).toBeDisabled()
    await dialog.getByLabel('Lý do hủy').fill('Customer declined after the deposit link expired')
    await dialog.getByRole('checkbox').check()
    await confirm.click()
    await expect(page.getByText('Đã hủy phương án thuê.', { exact: true })).toBeVisible()
    const closed = await request.get(origin + first + '/deposit-payment/details', { headers })
    const released = (await closed.json()).data
    expect(released.currentHoldId).toBeNull()
    expect(released.holds.find(hold => hold.id === retained).status).toBe('Released')
  } finally {
    await context.close()
  }
})
