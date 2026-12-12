import { expect, test } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'

test('Saves all nineteen V3 articles with the demonstration tax ID and reloads the same version from PostgreSQL', async ({ page, request }, testInfo) => {
  const origin = process.env.E2E_API_URL
  await assertIsolatedApi(origin)
  const login = await request.post(origin + '/api/auth/login', { data: {
    email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD,
  } })
  expect(login.ok()).toBe(true)
  const session = (await login.json()).data
  const headers = { Authorization: 'Bearer ' + session.accessToken }
  const endpoint = '/api/electronic-rentals/terms'
  async function read(path) {
    const response = await request.get(origin + path, { headers })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  let templateRequests = 0
  page.on('request', req => { if (new URL(req.url()).pathname === endpoint + '/template') templateRequests++ })
  const template = await read(endpoint + '/template')
  const initial = await read(endpoint)
  expect(initial).toBeNull()
  expect(template.trim().length).toBeGreaterThan(10000)
  expect([...template.matchAll(/^Điều (\d+)\./gm)].map(match => +match[1])).toEqual(Array.from({ length: 19 }, (_, index) => index + 1))
  await page.addInitScript(credentials => localStorage.setItem('smartfarm.api.session', JSON.stringify(credentials)), session)
  await page.setViewportSize({ width: 1440, height: 960 })
  await page.goto('/app/system/contract-terms')
  await expect(page.getByRole('button', { name: /Nạp mẫu/ })).toHaveCount(0)
  const draft = page.getByRole('textbox', { name: 'Điều khoản đã được phê duyệt' })
  const submittedTerms = template.trim().replace(/\r\n/g, '\n')
  const textareaTerms = submittedTerms.replace(/\r\n/g, '\n')
  await draft.fill(textareaTerms)
  await expect(draft).toHaveValue(textareaTerms)
  const save = page.getByRole('button', { name: 'Lưu phiên bản mới' })
  await save.click()
  await expect(page.getByRole('alert').filter({ hasText: 'Cần nhập tên doanh nghiệp.' })).toBeVisible()
  const company = 'SmartFarm trình diễn'
  const address = 'Cần Thơ'
  const representative = 'Đại diện kiểm thử'
  const contact = 'terms@example.test'
  await page.getByLabel('Tên doanh nghiệp').fill(company)
  await page.getByLabel('Địa chỉ đăng ký').fill(address)
  await page.getByLabel('Người đại diện và chức vụ').fill(representative)
  await page.getByLabel('Thông tin liên hệ (email, số điện thoại)', { exact: true }).fill(contact)
  await expect(page.getByLabel(/Mã số thuế/)).toHaveValue('')
  await save.click()
  await expect(page.getByRole('alert').filter({ hasText: 'Cần nhập mã số thuế.' })).toBeVisible()
  const taxId = '0000000000'
  await page.getByLabel(/Mã số thuế/).fill(taxId)
  const response = page.waitForResponse(reply => new URL(reply.url()).pathname === endpoint && reply.request().method() === 'POST')
  await save.click()
  const saved = await response
  expect(saved.status()).toBe(200)
  expect(saved.request().postDataJSON()).toEqual({ company, address, representative, contact, taxId, expectedVersion: 0, terms: submittedTerms })
  const id = (await saved.json()).data
  await expect(page.getByText('Đã lưu phiên bản #' + id + '.')).toBeVisible()
  const stored = await read(endpoint + '/' + id)
  expect(stored).toMatchObject({ id, company, address, representative, contact, taxId, terms: submittedTerms })
  await page.screenshot({ path: testInfo.outputPath('terms-saved-desktop.png') })
  await page.setViewportSize({ width: 390, height: 900 })
  await page.reload()
  await expect(page.getByText('Phiên bản #' + id + ' ·', { exact: false })).toBeVisible()
  await page.getByRole('button', { name: 'Xem toàn bộ nội dung' }).click()
  await expect(page.getByRole('heading', { name: /^Điều \d+\./u })).toHaveCount(19)
  await page.getByRole('heading', { name: /^Điều 19\./u }).scrollIntoViewIfNeeded()
  await page.screenshot({ path: testInfo.outputPath('terms-reloaded-mobile.png') })
  await page.getByRole('button', { name: 'Chỉnh sửa', exact: true }).click()
  await expect(draft).toHaveValue(textareaTerms)
  const reviewed = textareaTerms.replace('Phiên bản điều khoản V3.0', 'Điều khoản áp dụng hiện hành')
    + '\n\nĐiều 20. Trao đổi thông tin\n\nHai bên dùng thông tin liên hệ đã xác nhận.'
  await draft.fill(reviewed)
  const revision = page.waitForResponse(reply => new URL(reply.url()).pathname === endpoint && reply.request().method() === 'POST')
  await save.click()
  const revised = await revision
  expect(revised.status()).toBe(200)
  expect(revised.request().postDataJSON()).toMatchObject({ expectedVersion: id, terms: reviewed })
  const revisedId = (await revised.json()).data
  await expect(page.getByText('Đã lưu phiên bản #' + revisedId + '.')).toBeVisible()
  await expect(page.locator('.rental-terms-section summary')).toHaveCount(20)
  await expect(page.locator('.rental-terms-section summary').last()).toHaveText('Điều 20. Trao đổi thông tin')
  expect((await read(endpoint + '/' + id)).terms).toBe(submittedTerms)
  await page.getByRole('button', { name: 'Tạo phiên bản mới' }).click()
  await expect(draft).toHaveValue('')
  await expect(page.getByLabel('Tên doanh nghiệp')).toHaveCount(0)
  const invalidTerms = 'Điều 2. Sai số thứ tự\nThiết bị theo phương án thuê.'
  await draft.fill(invalidTerms)
  await save.click()
  await expect(page.getByRole('alert').filter({ hasText: /đánh số liên tục/i })).toBeVisible()
  await expect(draft).toHaveValue(invalidTerms)
  expect((await read(endpoint)).id).toBe(revisedId)
  const fresh = 'Điều 1. Phạm vi thuê\nThiết bị theo phương án đã duyệt.'
  await draft.fill(fresh)
  const post = page.waitForResponse(reply => new URL(reply.url()).pathname === endpoint && reply.request().method() === 'POST')
  await save.click()
  const created = await post
  expect(created.status()).toBe(200)
  expect(created.request().postDataJSON()).toEqual({ company, address, representative, contact, taxId, expectedVersion: revisedId, terms: fresh })
  const freshId = (await created.json()).data
  expect(freshId).toBeGreaterThan(revisedId)
  await expect(page.getByText('Đã lưu phiên bản #' + freshId + '.')).toBeVisible()
  await expect(draft).toHaveCount(0)
  expect((await read(endpoint + '/' + revisedId)).terms).toBe(reviewed)
  expect((await read(endpoint + '/history')).map(item => item.id)).toEqual([freshId, revisedId, id])
  await page.getByRole('button', { name: 'Xem điều khoản' }).first().click()
  await expect(page.locator('.rental-history-detail')).toContainText('Điều 20. Trao đổi thông tin')
  await page.getByRole('button', { name: 'Chỉnh sửa', exact: true }).click()
  await expect(draft).toHaveValue(fresh)
  expect(templateRequests).toBe(0)
  await page.getByRole('link', { name: /Thông tin doanh nghiệp Thông tin pháp lý/ }).click()
  await expect(page.getByRole('textbox', { name: /Mã số thuế/ })).toHaveValue(taxId)
})
