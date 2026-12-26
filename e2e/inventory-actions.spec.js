import { expect, test } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'

test('admin edits one serial and confirms SKU removal only after hiding it', async ({ page, request }, info) => {
  const origin = process.env.E2E_API_URL
  await assertIsolatedApi(origin)
  const login = await request.post(origin + '/api/auth/login', {
    data: { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD },
  })
  const { data: account } = await login.json()
  const headers = { Authorization: 'Bearer ' + account.accessToken }
  const sku = 'EDIT-' + Date.now()
  const receipt = await request.post(origin + '/api/admin/inventory/imports', {
    headers, data: { quantity: 1, newType: true, entries: [{ sku, batchCode: 'LOT', title: 'Cảm biến kiểm thử',
      measurements: ['Độ pH đất'], technicalSpecifications: 'Dải đo 0–14',
      image: { contentType: 'image/png', dataBase64: 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=' } }] },
  })
  expect(receipt.ok(), await receipt.text()).toBeTruthy()
  await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), account)
  await page.setViewportSize({ width: 1440, height: 940 })
  const categories = page.waitForResponse(r => r.url().endsWith('/api/admin/inventory/categories'), { timeout: 90000 })
  await page.goto('/app/inventory?tab=categories', { waitUntil: 'commit' })
  expect((await categories).status()).toBe(200)
  await expect(page.getByRole('heading', { name: 'Danh sách danh mục' })).toBeVisible()
  const path = '/app/inventory?q=' + sku
  await page.goto(path, { waitUntil: 'domcontentloaded' })
  const row = page.getByRole('row').filter({ hasText: sku })
  const remove = row.getByTitle('Xóa khỏi kho')
  const dialog = page.getByRole('dialog')
  await remove.click()
  await dialog.getByText('Hủy').click()
  await row.getByTitle('Xem chi tiết').click()
  await page.getByRole('button', { name: 'Chỉnh sửa thiết bị ' + sku + '-LOT-0001' }).click()
  await dialog.getByLabel('Nhà cung cấp').fill('Smart Farm')
  await dialog.getByLabel('Ghi chú').fill('Đã kiểm tra vỏ thiết bị')
  await dialog.screenshot({ path: info.outputPath('detail.png') })
  await dialog.getByText('Lưu thay đổi').click()
  await expect(page.getByRole('cell', { name: 'Đã kiểm tra vỏ thiết bị' })).toBeVisible()
  const products = await request.get(origin + '/api/admin/inventory/products', { headers })
  const item = (await products.json()).data.find(product => product.sku === sku)
  const url = origin + '/api/admin/public-devices'
  const publication = await request.post(url, { headers, data: { inventoryDeviceTypeId: item.id, expectedRevision: 0,
    title: item.title, body: 'Đo độ pH', estimatedMonthlyRentVnd: 15000, allowRental: true } })
  const { data: post } = await publication.json()
  const published = await request.post(url + '/' + post.id + '/publish', { headers, data: { expectedRevision: 1, confirmSpecifications: true } })
  expect(published.ok(), await published.text()).toBeTruthy()
  await page.goto(path, { waitUntil: 'domcontentloaded' })
  for (const button of [remove, row.getByTitle('Chỉnh sửa', { exact: true })]) {
    await button.click()
    await expect(dialog.getByText('Thiết bị đang công khai')).toBeVisible()
    await dialog.getByText('Đã hiểu').click()
  }
  const hidden = await request.post(url + '/' + post.id + '/unpublish', { headers, data: { expectedRevision: 2 } })
  expect(hidden.ok()).toBeTruthy()
  await page.reload()
  await page.setViewportSize({ width: 390, height: 840 })
  await remove.click()
  await dialog.screenshot({ path: info.outputPath('delete.png') })
  await dialog.getByText('Xác nhận xóa', { exact: true }).click()
  await expect(dialog).toHaveCount(0)
  await expect(row).toHaveCount(0)
})
