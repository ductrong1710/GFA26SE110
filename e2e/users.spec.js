import { expect, test } from '@playwright/test'
import { completeFixtureAccount } from './account-mail.js'
import { captureAccountScreen } from './account-evidence.js'

test.use({ actionTimeout: 10000, trace: 'off', screenshot: 'off' })

for (const width of [1440, 768, 390]) test(`administrator creates, edits and locks a user at ${width}px`, async ({ page, request }) => {
  await page.setViewportSize({ width, height: 844 })
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION) throw new Error('Use the disposable PostgreSQL harness.')
  const email = `role-change-${width}@example.test`
  const password = process.env.SEED_ADMIN_PASSWORD
  await page.goto('/dang-nhap')
  await page.getByLabel('Email', { exact: true }).fill(process.env.SEED_ADMIN_EMAIL)
  await page.locator('input[name=password]').fill(process.env.SEED_ADMIN_PASSWORD)
  await page.locator('button[type=submit]').click()
  await expect(page).toHaveURL(/\/app\/dashboard$/)
  await page.goto('/app/users')
  await expect(page.getByRole('heading', { name: 'Người dùng và vai trò' })).toBeVisible()
  await captureAccountScreen(page, 'admin-users', [width])
  await page.getByRole('button', { name: '+ Thêm người dùng' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  await captureAccountScreen(page, 'admin-create-user', [width])
  await dialog.getByLabel('Tên', { exact: true }).fill('Orchard inspector')
  await dialog.getByLabel('Email', { exact: true }).fill(email)
  await expect(dialog.getByText(/Liên kết thiết lập mật khẩu/)).toBeVisible()
  await dialog.getByRole('button', { name: 'Lưu', exact: true }).click()
  await expect(dialog).toBeHidden()
  await page.getByRole('searchbox', { name: 'Tìm người dùng' }).fill(email)
  const row = page.getByRole('row').filter({ hasText: email })
  await expect(row).toBeVisible()
  await completeFixtureAccount(email, password)
  await row.getByRole('button', { name: 'Chỉnh sửa Orchard inspector' }).click()
  await dialog.getByLabel('Tên', { exact: true }).fill('Dock technician')
  await dialog.getByRole('button', { name: 'Lưu', exact: true }).click()
  await row.getByRole('button', { name: 'Chỉnh sửa Dock technician' }).click()
  await dialog.getByLabel('Kỹ thuật viên', { exact: true }).check()
  await dialog.getByRole('button', { name: 'Lưu', exact: true }).click()
  await expect(row.getByText('Kỹ thuật viên', { exact: true })).toBeVisible()
  const login = () => request.post(api + '/api/auth/login', { data: { email, password } })
  const signedIn = await login()
  expect(signedIn.ok()).toBeTruthy()
  const token = (await signedIn.json()).data.accessToken
  const me = () => request.get(api + '/api/auth/me', { headers: { Authorization: 'Bearer ' + token } })
  expect((await (await me()).json()).data.roles).toEqual(['Technician'])
  await row.getByRole('button', { name: 'Ngừng hoạt động Dock technician' }).click()
  await dialog.getByRole('button', { name: 'Ngừng hoạt động', exact: true }).click()
  await expect(row.getByRole('button', { name: 'Kích hoạt Dock technician', exact: true })).toBeVisible()
  expect((await login()).status()).toBe(401)
  expect((await me()).status()).toBe(401)
})
