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
  const template = await read(endpoint + '/template')
  const initial = await read(endpoint)
  expect(initial).toBeNull()
  expect(template.trim().length).toBeGreaterThan(10000)
  expect([...template.matchAll(/^Điều (\d+)\./gm)].map(match => +match[1])).toEqual(Array.from({ length: 19 }, (_, index) => index + 1))
  await page.addInitScript(credentials => localStorage.setItem('smartfarm.api.session', JSON.stringify(credentials)), session)
  await page.setViewportSize({ width: 1440, height: 960 })
  await page.goto('/app/system/contract-terms')
  await page.getByRole('button', { name: 'Nạp mẫu điều khoản V3.0' }).click()
  const draft = page.getByRole('textbox', { name: 'Điều khoản đã được phê duyệt' })
  const submittedTerms = template.trim()
  const textareaTerms = submittedTerms.replace(/\r\n/g, '\n')
  await expect(draft).toHaveValue(template.replace(/\r\n/g, '\n'))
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
  await expect(page.getByText('Phiên bản #' + id + ' · V3.0', { exact: false })).toBeVisible()
  await page.getByRole('button', { name: 'Xem toàn bộ nội dung' }).click()
  await expect(page.getByRole('heading', { name: /^Điều \d+\./u })).toHaveCount(19)
  await page.getByRole('heading', { name: /^Điều 19\./u }).scrollIntoViewIfNeeded()
  await page.screenshot({ path: testInfo.outputPath('terms-reloaded-mobile.png') })
  await page.getByRole('button', { name: 'Tạo phiên bản mới' }).click()
  await expect(draft).toHaveValue(textareaTerms)
  await page.getByRole('link', { name: /Thông tin doanh nghiệp Thông tin pháp lý/ }).click()
  await expect(page.getByRole('textbox', { name: /Mã số thuế/ })).toHaveValue(taxId)
})
