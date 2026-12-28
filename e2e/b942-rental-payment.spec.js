import { expect, test } from '@playwright/test'

const root = '/api/electronic-rentals/42'
const route = '/app/rental-contracts/electronic/42'
const serial = 'FARM-UAV-GATEWAY-' + '0123456789'.repeat(8)
const device = { snapshot: { sku: 'S1', productName: 'Cảm biến', quantity: 2, monthlyRentVnd: 200_000 } }
const zones = [3, 6, 9].map((rentalMonths, index) => ({
  surveyZoneId: index + 1, name: 'Zone ' + 'ABC'[index], rentalMonths, rentalTotalVnd: 400_000 * rentalMonths, devices: [device],
}))
const startsAt = '2026-07-01T08:00:00Z'
const periods = zones.map((zone, index) => ({
  surveyZoneId: zone.surveyZoneId, startsAt, endsAt: ['2026-10-01', '2027-01-01', '2027-04-01'][index] + 'T08:00:00Z',
  maintenanceDates: index ? ['2026-10-01T08:00:00Z'] : [],
}))

for (const width of [1440, 768, 390]) {
  test('Paid sample contract layout at ' + width, async ({ page }, testInfo) => {
    await page.setViewportSize({ width, height: 940 })
    const user = { id: 1, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
    const document = { version: 1, acceptedAt: startsAt, publishedAt: startsAt, termsVersionId: 1 }
    let activated = false
    await page.addInitScript(actor => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: actor, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await page.route(/^https?:\/\/[^/]+\/api\//, async intercepted => {
      const path = new URL(intercepted.request().url()).pathname
      const data = path === '/api/auth/me' ? user : path === root ? {
        id: 42, jobId: 7, requestId: 3, acceptanceId: 12, admin: true, document,
        status: 'ACTIVATION_REQUIRED', sampleBasis: true, paymentStage: 'SUCCEEDED',
        balanceVnd: 152600, balanceVerifiedAt: startsAt, rentalVnd: 218000, depositVnd: 65400, cropFlexVnd: 0,
        snapshot: { farmName: 'Farm A', address: 'https://maps.app.goo.gl/example', customerName: 'Chủ Farm A',
          zones, surveyZones: [], farmEquipment: { rentalMonths: 2, rentalTotalVnd: 110000, devices: [device] } },
        zonePeriods: activated ? periods : [],
        ...(activated && { status: 'ACTIVE', sampleBasis: false, activatedAt: startsAt, farmEndsAt: periods.at(-1).endsAt }),
      } : path === root + '/renewals' ? { admin: true, zones: [], requests: [] }
        : path === root + '/tenant' ? { revision: 1, status: 'APPROVED', details: {
        name: 'Chủ Farm A', phone: '0900000000', email: 'contact'.repeat(6) + '@example.com', identityNumber: '••••2123', address: 'Cần Thơ',
      } } : path === root + '/document-history' ? [document] : path === root + '/payments'
        ? [{ orderCode: 12345678, amountVnd: 152600, status: 'SUCCEEDED', paidAt: startsAt }] : []
      const pagination = new URL(intercepted.request().url()).searchParams.has('page') ? { totalPages: 1 } : undefined
      await intercepted.fulfill({ json: { success: true, data, pagination } })
    })
    await page.goto(route)
    await expect(page.getByText(/Bạn không cần thanh toán lại/)).toBeVisible()
    await expect(page.getByText('#12345678')).toHaveCount(1)
    await expect(page.getByText(/Cần kết quả kiểm thử thực tế/)).toBeVisible()
    await expect(page.getByText('Thử kích hoạt lại')).toHaveCount(0)
    await expect(page.locator('.contract-terms li')).toHaveCount(zones.length)
    await expect(page.locator('.contract-terms li').first()).toContainText('3 tháng')
    await expect(page.locator('.contract-terms').getByText('Chờ kích hoạt')).toHaveCount(6)
    await expect(page.getByText(/@example.com/)).toBeVisible()
    await expect(page.getByText('Mở liên kết thanh toán')).toHaveCount(0)
    await page.locator('.contract-payment').scrollIntoViewIfNeeded()
    await page.screenshot({ animations: 'disabled', path: testInfo.outputPath('contract-' + width + '.png') })
    await page.locator('.contract-zone summary').first().click()
    await expect(page.locator('.contract-zone[open]')).toHaveCount(1)
    expect(await page.locator('.app-main').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    activated = true
    await page.reload()
    await expect(page.getByText('Ngày kích hoạt hợp đồng')).toBeVisible()
    await expect(page.locator('.contract-terms li').first()).toContainText('01/10/2026')
    await expect(page.locator('.contract-terms li').last()).toContainText('01/04/2027')
    await expect(page.locator('.contract-terms').getByText('Chờ kích hoạt')).toHaveCount(0)
  })

  test('renders balance, overdue actions, retrieval and active terms at ' + width, async ({ browser }, testInfo) => {
    let stage = 'NOT_CREATED'
    let activated = false
    let paid = false
    let cancelled = false
    let zero = false
    let cancellations = 0
    const contexts = []
    async function open(admin) {
      const context = await browser.newContext({ viewport: { width, height: 940 } })
      contexts.push(context)
      const page = await context.newPage()
      const user = { id: admin ? 1 : 2, fullName: admin ? 'Admin kiểm thử' : 'Chủ Farm A', roles: [admin ? 'FarmAdministrator' : 'FarmOwner'] }
      await page.addInitScript(actor => localStorage.setItem('smartfarm.api.session',
        JSON.stringify({ user: actor, accessToken: 'fixture', refreshToken: 'fixture' })), user)
      await page.route(/^https?:\/\/[^/]+\/api\//, async intercepted => {
        const path = new URL(intercepted.request().url()).pathname
        if (path === root + '/cancel') {
          cancellations++
          expect(intercepted.request().postDataJSON()).toEqual({ contactOutcome: 'UNREACHABLE', reason: 'Contact attempts recorded' })
          cancelled = true
        }
        if (path === root + '/checkout') stage = 'PENDING'
        if (path === root + '/activate') activated = true
        const expiresAt = new Date(Date.now() + 120_000).toISOString()
        const data = path === '/api/auth/me' ? user : path === root ? {
          id: 42, jobId: 7, acceptanceId: 12, admin, document: { version: 1, acceptedAt: startsAt },
          status: cancelled ? 'CANCELLED_AWAITING_RETRIEVAL' : activated ? 'ACTIVE' : paid ? 'ACTIVATION_REQUIRED' : 'WAITING_BALANCE',
          paymentStage: stage, canCheckout: admin && ['NOT_CREATED', 'EXPIRED', 'LINK_CREATION_FAILED'].includes(stage),
          canCancel: admin && !cancelled && stage === 'EXPIRED', balanceVnd: zero ? 0 : 5_000_000, balanceVerifiedAt: paid ? startsAt : null,
          rentalVnd: 8_000_000, depositVnd: 3_000_000, cropFlexVnd: 750_000,
          snapshot: { farmName: 'Farm A', address: 'Cần Thơ', customerName: 'Chủ Farm A', zones, surveyZones: [],
            farmEquipment: { rentalMonths: 9, rentalTotalVnd: 800_000, devices: [device] } },
          activatedAt: activated ? startsAt : null, warrantyEndsAt: '2026-07-08T08:00:00Z',
          farmEndsAt: activated ? periods.at(-1).endsAt : null, zonePeriods: activated ? periods : [],
          cancellation: admin && cancelled ? { retrievalRequestId: 42, cancelledAt: startsAt, reason: 'Contact attempts recorded',
            contactOutcome: 'UNREACHABLE', forfeitureApplies: false, financialReviewRequired: true, serials: [
              { equipmentScope: 'FARM', stockSerialId: 22, serial }, { zoneId: 1, equipmentScope: 'ZONE', stockSerialId: 23, serial: 'SENSOR-101' },
            ] } : null,
        } : path === root + '/payments' && !zero && !['NOT_CREATED', 'LINK_CREATION_FAILED'].includes(stage) ? [
          { orderCode: 69, amountVnd: 5_000_000, status: paid ? 'SUCCEEDED' : stage, checkoutUrl: 'https://checkout.invalid/69', actualLinkExpiresAt: expiresAt },
        ] : path === root + '/renewals' ? { admin, zones: [], requests: [] }
          : path === '/api/installation-acceptances/7' ? { zones: [{ id: 1, name: 'Zone A' }], devices: [] } : []
        await intercepted.fulfill({ json: { success: true, data,
          pagination: new URL(intercepted.request().url()).searchParams.has('page')
            ? { page: 1, pageSize: 20, totalPages: 1, totalItems: 0 } : undefined } })
      })
      await page.goto(route)
      return page
    }
    async function capture(page, name) {
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
      await page.screenshot({ animations: 'disabled', path: testInfo.outputPath(name + '-' + width + '.png') })
    }
    try {
      const issuer = await open(true)
      await expect(issuer.getByText('Đang chuẩn bị tạo liên kết', { exact: true })).toBeVisible()
      await expect(issuer.getByRole('button', { name: /Thanh toán tiền thuê qua PayOS|Cấp lại liên kết thanh toán/ })).toHaveCount(0)
      await capture(issuer, 'automatic-checkout')
      expect(stage).toBe('NOT_CREATED')
      stage = 'PENDING'
      await issuer.reload()
      await expect(issuer.getByRole('link', { name: 'Mở liên kết thanh toán', exact: true })).toBeVisible()
      await issuer.close()
      const owner = await open(false)
      await expect(owner.getByRole('link', { name: 'Mở liên kết thanh toán', exact: true })).toBeVisible()
      await owner.reload()
      await expect(owner.getByRole('link', { name: 'Mở liên kết thanh toán', exact: true })).toBeVisible()
      await capture(owner, 'owner-balance')
      stage = 'EXPIRED'
      await owner.reload()
      await expect(owner.getByText('Vui lòng liên hệ quản trị viên để được hỗ trợ thanh toán.')).toBeVisible()
      await expect(owner.getByRole('link', { name: 'Mở liên kết thanh toán', exact: true })).toHaveCount(0)
      await expect(owner.getByRole('button', { name: /^(?:Cấp lại liên kết thanh toán|Hủy hợp đồng)$/ })).toHaveCount(0)
      stage = 'LINK_CREATION_FAILED'
      const admin = await open(true)
      await admin.getByRole('button', { name: 'Cấp lại liên kết thanh toán', exact: true }).click()
      await expect(admin.getByRole('link', { name: 'Mở liên kết thanh toán', exact: true })).toBeVisible()
      stage = 'EXPIRED'
      await admin.reload()
      await admin.getByRole('button', { name: 'Hủy hợp đồng' }).click()
      await admin.getByLabel('Kết quả liên hệ').selectOption('UNREACHABLE')
      const confirm = admin.getByRole('button', { name: 'Xác nhận hủy' })
      await confirm.click()
      expect(cancellations).toBe(0)
      await admin.getByLabel('Lý do hủy').fill('Contact attempts recorded')
      await capture(admin, 'admin-cancel')
      await confirm.click()
      await expect(admin.getByRole('heading', { name: 'Đã hủy – Chờ thu hồi thiết bị' })).toBeVisible()
      await admin.getByText('Thiết bị dùng chung cấp nông trại · 1 thiết bị').click()
      await expect(admin.getByText(serial, { exact: true })).toBeVisible()
      await expect(admin.getByText('Cần quản trị viên xử lý tài chính.')).toBeVisible()
      await capture(admin, 'admin-retrieval')

      cancelled = false
      stage = 'SUCCEEDED'
      paid = true
      await owner.reload()
      await expect(owner.getByText(/Bạn không cần thanh toán lại/)).toBeVisible()
      await expect(owner.getByRole('link', { name: 'Mở liên kết thanh toán', exact: true })).toHaveCount(0)
      await owner.getByRole('button', { name: 'Thử kích hoạt lại' }).click()
      await expect(owner.getByText('Hết hạn toàn nông trại')).toBeVisible()
      await owner.locator('summary').getByText('Zone C', { exact: true }).click()
      await expect(owner.locator('details').filter({ has: owner.getByText('Zone C', { exact: true }) }).getByText(/Thời hạn từ.*01\/04\/2027/)).toBeVisible()
      await capture(owner, 'owner-active')

      paid = false
      activated = false
      zero = true
      stage = 'NOT_CREATED'
      await owner.reload()
      await expect(owner.getByText(/Số dư 0/)).toBeVisible()
      await expect(owner.getByRole('link', { name: 'Mở liên kết thanh toán', exact: true })).toHaveCount(0)
    } finally {
      await Promise.allSettled(contexts.map(context => context.close()))
    }
  })
}
