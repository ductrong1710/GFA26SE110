import { postFixtureAccount } from './account-mail.js'
import { expect, test } from '@playwright/test'

test('public pages and role navigation remain usable on narrow screens', async ({ browser, request }) => {
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION) throw new Error('Use the disposable PostgreSQL harness.')
  const password = process.env.SEED_ADMIN_PASSWORD
  const login = await request.post(`${api}/api/auth/login`, { data: { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD } })
  expect(login.ok()).toBeTruthy()
  const token = (await login.json()).data.accessToken
  const roles = ['FarmAdministrator', 'FarmOwner', 'Technician', 'FarmEngineer']
  for (const role of roles.slice(1)) {
    const created = await postFixtureAccount(request, `${api}/api/users`, { headers: { Authorization: `Bearer ${token}` },
      data: { email: `responsive-${role}@example.test`, fullName: `Responsive ${role}`, password, roles: [role] } })
    expect(created.ok(), `Create ${role}: ${created.status()}`).toBeTruthy()
  }
  for (const width of [390, 768]) {
    const context = await browser.newContext({ baseURL: 'http://127.0.0.1:5179', viewport: { width, height: 844 } })
    try {
      await context.route(url => url.origin !== 'http://127.0.0.1:5179', route => route.abort())
      const page = await context.newPage()
      page.setDefaultTimeout(10000)
      const fits = async () => {
        await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(1)
      }
      await page.goto('/', { waitUntil: 'domcontentloaded' })
      await expect(page.getByRole('heading', { level: 1, name: 'Hiểu đồng ruộng, chủ động canh tác.' })).toBeVisible()
      const video = page.locator('.home-hero-video')
      await expect(video).toHaveJSProperty('muted', true)
      await expect.poll(() => video.evaluate(element => element.videoWidth)).toBeGreaterThan(0)
      const header = page.locator('.home-header')
      const readProgress = () => header.evaluate(element => Number(element.style.getPropertyValue('--home-header-opacity')))
      const { headerMidpoint, headerEnd } = await page.locator('.home-hero').evaluate(element => {
        const hero = element.getBoundingClientRect()
        const heroTop = hero.top + window.scrollY
        const headerEnd = heroTop + hero.height - document.querySelector('.home-header').getBoundingClientRect().height
        return { headerMidpoint: (heroTop + hero.height * 0.6 + headerEnd) / 2, headerEnd }
      })
      await expect.poll(readProgress).toBe(0)
      await page.evaluate(top => window.scrollTo({ top, behavior: 'instant' }), headerMidpoint)
      await expect.poll(readProgress).toBeCloseTo(0.5, 1)
      await page.evaluate(top => window.scrollTo({ top, behavior: 'instant' }), headerEnd + 30)
      await expect.poll(readProgress).toBe(1)
      await expect(page.getByRole('heading', { name: 'Đọc tín hiệu từ đất.' })).toBeVisible()
      await expect(page.getByRole('table').filter({ hasText: 'Độ ẩm đất' })).toBeVisible()
      await expect(page.getByRole('heading', { name: 'Một nền tảng đa góc nhìn' })).toBeVisible()
      await expect(page.getByRole('contentinfo')).toBeVisible()
      await fits()
      for (const role of roles) {
        await context.clearCookies()
        await page.evaluate(() => { localStorage.clear(); sessionStorage.clear() })
        await page.goto('/dang-nhap')
        const admin = role === 'FarmAdministrator'
        await page.getByLabel('Email', { exact: true }).fill(admin ? process.env.SEED_ADMIN_EMAIL : `responsive-${role}@example.test`)
        await page.locator('input[name=password]').fill(password)
        await page.locator('button[type=submit]').click()
        await expect(page).toHaveURL(/\/app\/dashboard$/)
        await expect(page.getByRole('main')).toBeVisible()
        await fits()
        const menu = page.getByRole('button', { name: 'Mở thanh điều hướng', exact: true })
        await menu.click()
        const drawer = page.getByRole('dialog', { name: 'Điều hướng không gian làm việc' })
        await expect(drawer).toBeVisible()
        await page.keyboard.press('Escape')
        await expect(menu).toBeFocused()
        await expect(menu).toHaveAttribute('aria-expanded', 'false')
        await menu.click()
        const engineer = role === 'FarmEngineer'
        const owner = role === 'FarmOwner'
        if (admin || owner) await drawer.getByText(owner ? 'Lắp đặt và hợp đồng' : 'Quản lý lắp đặt', { exact: true }).click()
        await drawer.getByRole('link', { name: engineer ? 'Tư vấn' : owner ? 'Tiến độ và nghiệm thu' : 'Công việc lắp đặt', exact: true }).click()
        await expect(page).toHaveURL(engineer ? /\/app\/consultations$/ : /\/app\/installation-jobs$/)
        await expect(menu).toHaveAttribute('aria-expanded', 'false')
        await fits()
      }
    } finally { await context.close() }
  }
})

test('Admin rental deposit detail fits desktop and small screens', async ({ page, baseURL }, testInfo) => {
  await page.clock.install()
  const expiresAt = new Date(Date.now() + 3600000).toISOString()
  let detailReads = 0
  let emailSent = false
  const attempt = { id: 71, orderCode: 22, recipient: 'deposit-prospect@example.test', adminName: 'Admin kiểm thử',
    status: 'SENT', requestedAt: new Date().toISOString(), sentAt: new Date().toISOString() }
  const origin = new URL(baseURL).origin
  const user = { id: 5, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route('**/*', async route => {
    const url = new URL(route.request().url())
    if (url.origin !== origin) return route.abort()
    if (!url.pathname.startsWith('/api/')) return route.continue()
    const base = '/api/consultations/42'
    if (url.pathname === '/api/farms') return route.fulfill({ json: {
      success: true, data: [], pagination: { page: 1, totalItems: 0, totalPages: 0, pageSize: 100 },
    } })
    if (url.pathname.endsWith('/deposit-payment/email')) {
      expect(route.request().method()).toBe('POST')
      expect(Object.keys(route.request().postDataJSON()).sort()).toEqual(['confirmUncertain', 'expectedLastAttemptId', 'orderCode', 'requestId'])
      expect(route.request().postDataJSON().orderCode).toBe(22)
      expect(emailSent).toBe(false)
      emailSent = true
      return route.fulfill({ json: { success: true, data: attempt } })
    }
    expect(route.request().method()).toBe('GET')
    if (url.pathname.endsWith('/deposit-payment/details')) detailReads++
    const data = {
      '/api/auth/me': user,
      [base]: { id: 42, customerName: 'Khách thử', status: 'IN_PROGRESS', onlineReportStatus: 'Approved',
        history: [{ id: 1, action: 'PROPOSAL_CREATED', status: 'IN_PROGRESS' }] },
      [base + '/site-visit']: { channel: 'ONLINE' },
      [base + '/proposals']: { items: [{ id: 7, status: 'WAITING_DEPOSIT' }] },
      [base + '/proposals/7']: { id: 7, consultationId: 42, status: 'WAITING_DEPOSIT', sourceReportId: 1, zones: [],
        depositOverview: { paymentStatus: 'PENDING', holdStatus: 'Temporary', rateBps: 3000, rentalVnd: 165000,
          cropFlexFeeVnd: 16500, depositVnd: 49500, initialPaymentVnd: 66000, remainingVnd: 115500 } },
      [base + '/proposals/7/deposit-payment/details']: {
        currentHoldId: 2,
        depositOverview: { paymentStatus: 'PENDING', holdStatus: 'Temporary', rateBps: 3000, rentalVnd: 165000,
          cropFlexFeeVnd: 16500, depositVnd: 49500, initialPaymentVnd: 66000, remainingVnd: 115500 },
        holds: [{ id: 2, status: 'Temporary', lines: [
          { inventoryDeviceTypeId: 3, sku: 'PILOT-SENSOR-GW-01', quantity: 2 },
          { inventoryDeviceTypeId: 4, sku: 'PILOT-DHT11-01', quantity: 3 },
        ] }, { id: 1, status: 'Released', lines: [] }],
        transactions: [
          { holdId: 2, orderCode: 22, status: 'PENDING', expiresAt },
          { holdId: 1, orderCode: 11, status: 'EXPIRED' },
        ],
        currentCheckout: { orderCode: 22, checkoutUrl: 'https://payos.invalid/current', qrCode: 'payos-mock', expiresAt },
        email: { recipient: attempt.recipient, canSend: true, status: emailSent ? 'SENT' : 'NOT_SENT',
          successCount: emailSent ? 1 : 0, latest: emailSent ? attempt : null, history: emailSent ? [attempt] : [] },
      },
      [base + '/online-report']: [{ id: 1, revision: 1, status: 'Approved', content: { zones: [], surveyChannel: 'ONLINE' } }],
    }[url.pathname] ?? []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.goto('/app/consultations/42?section=survey')
  await expect(page.getByRole('navigation', { name: 'Nội dung duyệt báo cáo' })).toBeVisible()
  await expect(page).toHaveURL('/app/consultations/42?section=survey')
  await page.getByRole('button', { name: 'Lịch sử xử lý', exact: true }).click()
  const archive = page.getByRole('region', { name: 'Lịch sử xử lý', exact: true })
  await expect(archive.getByRole('region', { name: 'Bản ghi xử lý' })).toBeVisible()
  await expect(archive.locator('.consultation-history__timeline > li')).toHaveCount(1)
  await page.getByRole('button', { name: 'Phương án tư vấn', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Tóm tắt đặt cọc thuê thiết bị' })).toBeVisible()
  const paymentLink = page.getByRole('link', { name: 'Xem chi tiết thanh toán' })
  await expect(paymentLink).toHaveAttribute('href', '/app/payments/rental-deposits/42/7')
  await page.getByRole('button', { name: 'Tổng quan hồ sơ', exact: true }).click()
  for (const width of [1440, 390, 320]) {
    await page.setViewportSize({ width, height: 900 })
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width + 1)
    await expect(page.locator('[aria-current="step"]')).toContainText('Đặt cọc')
  }
  await page.getByRole('button', { name: 'Phương án tư vấn', exact: true }).click()
  await paymentLink.click()
  await expect(page).toHaveURL(/\/app\/payments\/rental-deposits\/42\/7$/)
  await expect(page.getByRole('heading', { name: 'Chi tiết thanh toán đặt cọc' })).toBeVisible()
  await expect(page.getByText('66.000 VNĐ')).toBeVisible()
  await expect(page.getByLabel('Mã QR thanh toán PayOS')).toBeVisible()
  await expect(page.getByText(/^Hiệu lực đến /)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveAttribute('href', 'https://payos.invalid/current')
  await page.getByRole('button', { name: 'Gửi email thanh toán' }).click()
  const emailDialog = page.getByRole('dialog', { name: 'Xác nhận gửi email thanh toán' })
  await expect(emailDialog.getByText('deposit-prospect@example.test')).toBeVisible()
  await expect(emailDialog.getByText('66.000 VNĐ')).toBeVisible()
  await emailDialog.getByRole('button', { name: 'Xác nhận gửi' }).click()
  await expect(page.getByRole('button', { name: 'Gửi lại email' })).toBeEnabled()
  await page.locator('summary').filter({ hasText: 'Lịch sử thanh toán và giữ kho' }).click()
  await expect(page.locator('#app-main > [role="alert"]')).toHaveCount(0)
  await expect(page.getByRole('table', { name: 'Thiết bị giữ kho' })).toContainText('PILOT-DHT11-01')
  await page.locator('.deposit-history').screenshot({ path: testInfo.outputPath('deposit-history.png') })
  await expect(page.getByText('#11', { exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Lịch sử gửi email' })).toBeVisible()
  await expect(page.getByText('Máy chủ thư đã chấp nhận', { exact: true }).last()).toBeVisible()
  await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(1)
  for (const width of [1440, 390, 320]) {
    await page.setViewportSize({ width, height: 900 })
    await page.locator('#app-main').evaluate(el => { el.scrollTop = 0 })
    await page.screenshot({ animations: 'disabled', path: testInfo.outputPath('deposit-' + width + '.png') })
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width + 1)
  }
  await page.reload()
  await expect(page.getByRole('button', { name: 'Gửi lại email' })).toBeEnabled()
  await expect(page.getByText('66.000 VNĐ')).toBeVisible()
  const beforeExpiry = detailReads
  await page.clock.fastForward(3601000)
  await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(0)
  await expect.poll(() => detailReads).toBeGreaterThan(beforeExpiry)
  await expect(page.getByText('Giữ tạm thời', { exact: true })).toBeVisible()
  await page.getByRole('link', { name: 'Xem hồ sơ tư vấn' }).click()
  await expect(page).toHaveURL(/\/app\/consultations\/42$/)
})
test('Admin payment management opens the selected rental and site visit attempts', async ({ page, baseURL }) => {
  page.setDefaultTimeout(8000)
  const origin = new URL(baseURL).origin
  const user = { id: 5, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
  const customer = { id: 42, customerName: 'Nguyễn Văn A', status: 'IN_PROGRESS', history: [] }
  const visit = { orderCode: 33, consultationId: 42, customerName: customer.customerName, paymentType: 'SITE_VISIT', status: 'SUCCEEDED', amountVnd: 100000 }
  const expired = { orderCode: 11, consultationId: 42, rentalProposalId: 7, customerName: customer.customerName,
    paymentType: 'RENTAL_DEPOSIT', status: 'EXPIRED', amountVnd: 66000 }
  const active = { ...expired, orderCode: 22, status: 'PENDING' }
  let failList = true
  let failDetails = true
  const readNotices = new Set()
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route('**/*', async route => {
    const url = new URL(route.request().url())
    if (url.origin !== origin) return route.abort()
    if (!url.pathname.startsWith('/api/')) return route.continue()
    const { pathname, searchParams } = url
    const base = '/api/consultations/42'
    if (route.request().method() === 'PATCH') {
      const id = /^\/api\/notifications\/(\d+)\/read$/.exec(pathname)?.[1]
      expect(['1', '2']).toContain(id)
      readNotices.add(Number(id))
      return route.fulfill({ status: 204 })
    }
    expect(route.request().method()).toBe('GET')
    if (pathname === '/api/payments/payos' && failList) {
      failList = false
      return route.abort('internetdisconnected')
    }
    if (pathname.endsWith('/deposit-payment/details') && failDetails) {
      failDetails = false
      return route.abort('internetdisconnected')
    }
    if (pathname === '/api/payments/payos') {
      let data = [active, expired, visit]
      if (searchParams.get('orderCode')) data = data.filter(item => item.orderCode === Number(searchParams.get('orderCode')))
      if (searchParams.get('paymentType')) data = data.filter(item => item.paymentType === searchParams.get('paymentType'))
      if (searchParams.get('status')) data = data.filter(item => item.status === searchParams.get('status'))
      if (searchParams.get('search')) data = data.filter(item => item.customerName.includes(searchParams.get('search')))
      const unfiltered = !['orderCode', 'paymentType', 'status', 'search'].some(key => searchParams.get(key))
      if (unfiltered && searchParams.get('page') === '2') data = [{ ...visit, orderCode: 44 }]
      return route.fulfill({ json: { success: true, data, pagination: {
        totalItems: unfiltered ? 4 : data.length, totalPages: unfiltered ? 2 : 1, pageSize: 3,
      } } })
    }
    const data = {
      '/api/auth/me': user,
      '/api/notifications': [
        { id: 1, subject: 'Đã tạo liên kết đặt cọc thuê thiết bị', message: 'Yêu cầu tư vấn #42. Phương án #7, giao dịch #22.', status: 'UNREAD', createdAt: '2026-11-30T08:00:00Z' },
        { id: 2, subject: 'Cần đối soát đặt cọc đến muộn', message: 'Yêu cầu tư vấn #42. Phương án #8, giao dịch #12.', status: 'UNREAD', createdAt: '2026-11-30T08:00:00Z' },
      ],
      [base]: customer,
      [base + '/site-visit']: { revision: 0, channel: 'ONLINE' },
      [base + '/proposals/7']: { id: 7, consultationId: 42, status: 'WAITING_DEPOSIT', sourceReportId: 1, zones: [] },
      [base + '/proposals/8']: { id: 8, consultationId: 42, status: 'SUPERSEDED', sourceReportId: 2, zones: [] },
      [base + '/proposals/8/deposit-payment/details']: {
        currentHoldId: null, depositOverview: { paymentStatus: 'SUPERSEDED' },
        holds: [{ id: 4, status: 'Released', lines: [] }],
        transactions: [{ ...expired, orderCode: 12, rentalProposalId: 8, holdId: 4, status: 'CANCELLED' }],
        currentCheckout: null,
      },
      [base + '/proposals/7/deposit-payment/details']: {
        currentHoldId: 2, depositOverview: { paymentStatus: 'PENDING' },
        holds: [{ id: 2, status: 'Temporary', lines: [] }, { id: 1, status: 'Released', lines: [] }],
        transactions: [{ ...active, holdId: 2, expiresAt: new Date(Date.now() + 3600000).toISOString() }, { ...expired, holdId: 1 }],
        currentCheckout: { orderCode: 22, checkoutUrl: 'https://payos.invalid/current' },
      },
    }[pathname] ?? []
    if (pathname === '/api/notifications')
      return route.fulfill({ json: { success: true, data: {
        items: searchParams.get('summary') === 'true' ? [] : data.map(item =>
          readNotices.has(item.id) ? { ...item, status: 'READ' } : item),
        unreadCount: data.length - readNotices.size, nextCursor: null,
      } } })
    return route.fulfill({ json: { success: true, data } })
  })
  await page.goto('/app/consultations/42')
  await page.getByRole('link', { name: 'Quản lý thanh toán', exact: true }).click()
  const table = page.getByRole('table', { name: 'Giao dịch thanh toán PayOS' })
  await table.getByRole('button', { name: 'Thử lại', exact: true }).click()
  await expect(table.getByRole('row')).toHaveCount(4)
  await expect(table.getByText('Phí tư vấn tại vườn')).toBeVisible()
  await expect(table.getByText('Đặt cọc thuê thiết bị')).toHaveCount(2)
  await page.getByRole('button', { name: 'Trang tiếp theo' }).click()
  await expect(table.locator('a[href$="/site-visits/42/44"]')).toBeVisible()
  await page.getByRole('button', { name: 'Trang trước' }).click()
  await expect(table.locator('a[href$="/site-visits/42/44"]')).toHaveCount(0)
  await page.getByRole('searchbox', { name: 'Tìm kiếm', exact: true }).fill('Nguyễn')
  await page.getByRole('combobox', { name: 'Trạng thái', exact: true }).selectOption('EXPIRED')
  await expect(table.getByRole('row')).toHaveCount(2)
  await expect(table.getByRole('columnheader', { name: 'Mã giao dịch' })).toHaveCount(0)
  const detail = table.getByRole('link', { name: 'Chi tiết', exact: true })
  await expect(detail).toHaveCSS('white-space', 'nowrap')
  await detail.click()
  const retryDetails = page.locator('.rental-deposit-payment').getByRole('button', { name: 'Thử lại', exact: true })
  await expect(retryDetails).toBeVisible()
  await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(0)
  await expect(page.getByText('Đã thanh toán', { exact: true })).toHaveCount(0)
  await retryDetails.click()
  await expect(page.getByRole('heading', { name: 'Giao dịch lịch sử #11' })).toBeVisible()
  await expect(page).toHaveURL(/\/rental-deposits\/42\/7\?orderCode=11$/)
  for (const name of ['Khởi tạo thanh toán', 'Thử tạo lại liên kết', 'Tiếp tục thuê',
    'Sao chép liên kết', 'Gửi email thanh toán', 'Gửi lại email', 'Hủy phương án thuê', 'Kiểm tra thanh toán với PayOS']) {
    await expect(page.getByRole('button', { name, exact: true })).toHaveCount(0)
  }
  await expect(page.getByLabel('Mã QR thanh toán PayOS')).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(0)
  await page.getByRole('link', { name: 'Quay lại quản lý thanh toán' }).click()
  await expect(page.getByRole('combobox', { name: 'Trạng thái', exact: true })).toHaveValue('EXPIRED')
  await page.getByRole('combobox', { name: 'Trạng thái', exact: true }).selectOption('')
  await page.getByRole('combobox', { name: 'Loại thanh toán', exact: true }).selectOption('SITE_VISIT')
  await expect(table.getByRole('row')).toHaveCount(2)
  await table.locator('a[href$="/site-visits/42/33"]').click()
  await expect(page).toHaveURL(/site-visits\/42\/33$/)
  await expect(page.getByRole('heading', { name: 'Chi tiết thanh toán phí tư vấn tại vườn' })).toBeVisible()
  await expect(page.getByText('33', { exact: true })).toBeVisible()
  await expect(page.locator('a[aria-current="page"][href="/app/payments"]')).toBeVisible()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await page.getByRole('link', { name: 'Xem hồ sơ tư vấn' }).click()
  await expect(page).toHaveURL(/consultations\/42\?section=visit$/)
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await page.goBack()
  await page.getByRole('link', { name: 'Quay lại danh sách thanh toán' }).click()
  await expect(page.getByRole('combobox', { name: 'Loại thanh toán', exact: true })).toHaveValue('SITE_VISIT')
  await page.setViewportSize({ width: 390, height: 900 })
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(391)
  await page.getByRole('searchbox', { name: 'Tìm kiếm', exact: true }).fill('Không có')
  await expect(table.getByText('Chưa có dữ liệu')).toBeVisible()

  await page.setViewportSize({ width: 1440, height: 900 })
  for (const order of [22, 12]) {
    const trigger = page.getByRole('button', { name: /^Thông báo/ })
    if (await trigger.getAttribute('aria-expanded') !== 'true') await trigger.click()
    const notification = page.getByRole('region', { name: 'Thông báo' }).getByRole('listitem')
      .filter({ hasText: 'giao dịch #' + order })
    await notification.getByRole('link').first().click()
    await expect(page).toHaveURL(new RegExp('/app/payments/rental-deposits/42/' + (order === 12 ? 8 : 7) + '[?]orderCode=' + order + '$'))
    if (order === 12) {
      await expect(page.getByRole('heading', { name: 'Giao dịch lịch sử #12' })).toBeVisible()
      await expect(page.getByLabel('Mã QR thanh toán PayOS')).toHaveCount(0)
      await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(0)
    }
  }
  await expect.poll(() => [...readNotices].sort()).toEqual([1, 2])
})
test('rental payment state matrix and shortage response', async ({ page, baseURL }) => {
  page.setDefaultTimeout(8000)
  const origin = new URL(baseURL).origin
  const admin = { id: 5, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
  const base = '/api/consultations/42'
  const requestStartedAt = Date.parse('2026-11-30T08:00:00Z')
  const responseReceivedAt = requestStartedAt + 15 * 60 * 1000
  await page.clock.setFixedTime(responseReceivedAt)
  const expiresAt = new Date(requestStartedAt + 48 * 3600000).toISOString()
  const states = [
    ['PENDING', 'WAITING_DEPOSIT', 'Temporary', 'Chờ thanh toán', true, true, false, false, true],
    ['FAILED', 'WAITING_DEPOSIT', 'Temporary', 'Tạo liên kết thất bại', false, true, true, false, true],
    ['RECONCILIATION_REQUIRED', 'WAITING_DEPOSIT', 'Temporary', 'Cần đối soát', false, true, false, false, false],
    ['EXPIRED', 'WAITING_CUSTOMER_RESPONSE', 'Released', 'Chờ phản hồi khách hàng', false, false, false, true, true],
    ['SUCCEEDED', 'DEPOSIT_CONFIRMED', 'Confirmed', 'Đã thanh toán', false, false, false, false, false],
    ['CANCELLED', 'CANCELLED', 'Released', 'Đã hủy phương án', false, false, false, false, false],
    ['SUPERSEDED', 'SUPERSEDED', 'Released', 'Liên kết thanh toán không còn hiệu lực', false, true, false, false, false],
  ]
  let state = states[0]
  let posts = 0
  const shortage = 'Kho không đủ DHT11 (SKU D1): cần 2, khả dụng 1, thiếu 1.'
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), admin)
  await page.route('**/*', route => {
    const url = new URL(route.request().url())
    if (url.origin !== origin) return route.abort()
    if (!url.pathname.startsWith('/api/')) return route.continue()
    const [payment, status, hold, , link] = state
    if (route.request().method() === 'POST') {
      expect(url.pathname).toBe(base + '/proposals/7/resume-rental')
      posts++
      return route.fulfill({ status: 409, json: { message: shortage } })
    }
    const data = {
      '/api/auth/me': admin,
      [base]: { id: 42, customerName: 'Khách thử', status: 'IN_PROGRESS', history: [] },
      [base + '/proposals/7']: { id: 7, status, sourceReportId: 1, zones: [] },
      [base + '/proposals/7/deposit-payment/details']: {
        depositOverview: { paymentStatus: payment, initialPaymentVnd: 66000 },
        currentHoldId: hold === 'Released' ? null : 2,
        holds: [{ id: 2, status: hold, lines: [] }],
        transactions: [{ orderCode: 22, holdId: 2, status: payment, expiresAt, amountVnd: 66000 }],
        canRequestAdjustment: ['PENDING', 'FAILED', 'EXPIRED'].includes(payment),
        email: payment === 'SUPERSEDED' ? { canSend: false, status: 'SENT', history: [
          { id: 71, orderCode: 22, status: 'SENT', recipient: 'prospect@example.test', adminName: 'Admin kiểm thử',
            requestedAt: '2026-11-30T08:00:00Z', sentAt: '2026-11-30T08:00:00Z' },
        ] } : { canSend: link, status: 'NOT_SENT' },
        currentCheckout: link ? { orderCode: 22, checkoutUrl: 'https://payos.invalid/current', qrCode: 'QR fixture', expiresAt } : null,
      },
    }[url.pathname] ?? []
    return route.fulfill({ json: { success: true, data } })
  })

  for (const item of states) {
    state = item
    const [payment, , hold, label, link, reconcile, retry, resume, cancel] = item
    await page.goto('/app/payments/rental-deposits/42/7')
    await expect(page.getByText(label, { exact: true }).first()).toBeVisible()
    await expect(page.getByRole('button', { name: 'Khởi tạo thanh toán', exact: true })).toHaveCount(0)
    await expect(page.getByText('66.000 VNĐ', { exact: true }).first()).toBeVisible()
    await expect(page.getByText({ Temporary: 'Giữ tạm thời', Released: 'Đã giải phóng kho', Confirmed: 'Đã xác nhận giữ kho' }[hold],
      { exact: true }).first()).toBeVisible()
    await expect(page.getByLabel('Mã QR thanh toán PayOS')).toHaveCount(Number(link))
    await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(Number(link))
    await expect(page.getByText(/^Còn lại /)).toHaveCount(Number(link))
    for (const [name, allowed] of [['Kiểm tra thanh toán với PayOS', reconcile], ['Thử tạo lại liên kết', retry],
      ['Cấp lại liên kết đặt cọc', resume], ['Hủy phương án thuê', cancel], ['Sao chép liên kết', link]]) {
      await expect(page.getByRole('button', { name, exact: true })).toHaveCount(Number(allowed))
    }
    await expect(page.getByRole('button', { name: 'Điều chỉnh phương án thuê' }))
      .toHaveCount(Number(['PENDING', 'FAILED', 'EXPIRED'].includes(payment)))
    const emailButton = page.getByRole('button', { name: 'Gửi email thanh toán', exact: true })
    if (payment !== 'SUPERSEDED') {
      if (link) await expect(emailButton).toBeEnabled()
      else await expect(emailButton).toBeDisabled()
    }
    if (payment === 'PENDING') await expect(page.getByText(/^Còn lại /)).toContainText('47:45:00')
    if (payment === 'SUPERSEDED') {
      await page.locator('summary').filter({ hasText: 'Lịch sử thanh toán và giữ kho' }).click()
      const history = page.getByRole('region', { name: 'Lịch sử gửi email' })
      await expect(history.getByText('Máy chủ thư đã chấp nhận')).toBeVisible()
      await expect(history.getByText('prospect@example.test')).toBeVisible()
      await expect(history.getByText(/30\/11\/2026/).first()).toBeVisible()
      await expect(page.getByRole('button', { name: 'Gửi lại email' })).toBeDisabled()
    }
    if (payment === 'EXPIRED') {
      await page.getByRole('button', { name: 'Cấp lại liên kết đặt cọc', exact: true }).click()
      await page.getByRole('dialog', { name: 'Tiếp tục thuê' }).getByRole('button', { name: 'Xác nhận tiếp tục' }).click()
      await expect(page.getByRole('alert').filter({ hasText: shortage })).toBeVisible()
      expect(posts).toBe(1)
      await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toHaveCount(0)
    }
  }
})

for (const outcome of ['success', 'shortage', 'failed', 'lost', 'retired']) {
  test('legacy deposit initialization ' + outcome, async ({ page, baseURL }) => {
    const admin = { id: 5, roles: ['FarmAdministrator'], fullName: 'Admin' }
    const base = '/api/consultations/42'
    const plan = { id: 7, status: 'WAITING_DEPOSIT', sourceReportId: 1, zones: [{ devices: [] }], rentalTotalVnd: 165000, cropFlexFeeVnd: outcome === 'retired' ? 16500 : 0 }
    let posts = 0
    let held = false
    await page.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'test', refreshToken: 'test' })), admin)
    await page.route('**/*', async route => {
      const url = new URL(route.request().url())
      if (url.origin !== new URL(baseURL).origin) return route.abort()
      if (!url.pathname.startsWith('/api/')) return route.continue()
      if (route.request().method() === 'POST') {
        expect(url.pathname).toBe(base + '/proposals/7/stock-hold')
        posts++
        if (outcome === 'shortage') return route.fulfill({ status: 409, json: { message: 'DHT11 (SKU D1): cần 2, khả dụng 1, thiếu 1.' } })
        held = true
        if (outcome === 'lost') return route.abort()
        return route.fulfill({ status: 204 })
      }
      const status = outcome === 'success' ? 'PENDING' : outcome === 'lost' ? 'RECONCILIATION_REQUIRED' : 'FAILED'
      const expiresAt = new Date(Date.now() + 172800000).toISOString()
      const data = {
        '/api/auth/me': admin, [base]: { status: 'IN_PROGRESS', history: [] },
        [base + '/proposals']: { items: [plan] }, [base + '/proposals/7']: plan,
        [base + '/online-report']: [{ id: 1, status: 'Approved' }],
        '/api/admin/rental-deposit-policies/current': { rateBps: 2500 },
        [base + '/proposals/7/deposit-payment/details']: {
          holds: held ? [{ id: 2, status: 'Temporary', lines: [] }] : [], currentHoldId: held ? 2 : null,
          transactions: held ? [{ holdId: 2, orderCode: 22, status, expiresAt }] : [],
          depositOverview: held ? { paymentStatus: status, depositVnd: 41250, initialPaymentVnd: 41250 } : null,
          currentCheckout: held && outcome === 'success' ? { orderCode: 22, checkoutUrl: 'https://payos.invalid/test', qrCode: 'qr', expiresAt } : null,
        },
      }[url.pathname] ?? []
      return route.fulfill({ json: { success: true, data } })
    })
    await page.goto('/app/payments/rental-deposits/42/7')
    const open = page.getByRole('button', { name: 'Khởi tạo thanh toán', exact: true })
    if (outcome === 'retired') {
      await expect(page.getByText(/Phương án cũ có phí CropFlex/)).toBeVisible()
      await expect(open).toHaveCount(0)
      expect(posts).toBe(0)
      return
    }
    await open.click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByText('25%', { exact: true })).toBeVisible()
    await expect(dialog.getByText('41.250 VNĐ', { exact: true })).toHaveCount(2)
    await expect(dialog.getByText(/CropFlex/)).toHaveCount(0)
    for (const width of [390, 1280]) {
      await page.setViewportSize({ width, height: 800 })
      expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth + 1 && document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    }
    await dialog.getByRole('button', { name: 'Hủy', exact: true }).click()
    expect(posts).toBe(0)
    await open.click()
    const confirm = dialog.getByRole('button', { name: 'Xác nhận khởi tạo', exact: true })
    await expect(confirm).toBeEnabled()
    await confirm.evaluate(el => { el.click(); el.click() })
    await expect(dialog).toHaveCount(0)
    if (outcome === 'shortage') {
      await expect(page.getByText(/DHT11 .*thiếu 1/)).toBeVisible()
      await expect(open).toBeVisible()
    } else {
      await expect(page.getByRole('button', { name: 'Thử tạo lại liên kết' })).toHaveCount(Number(outcome === 'failed'))
      await expect(page.getByText('41.250 VNĐ', { exact: true }).first()).toBeVisible()
      await expect(open).toHaveCount(0)
      if (outcome === 'success') {
        await expect(page.getByLabel('Mã QR thanh toán PayOS')).toBeVisible()
        await expect(page.getByText(/^Còn lại /)).toBeVisible()
        await expect(page.getByRole('link', { name: 'Mở liên kết thanh toán' })).toBeVisible()
      }
    }
    expect(posts).toBe(1)
  })
}
