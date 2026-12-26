import { completeFixtureAccount } from './account-mail.js'
import { openCropPage } from './sidebar.js'
import { test, expect } from '@playwright/test'

test('owner records cultivation and compares completed harvest results', async ({ page, request }) => {
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION) throw new Error('Use the disposable PostgreSQL browser harness.')
  async function post(path, body, token) {
    const response = await request.post(api + path, { data: body, headers: token ? { Authorization: `Bearer ${token}` } : {} })
    expect(response.ok(), `${path}: ${response.status()}`).toBeTruthy()
    return (await response.json()).data
  }
  const admin = await post('/api/auth/login', { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD })
  const password = process.env.SEED_ADMIN_PASSWORD
  const owner = await post('/api/users', { email: 'season-owner@example.test', fullName: 'Season Owner', roles: ['FarmOwner'] }, admin.accessToken)
  await completeFixtureAccount('season-owner@example.test', password)
  const farm = await post('/api/farms', { name: 'Season farm' }, admin.accessToken)
  await post(`/api/farms/${farm.id}/members`, { userId: owner.id }, admin.accessToken)
  await page.goto('/dang-nhap')
  await page.getByLabel('Email', { exact: true }).fill(owner.email)
  await page.locator('input[name="password"]').fill(password)
  await page.locator('button[type="submit"]').click()
  await openCropPage(page, 'Mùa vụ')
  async function create(name) {
    await page.getByRole('button', { name: 'Tạo mùa vụ' }).click()
    await page.getByRole('combobox', { name: 'Nông trại', exact: true }).selectOption(String(farm.id))
    await page.getByLabel('Tên mùa vụ').fill(name)
    await page.getByLabel('Cây trồng', { exact: true }).fill('Rice')
    await page.getByRole('button', { name: 'Lưu mùa vụ' }).click()
    await expect(page.getByRole('heading', { name, exact: true })).toBeVisible()
  }
  await create('Spring')
  await page.getByRole('button', { name: 'Ghi hoạt động' }).click()
  await page.getByLabel('Ngày thực hiện').fill('2026-03-03')
  await page.getByRole('combobox', { name: 'Loại hoạt động', exact: true }).selectOption('WATERING')
  await page.getByLabel('Mô tả', { exact: true }).fill('Watered seedlings')
  await page.getByRole('button', { name: 'Lưu hoạt động' }).click()
  await expect(page.getByText('Watered seedlings')).toBeVisible()
  await page.getByRole('button', { name: 'Hoàn thành mùa vụ' }).click()
  await page.getByLabel('Sản lượng (kg)').fill('120')
  await page.getByLabel('Doanh thu (VNĐ)').fill('1500000')
  await page.getByLabel('Tổng chi phí (VNĐ)').fill('400000')
  await page.getByRole('button', { name: 'Xác nhận hoàn thành' }).click()
  await expect(page.getByRole('button', { name: 'Ghi hoạt động' })).toHaveCount(0)
  await expect(page.getByText('Đã hoàn thành', { exact: true }).first()).toBeVisible()
  await create('Autumn')
  const choices = page.getByRole('checkbox', { name: /(?:So sánh mùa vụ #)/ })
  await choices.nth(0).check()
  await choices.nth(1).check()
  const comparison = page.getByRole('table', { name: 'Kết quả các mùa vụ đã chọn' })
  await expect(comparison.getByText('1100000')).toBeVisible()
  await expect(comparison.getByText('Tưới nước (1)')).toBeVisible()
  await page.goto('/app/dashboard')
  const cultivation = page.getByRole('region', { name: 'Hoạt động canh tác gần đây' })
  await expect(cultivation.getByText('Watered seedlings')).toBeVisible()
  await expect(cultivation.getByText('1 mùa vụ đang diễn ra')).toBeVisible()
  const onDashboard = page.getByRole('table', { name: 'Kết quả các mùa vụ đã chọn' })
  await expect(onDashboard.getByText('1100000')).toBeVisible()
  await expect(onDashboard.getByRole('row').filter({ hasText: 'Autumn' }).getByRole('cell', { name: 'Chưa có dữ liệu cho tiêu chí này.', exact: true }).first()).toBeVisible()
  await cultivation.getByRole('link', { name: 'Xem và so sánh mùa vụ' }).click()
  await expect(page).toHaveURL(/\/app\/crop-seasons$/)
})
