import { test, expect } from '@playwright/test'
import { postFixtureAccount } from './account-mail'
import { assertIncidentTestRun } from './incident-test-run'
import { restrictBrowserApi } from './test-isolation'

test('the assigned technician submits, revises and declares serials for an approved material request', async ({ page, request, baseURL }, info) => {
  const origin = process.env.E2E_API_URL
  const sql = await assertIncidentTestRun(request, baseURL, origin)
  await restrictBrowserApi(page.context(), baseURL, origin)
  page.setDefaultTimeout(10000)
  const password = process.env.SEED_ADMIN_PASSWORD
  async function login(email) {
    const reply = await request.post(origin + '/api/auth/login', { data: { email, password } })
    expect(reply.ok()).toBe(true)
    return (await reply.json()).data
  }
  const admin = await login(process.env.SEED_ADMIN_EMAIL)
  const headers = { Authorization: 'Bearer ' + admin.accessToken }
  const email = 'material-form-tech@example.test'
  expect((await postFixtureAccount(request, origin + '/api/users', { headers, data: {
    email, password, fullName: 'Kỹ thuật viên vật tư', roles: ['Technician'],
  } })).status()).toBe(201)
  const tech = await login(email)
  const farmResponse = await request.post(origin + '/api/farms', { headers, data: { name: 'Vườn kiểm thử vật tư' } })
  expect(farmResponse.status()).toBe(201)
  const farm = (await farmResponse.json()).data
  const job = Number(sql(`WITH incident AS (
    INSERT INTO device_incidents (farm_id, reporter_id, reported_at, description, status, device_code)
    VALUES (${farm.id}, ${tech.user.id}, now(), 'Mất tín hiệu.', 'OPEN', 'GW-21') RETURNING id),
    job AS (INSERT INTO service_jobs (incident_id, technician_id, type, status, scheduled_at, scheduled_end_at, created_at, revision)
    SELECT id, ${tech.user.id}, 'REPAIR', 'IN_PROGRESS', now(), now() + interval '2 hours', now(), 1 FROM incident RETURNING id)
    SELECT id FROM job`))
  const product = Number(sql(`WITH product AS (INSERT INTO inventory_device_types ("Sku","Title","Active")
    VALUES ('MF03-21','Cảm biến độ ẩm',true) RETURNING "Id"), receipt AS (
    INSERT INTO stock_imports ("ActorId","CreatedAt") VALUES (${admin.user.id},now()) RETURNING "Id"), device AS (
    INSERT INTO inventory_devices ("ProductId","StockImportId","DeviceCode","ImportDate","Status")
    SELECT product."Id",receipt."Id",'SN-21',CURRENT_DATE,'Available' FROM product,receipt)
    SELECT "Id" FROM product`))
  const path = '/api/service-jobs/' + job + '/material-requests'
  const productRoute = url => url.pathname === path + '/products'
  await page.context().addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), tech)
  await page.goto('/app/service-jobs/' + job)
  await page.getByRole('link', { name: 'Phiếu vật tư', exact: true }).click()
  await expect(page.getByText('Chưa có phiếu vật tư trên trang này.')).toBeVisible()
  const delayed = Promise.withResolvers()
  await page.route(productRoute, route => delayed.resolve(route), { times: 1 })
  await page.getByRole('link', { name: 'Lập phiếu' }).click()
  const intercepted = await delayed.promise
  const submit = page.getByRole('button', { name: 'Gửi đề nghị', exact: true })
  await expect(submit).toBeDisabled()
  await intercepted.fulfill({ status: 503, json: { success: false, message: 'Chưa tải được danh mục.' } })
  await page.getByRole('button', { name: 'Thử lại' }).click()
  await expect(submit).toBeEnabled()
  await submit.click()
  await expect(page.getByText('Chọn SKU đang hoạt động.')).toBeVisible()
  await page.getByLabel('Lý do đề nghị').fill('Thay cảm biến độ ẩm.')
  await page.getByLabel('SKU 1').selectOption(String(product))
  await page.getByLabel('Số lượng 1').fill('2')
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 900 })
    await expect(submit).toBeInViewport()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.screenshot({ path: info.outputPath('material-form-' + width + '.png'), animations: 'disabled' })
  }
  await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Phiếu vật tư' }).click()
  await page.getByRole('button', { name: 'Rời hồ sơ' }).click()
  await page.getByRole('link', { name: 'Lập phiếu' }).click()
  await expect(page.getByLabel('Số lượng 1')).toHaveValue('2')
  // Drop a committed response. Retrying the saved draft must return the original request.
  let submissions = 0
  await page.route(url => url.pathname === path, async route => {
    const response = await route.fetch()
    expect(response.status()).toBe(++submissions === 1 ? 201 : 200)
    await route.abort('failed')
  }, { times: 2 })
  await submit.click()
  await expect(page.locator('form [role="alert"]').first()).toBeVisible()
  await submit.click()
  await expect.poll(() => submissions).toBe(2)
  await expect(submit).toBeEnabled()
  await page.getByLabel('Lý do đề nghị').fill('Nội dung sửa sau khi mất phản hồi.')
  await submit.click()
  await page.getByRole('button', { name: /Mở phiếu đã ghi/ }).click()
  await expect(page.getByText('Chờ duyệt số lượng', { exact: true })).toBeVisible()
  await expect(page.getByText('Thay cảm biến độ ẩm.', { exact: true })).toBeVisible()
  const id = Number(new URL(page.url()).searchParams.get('materials'))
  expect(Number(sql(`SELECT count(*) FROM service_material_requests WHERE job_id = ${job}`))).toBe(1)
  async function review(version, approve, reason) {
    const reply = await request.post(origin + path + '/' + id + '/quantity-review', { headers, data: { expectedVersion: version, approve, reason } })
    expect(reply.ok()).toBe(true)
    await page.getByRole('button', { name: 'Cập nhật trạng thái' }).click()
  }
  await review(1, false, 'Chỉ cần một cảm biến.')
  await expect(page.getByText(/Chỉ cần một cảm biến\./)).toBeVisible()
  await page.getByLabel('Số lượng 1').fill('1')
  await page.getByRole('button', { name: 'Gửi lại đề nghị' }).click()
  await expect(page.getByText('Chờ duyệt số lượng', { exact: true })).toBeVisible()
  await review(2, true, '')
  await page.reload()
  await expect(page.getByText('Đã giữ lượng · Chờ khai serial')).toBeVisible()
  await page.getByText('Lịch sử phiếu (1 bản trước)').click()
  await expect(page.getByText(/Chỉ cần một cảm biến\./)).toBeVisible()
  await page.getByPlaceholder('Mỗi dòng một serial').fill('SN-21')
  await page.getByRole('button', { name: 'Gửi danh sách serial' }).click()
  await expect(page.getByText('Chờ duyệt xuất kho', { exact: true })).toBeVisible()
  await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Công việc #' + job }).click()
  await expect(page.getByRole('link', { name: 'Phiếu vật tư' })).toBeVisible()
})
