import { expect, test } from '@playwright/test'

const endpoint = '/api/electronic-rentals/42'
const detail = '/app/rental-contracts/electronic/42'
for (const width of [390, 768, 1440]) {
  test('Owner submits corrected tenant details and signs after administrator approval at ' + width, async ({ browser }, testInfo) => {
    const owner = { id: 2, fullName: 'Nguyễn Văn Kiểm Thử', email: 'owner@example.test', roles: ['FarmOwner'] }
    const admin = { id: 1, fullName: 'Admin kiểm thử', email: 'admin@example.test', roles: ['FarmAdministrator'] }
    let profile = { revision: 0, status: 'DRAFT', details: { name: owner.fullName, email: owner.email, phone: '0900000000' } }
    let document = null
    const contexts = []
    async function open(user) {
      const context = await browser.newContext({ viewport: { width, height: 900 } })
      contexts.push(context)
      const page = await context.newPage()
      await page.addInitScript(actor => localStorage.setItem('smartfarm.api.session',
        JSON.stringify({ user: actor, accessToken: 'fixture', refreshToken: 'fixture' })), user)
      await page.route(/^https?:\/\/[^/]+\/api\//, route => {
        const requestUrl = new URL(route.request().url())
        const url = requestUrl.pathname
        const method = route.request().method()
        const payload = method === 'POST' ? route.request().postDataJSON() : null
        if (url === endpoint + '/tenant' && method === 'POST') {
          profile = { details: payload, revision: profile.revision + 1, status: 'PENDING' }
        } else if (url === endpoint + '/tenant/review') {
          profile = { ...profile, status: payload.approve ? 'APPROVED' : 'RETURNED', reason: payload.reason }
        } else if (url === endpoint + '/publish') {
          document = { version: 1, sha256: 'fixture-hash', publishedAt: '2026-12-05T00:00:00Z' }
        } else if (url === endpoint + '/confirm') {
          expect(payload).toEqual({ version: 1, sha256: 'fixture-hash', agreed: true })
          document = { ...document, acceptedAt: '2026-12-05T01:00:00Z' }
        }
        const data = url === '/api/auth/me' ? user : url === endpoint + '/tenant' ? profile :
          url === endpoint + '/document-history' ? (document ? [document] : []) : url === endpoint ? {
            id: 42, requestId: 8, rentalVnd: 165000, depositVnd: 49500, cropFlexVnd: 16500, balanceVnd: 115500,
            admin: user.id === 1, document, canPublish: user.id === 1 && profile.status === 'APPROVED' && !document,
            canConfirm: user.id === 2 && document && !document.acceptedAt,
            status: document?.acceptedAt ? 'WAITING_INSTALLATION' : document ? 'WAITING_SIGNATURE' : 'WAITING_TENANT_REVIEW',
            snapshot: { farmName: 'Vườn kiểm thử', customerName: owner.fullName, address: 'Cần Thơ', zones: [], surveyZones: [] }
          } : []
        return route.fulfill({ json: { success: true, data, pagination: requestUrl.searchParams.has('page')
          ? { page: 1, pageSize: 20, totalPages: 1, totalItems: 0 } : undefined } })
      })
      await page.goto(detail)
      return page
    }
    try {
      const customer = await open(owner)
      const identity = customer.getByLabel('CCCD', { exact: true })
      await identity.fill('123')
      await customer.getByLabel('Địa chỉ liên hệ').fill('Ninh Kiều, Cần Thơ')
      await customer.getByRole('button', { name: 'Gửi thông tin để kiểm tra' }).click()
      expect(await identity.evaluate(input => input.validity.patternMismatch)).toBe(true)
      await identity.fill('000000000001')
      await customer.getByRole('button', { name: 'Gửi thông tin để kiểm tra' }).click()
      await expect(customer.getByRole('status').filter({ hasText: 'Chờ quản trị viên kiểm tra' })).toBeVisible()
      const reviewer = await open(admin)
      await reviewer.getByRole('button', { name: 'Yêu cầu chỉnh sửa', exact: true }).click()
      await reviewer.getByLabel('Lý do yêu cầu chỉnh sửa').fill('Xác minh địa chỉ liên hệ.')
      await reviewer.getByRole('button', { name: 'Gửi yêu cầu chỉnh sửa' }).click()
      await expect(reviewer.getByText('Xác minh địa chỉ liên hệ.', { exact: true })).toBeVisible()
      await customer.reload()
      await expect(customer.getByText('Xác minh địa chỉ liên hệ.', { exact: true })).toBeVisible()
      await expect(customer.getByText(/result\.items is not iterable/)).toHaveCount(0)
      await customer.screenshot({ path: testInfo.outputPath('tenant-correction.png') })
      await customer.getByLabel('Địa chỉ liên hệ').fill('Bình Thủy, Cần Thơ')
      await customer.getByRole('button', { name: 'Gửi thông tin để kiểm tra' }).click()
      await expect(customer.getByRole('status').filter({ hasText: 'Chờ quản trị viên kiểm tra' })).toBeVisible()
      await reviewer.reload()
      await reviewer.getByRole('button', { name: 'Duyệt thông tin' }).click()
      await expect(reviewer.getByRole('button', { name: 'Phát hành hợp đồng' })).toBeVisible()
      await reviewer.screenshot({ path: testInfo.outputPath('tenant-admin.png') })
      await reviewer.getByRole('button', { name: /Phát hành/ }).click()
      await expect(reviewer.getByRole('heading', { name: 'Lịch sử hợp đồng' })).toBeVisible()
      await customer.reload()
      await customer.getByRole('checkbox', { name: /Tôi xác nhận đã đọc/ }).check()
      await customer.getByRole('button', { name: 'Xác nhận ký hợp đồng', exact: true }).click()
      await customer.getByRole('button', { name: 'Đồng ý và xác nhận' }).click()
      await expect(customer.getByText(/Đang chờ phân công kỹ thuật viên/)).toBeVisible()
      await customer.screenshot({ path: testInfo.outputPath('tenant-signed.png') })
    } finally {
      await Promise.allSettled(contexts.map(context => context.close()))
    }
  })
}

test('Unverified historical rates remain read-only', async ({ page }) => {
  const admin = { id: 1, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
  const path = '/api/electronic-rentals/terms'
  const version = { id: 2, company: 'SmartFarm', terms: 'Điều 1. Thiết bị\nThuê thiết bị.',
    rateBps: null, authorId: 1, createdAt: '2026-12-05T00:00:00Z' }
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), admin)
  await page.route('**/api/**', route => {
    const url = new URL(route.request().url()).pathname
    const data = url === '/api/auth/me' ? admin : url === path + '/history' ? [version]
      : url.startsWith(path) ? version : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.goto('/app/system/contract-terms')
  await page.getByRole('button', { name: 'Xem bản #2' }).click()
  await expect(page.getByRole('dialog').locator('.sf-rate')).toContainText('Chưa xác minh')
  await expect(page.getByRole('textbox')).toHaveCount(0)
})
