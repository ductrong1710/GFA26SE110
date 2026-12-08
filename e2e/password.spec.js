import { expect, test } from '@playwright/test'
import { mkdirSync } from 'node:fs'
import { join } from 'node:path'
import { accountMessages, setupLink, waitForSetup } from './account-mail.js'
import { captureAccountScreen } from './account-evidence.js'

test.use({ actionTimeout: 15000, trace: 'off', screenshot: 'off' })
test('owner sets up, changes and recovers a password through the isolated mailbox', async ({ page, request, browser }) => {
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION) throw new Error('Use the disposable PostgreSQL harness.')
  const login = await request.post(api + '/api/auth/login', { data: { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD } })
  expect(login.ok()).toBeTruthy()
  const token = (await login.json()).data.accessToken
  const email = 'password-browser@example.test'
  const fullName = 'Trần Thị Ánh Dương'
  const startedYear = new Date().getUTCFullYear()
  const password = process.env.SEED_ADMIN_PASSWORD
  const created = await request.post(api + '/api/users', { data: { email, fullName, roles: ['FarmOwner'] }, headers: { Authorization: 'Bearer ' + token } })
  expect(created.ok()).toBeTruthy()
  const welcome = await waitForSetup(email)
  const link = new URL(setupLink(welcome))
  expect(link.origin).toBe('http://127.0.0.1:5179')
  const setupToken = link.hash.slice('#setup='.length)
  const mobile = await browser.newPage({ viewport: { width: 390, height: 844 }, baseURL: link.origin })
  try {
    await mobile.route(url => url.origin !== link.origin, route => route.abort())
    await mobile.goto(link.pathname + '#setup=invalid')
    await expect(mobile.getByRole('button', { name: 'Thiết lập mật khẩu', exact: true })).toBeDisabled()
    await expect(mobile.getByRole('alert')).toHaveText(/Liên kết thiết lập mật khẩu không hợp lệ/)
    await mobile.getByRole('link', { name: 'Quên mật khẩu', exact: true }).click()
    await expect(mobile).toHaveURL(/\/quen-mat-khau$/)
    await mobile.getByRole('link', { name: 'Tôi đã có mã khôi phục' }).click()
    const mobileFields = mobile.locator('main form input')
    await expect(mobileFields).toHaveCount(4)
    await expect(mobile.locator('main form [aria-invalid="true"]')).toHaveCount(0)
    await mobile.getByRole('button', { name: 'Đặt lại mật khẩu', exact: true }).click()
    await expect(mobile.locator('main form [aria-invalid="true"]')).toHaveCount(4)
    const mobilePassword = mobile.getByLabel('Mật khẩu mới', { exact: true })
    await mobilePassword.fill('a')
    await expect(mobile.getByText('Mật khẩu mới phải có ít nhất 6 ký tự.')).toBeVisible()
    await mobilePassword.fill('fixture mobile password')
    await expect(mobilePassword).not.toHaveAttribute('aria-invalid', 'true')
    await expect(mobile.locator('main form [aria-invalid="true"]')).toHaveCount(3)
  } finally { await mobile.close() }
  await page.goto(link.pathname + link.hash)
  await expect(page.getByRole('heading', { name: 'Thiết lập mật khẩu' })).toBeVisible()
  await expect.poll(() => new URL(page.url()).hash).toBe('')
  await expect(page.getByRole('link', { name: 'Smart Farm trang chủ' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Quay về trang chủ' })).toHaveAttribute('href', '/')
  await captureAccountScreen(page, 'account-setup')
  await page.locator('input[name=newPassword]').fill('12345')
  await page.locator('input[name=confirm]').fill('12345')
  await page.getByRole('button', { name: 'Thiết lập mật khẩu', exact: true }).click()
  await expect(page.getByText('Mật khẩu mới phải có ít nhất 6 ký tự.')).toBeVisible()
  await page.locator('input[name=newPassword]').fill(password)
  await page.locator('input[name=confirm]').fill(password + '-different')
  await page.getByRole('button', { name: 'Thiết lập mật khẩu', exact: true }).click()
  await expect(page.getByText('Hai mật khẩu mới chưa khớp.')).toBeVisible()
  await page.locator('input[name=newPassword]').fill(password)
  await page.locator('input[name=confirm]').fill(password)
  await page.getByRole('button', { name: 'Thiết lập mật khẩu', exact: true }).click()
  await expect(page).toHaveURL(/\/dang-nhap$/)
  await captureAccountScreen(page, 'login')
  const consumed = await request.post(api + '/api/auth/reset-password', { data: { token: setupToken, newPassword: password } })
  expect(consumed.status()).toBe(400)
  await page.getByLabel('Email', { exact: true }).fill(email)
  await page.locator('input[name=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.getByRole('button', { name: /^Tài khoản:/ }).click()
  await page.getByRole('link', { name: 'Đổi mật khẩu' }).click()
  const replacement = password + '-updated'
  const changeInputs = page.locator('main form input')
  await expect(changeInputs).toHaveCount(3)
  const invalidChangeInputs = page.locator('main form input[aria-invalid="true"]')
  for (const field of await changeInputs.all()) await field.press('Tab')
  await expect(invalidChangeInputs).toHaveCount(0)
  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click()
  await expect(invalidChangeInputs).toHaveCount(3)
  await page.locator('input[name=currentPassword]').fill(password)
  await page.locator('input[name=newPassword]').fill(replacement)
  await page.locator('input[name=confirm]').fill(replacement)
  await expect(invalidChangeInputs).toHaveCount(0)
  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click()
  await expect(page).toHaveURL(/\/dang-nhap$/)
  await page.getByLabel('Email', { exact: true }).fill(email)
  await page.locator('input[name=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await expect(page.getByRole('main').getByRole('alert')).toBeVisible()
  await page.locator('input[name=password]').fill(replacement)
  await page.locator('button[type=submit]').click()
  await expect(page).toHaveURL(/\/app\/dashboard$/)
  await page.getByRole('button', { name: /^Tài khoản:/ }).click()
  await page.getByRole('button', { name: 'Đăng xuất' }).click()
  await page.getByRole('link', { name: 'Quên mật khẩu?' }).click()
  await expect(page).toHaveURL(/\/quen-mat-khau$/)
  await captureAccountScreen(page, 'forgot-password')
  const recoveryEmail = page.getByPlaceholder('ban@email.com')
  await recoveryEmail.click()
  await page.keyboard.insertText(email)
  await expect(recoveryEmail).toHaveValue(email)
  await recoveryEmail.press('Enter')
  await expect(page).toHaveURL(/\/dat-lai-mat-khau$/)
  const resend = page.getByRole('button', { name: /^Gửi lại mã/ })
  await expect(resend).toBeDisabled()
  for (const label of ['Mã khôi phục', 'Mật khẩu mới', 'Xác nhận mật khẩu']) {
    await page.getByLabel(label, { exact: true }).press('Tab')
  }
  const invalidFields = page.locator('main form [aria-invalid="true"]')
  await expect(invalidFields).toHaveCount(0)
  await captureAccountScreen(page, 'reset-password')
  await expect.poll(() => accountMessages(email).length, { timeout: 15000 }).toBe(2)
  const reset = accountMessages(email).find(mail => !setupLink(mail))
  expect(reset.plain.includes('15 phút')).toBeTruthy()
  const firstCode = reset.plain.match(/^([0-9]{6})\r?$/m)?.[1]
  if (!firstCode) throw new Error('Recovery email did not contain a reset code.')
  const recovery = await request.post(api + '/api/auth/forgot-password', { data: { email } })
  const unknown = await request.post(api + '/api/auth/forgot-password', { data: { email: 'unknown-browser@example.test' } })
  expect(recovery.status()).toBe(200)
  expect(await unknown.json()).toEqual(await recovery.json())
  expect(accountMessages(email).length).toBe(2)
  const recovered = password + '-recovered'
  const wrongCode = firstCode === '000001' ? '000002' : '000001'
  const wrong = await request.post(api + '/api/auth/reset-password', { data: { email, token: wrongCode, newPassword: recovered } })
  expect(wrong.status()).toBe(400)
  await expect(resend).toBeEnabled({ timeout: 65000 })
  await resend.click()
  await expect(resend).toBeDisabled()
  await expect(invalidFields).toHaveCount(0)
  await expect.poll(() => accountMessages(email).length, { timeout: 15000 }).toBe(3)
  const rejected = await request.post(api + '/api/auth/reset-password', { data: { email, token: firstCode, newPassword: recovered } })
  expect(rejected.status()).toBe(400)
  const newReset = accountMessages(email).filter(mail => !setupLink(mail)).at(-1)
  const code = newReset.plain.match(/^([0-9]{6})\r?$/m)?.[1]
  if (!code || code === firstCode) throw new Error('Resend did not issue a new code.')
  const codeInput = page.getByLabel('Mã khôi phục')
  await expect(codeInput).toHaveAttribute('inputmode', 'numeric')
  await codeInput.evaluate((element, value) => {
    const clipboardData = new DataTransfer()
    clipboardData.setData('text/plain', value)
    element.dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true }))
  }, code)
  expect((await codeInput.inputValue()) === code).toBe(true)
  await page.locator('input[name=newPassword]').pressSequentially(recovered)
  await page.locator('input[name=confirm]').pressSequentially(recovered)
  await page.getByRole('button', { name: 'Đặt lại mật khẩu', exact: true }).click()
  await expect(page).toHaveURL(/\/dang-nhap$/)
  const replay = await request.post(api + '/api/auth/reset-password', { data: { email, token: code, newPassword: password } })
  expect(replay.status()).toBe(400)
  await page.getByLabel('Email', { exact: true }).fill(email)
  await page.locator('input[name=password]').fill(replacement)
  await page.locator('button[type=submit]').click()
  await expect(page.getByRole('main').getByRole('alert')).toBeVisible()
  await page.locator('input[name=password]').fill(recovered)
  await page.locator('button[type=submit]').click()
  await expect(page).toHaveURL(/\/app\/dashboard$/)
  expect(accountMessages(email).length).toBe(3)

  const accountTitle = 'Chào mừng đến với Smart Farm!'
  const recoveryTitle = 'Khôi phục mật khẩu'
  const accountCopy = [accountTitle, email, 'Chủ nông trại', '24 giờ', 'Quên mật khẩu']
  const recoveryCopy = [recoveryTitle, '15 phút', 'Không chia sẻ mã này', 'hãy bỏ qua email này', 'email được gửi tự động']
  const validFooters = [startedYear, new Date().getUTCFullYear()].map(year => '© ' + year + ' Smart Farm')
  for (const [kind, mail, secret, expectedCopy] of [
    ['account-setup', welcome, setupToken, accountCopy],
    ['password-recovery', newReset, code, recoveryCopy],
  ]) {
    expect(Boolean(mail.html && mail.logo)).toBe(true)
    for (const text of ['Xin chào ' + fullName, ...expectedCopy]) expect(mail.plain).toContain(text)
    expect(validFooters.some(footer => mail.plain.includes(footer))).toBe(true)
    expect(mail.html.includes(secret)).toBe(true)
    expect(mail.plain.includes(password) || mail.html.includes(password)).toBe(false)
    if (process.env.E2E_EMAIL_PREVIEW_DIR) {
      const directory = process.env.E2E_EMAIL_PREVIEW_DIR
      mkdirSync(directory, { recursive: true })
      const preview = await browser.newPage()
      try {
        await preview.route('**/*', route => route.abort())
        const placeholder = kind === 'account-setup' ? '2A7F5D8C19BE6403'.repeat(4) : '031486'
        const html = mail.html.replaceAll(secret, placeholder)
          .replace('cid:smartfarm-logo', 'data:image/png;base64,' + mail.logo.toString('base64'))
        for (const [screen, width] of [['desktop', 1280], ['mobile', 390], [null, 320]]) {
          await preview.setViewportSize({ width, height: 820 })
          await preview.setContent(html)
          expect(await preview.evaluate(() => document.documentElement.scrollWidth)).toBe(width)
          await expect(preview.getByRole('heading', { name: expectedCopy[0] })).toBeVisible()
          for (const text of ['Xin chào ' + fullName, ...expectedCopy.slice(1)]) {
            await expect(preview.getByText(text, { exact: false }).first()).toBeVisible()
          }
          expect(validFooters).toContain(await preview.getByText(/^© /).textContent())
          if (kind === 'account-setup') {
            const cta = preview.getByRole('link', { name: 'Thiết lập mật khẩu' })
            expect((await cta.getAttribute('href'))?.startsWith(link.origin + link.pathname + '#setup=')).toBe(true)
          } else {
            const centered = await preview.locator('.recovery-code').evaluate(element => {
              const range = document.createRange()
              range.selectNodeContents(element)
              const { left, width } = element.getBoundingClientRect()
              const midpoint = left + width / 2
              const lines = [...range.getClientRects()]
              return lines.length > 0 && lines.every(line => Math.abs(line.left + line.width / 2 - midpoint) < 1)
            })
            expect(centered).toBe(true)
          }
          if (screen) await preview.screenshot({ path: join(directory, `${kind}-${screen}.png`), fullPage: true })
        }
      } finally { await preview.close() }
    }
  }
})
