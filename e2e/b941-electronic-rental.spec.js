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

for (const width of [390, 768, 1440]) {
  test('Administrator stages and explicitly approves new rental terms at ' + width, async ({ page }, testInfo) => {
    await page.setViewportSize({ width, height: 900 })
    const admin = { id: 1, fullName: 'Admin kiểm thử', email: 'admin@example.test', roles: ['FarmAdministrator'] }
    const termsPath = '/api/electronic-rentals/terms'
    const revised = 'Điều 1. Thuê thiết bị và bàn giao\n\nHai bên xác nhận danh mục thiết bị.'
    const original = { id: 11, company: 'SmartFarm kiểm thử', address: 'Cần Thơ', taxId: '0000000000',
      representative: 'Đại diện kiểm thử', contact: 'test@example.test', terms: 'Điều 1. Thuê thiết bị\n\nThiết bị theo phương án thuê.',
      authorId: 1, createdAt: '2026-12-05T00:00:00Z' }
    let current = original
    const edits = []
    let invalid = true
    await page.addInitScript(actor => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: actor, accessToken: 'fixture', refreshToken: 'fixture' })), admin)
    await page.route(/^https?:\/\/[^/]+\/api\//, route => {
      const url = new URL(route.request().url())
      const path = url.pathname
      let data = []
      if (path === '/api/auth/me') data = admin
      if (path === termsPath) {
        if (route.request().method() === 'POST') {
          const { expectedVersion, ...body } = route.request().postDataJSON()
          if (invalid) {
            invalid = false
            return route.fulfill({ status: 400, json: { success: false, message: 'Dữ liệu chưa hợp lệ.',
              errors: [{ field: 'contact', message: 'Cần nhập thông tin liên hệ.' }] } })
          }
          edits.push({ expectedVersion, ...body })
          current = { ...current, ...body, id: current.id + 1 }
          data = current.id
        } else data = current
      }
      if (path === termsPath + '/template') return route.fulfill({ status: 404, body: '' })
      if (path === termsPath + '/history') data = current === original ? [original] : [current, original]
      const pagination = path === '/api/notifications' || url.searchParams.has('page')
        ? { page: 1, pageSize: 20, totalPages: 1, totalItems: 0 } : undefined
      return route.fulfill({ json: { success: true, data, pagination } })
    })
    await page.goto('/app/system/contract-terms')
    const create = page.getByRole('button', { name: 'Tạo phiên bản mới' })
    const edit = page.getByRole('button', { name: 'Chỉnh sửa', exact: true })
    const cancel = page.getByRole('button', { name: 'Hủy', exact: true })
    const draft = page.getByRole('textbox', { name: 'Điều khoản đã được phê duyệt' })
    await expect(create).toBeVisible()
    expect((await create.boundingBox()).y).toBe((await edit.boundingBox()).y)
    await page.screenshot({ path: testInfo.outputPath('terms-actions.png') })
    await create.click()
    await expect(page.getByRole('heading', { name: 'Tạo phiên bản điều khoản mới' })).toBeVisible()
    await expect(draft).toHaveValue('')
    await expect(page.locator('#terms-count')).toHaveText('0 / 32.000 ký tự')
    await expect(page.getByRole('button', { name: 'Lưu phiên bản mới' })).toBeDisabled()
    await expect(page.locator('.rental-terms-section')).toHaveCount(0)
    await draft.fill('Nội dung mới')
    await expect(page.locator('#terms-count')).toHaveText('12 / 32.000 ký tự')
    page.once('dialog', dialog => dialog.dismiss())
    await cancel.click()
    await expect(draft).toHaveValue('Nội dung mới')
    page.once('dialog', dialog => dialog.accept())
    await cancel.click()
    await edit.click()
    await expect(page.getByRole('heading', { name: 'Chỉnh sửa điều khoản hiện hành' })).toBeVisible()
    await expect(draft).toHaveValue(original.terms)
    await draft.fill(revised)
    await page.getByRole('link', { name: /Thông tin doanh nghiệp Thông tin pháp lý/ }).click()
    await expect(page.getByLabel('Tên doanh nghiệp')).toHaveValue(original.company)
    await page.getByRole('navigation', { name: 'Cấu hình hợp đồng' }).getByRole('link', { name: /Điều khoản hợp đồng/ }).click()
    await expect(draft).toHaveValue(revised)
    page.once('dialog', dialog => dialog.accept())
    await cancel.click()
    await create.click()
    await expect(draft).toHaveValue('')
    await cancel.click()
    await edit.click()
    await expect(draft).toHaveValue(original.terms)
    await expect(page.getByRole('button', { name: 'Nạp mẫu tham khảo' })).toHaveCount(0)
    await draft.fill(revised)
    expect(edits).toHaveLength(0)
    await page.screenshot({ path: testInfo.outputPath('terms-draft.png') })
    const save = page.getByRole('button', { name: 'Lưu phiên bản mới' })
    await save.click()
    await expect(page.getByRole('alert').filter({ hasText: 'Cần nhập thông tin liên hệ.' })).toBeVisible()
    await expect(draft).toHaveValue(revised)
    expect(edits).toHaveLength(0)
    await page.screenshot({ path: testInfo.outputPath('terms-validation.png') })
    await save.click()
    await expect(page.getByText('Đã lưu phiên bản #12.')).toBeVisible()
    expect(edits).toEqual([{ company: original.company, address: original.address, taxId: '0000000000',
      representative: original.representative, contact: original.contact, expectedVersion: original.id, terms: revised }])
    await page.screenshot({ path: testInfo.outputPath('terms-published.png') })
  })
}


test('The first terms version can be entered when no starter template is available', async ({ page }, testInfo) => {
  const admin = { id: 1, fullName: 'Admin kiểm thử', roles: ['FarmAdministrator'] }
  const endpoint = '/api/electronic-rentals/terms'
  let writes = 0, templates = 0
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), admin)
  await page.route(/^https?:\/\/[^/]+\/api\//, route => {
    const url = new URL(route.request().url())
    if (url.pathname === endpoint + '/template') templates += 1
    if (url.pathname === endpoint && route.request().method() === 'POST') writes += 1
    const data = url.pathname === '/api/auth/me' ? admin : url.pathname === endpoint ? null : []
    const pagination = url.searchParams.has('page')
      ? { page: 1, pageSize: 20, totalPages: 1, totalItems: 0 } : undefined
    return route.fulfill({ json: { success: true, data, pagination } })
  })
  await page.goto('/app/system/contract-terms')
  await page.getByRole('textbox', { name: 'Điều khoản đã được phê duyệt' }).fill('Điều 1. Bàn giao\n\nHai bên xác nhận khi bàn giao.')
  await expect(page.getByRole('button', { name: 'Nạp mẫu tham khảo' })).toHaveCount(0)
  expect(templates).toBe(0)
  await expect(page.getByRole('button', { name: 'Lưu phiên bản mới' })).toBeEnabled()
  await page.screenshot({ path: testInfo.outputPath('terms-manual-draft.png') })
  expect(writes).toBe(0)
})
