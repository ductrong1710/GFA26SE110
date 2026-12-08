import { test, expect } from '@playwright/test'
import { postFixtureAccount } from './account-mail'
import { assertIncidentTestRun } from './incident-test-run'
import { restrictBrowserApi } from './test-isolation'

test('the technician and two administrators review quantities and issue serials once', async ({ browser, page, request, baseURL }, info) => {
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
  const materialUrl = page.url()
  const record = path + '/' + id
  const reviewerEmail = 'material-review-admin@example.test'
  // Provision the second reviewer in this verified disposable database.
  sql(`WITH reviewer AS (INSERT INTO users (email,full_name,password_hash,is_active,created_at)
    SELECT '${reviewerEmail}','Quản trị viên vật tư',password_hash,true,now() FROM users WHERE id = ${admin.user.id} RETURNING id)
    INSERT INTO user_roles (user_id,role_id) SELECT reviewer.id,r.role_id FROM reviewer,user_roles r WHERE r.user_id = ${admin.user.id}`)
  const otherAdmin = await login(reviewerEmail)
  async function openReviewer(session) {
    const context = await browser.newContext({ baseURL })
    await restrictBrowserApi(context, baseURL, origin)
    await context.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
    const tab = await context.newPage()
    await tab.goto(materialUrl)
    return tab
  }
  const reviewer = await openReviewer(admin)
  const stale = await openReviewer(otherAdmin)
  const approveQuantity = tab => tab.getByRole('button', { name: 'Duyệt giữ số lượng' })
  const returnQuantity = reviewer.getByRole('button', { name: 'Trả đề nghị số lượng' })
  await expect(approveQuantity(stale)).toBeVisible()
  await stale.route(url => url.pathname === record + '/quantity-review', route => route.fulfill({
    status: 403, json: { success: false, message: 'Bạn không có quyền duyệt phiếu.' },
  }), { times: 1 })
  await approveQuantity(stale).click()
  await expect(stale.getByRole('alert').filter({ hasText: 'Bạn không có quyền duyệt phiếu.' })).toBeVisible()
  await expect(approveQuantity(stale)).toBeDisabled()
  await stale.reload()
  await expect(approveQuantity(stale)).toBeEnabled()
  await returnQuantity.click()
  await expect(reviewer.getByText('Nhập lý do trả phiếu.')).toBeVisible()
  await reviewer.getByLabel(/Ghi chú quyết định/).fill('Chỉ cần một cảm biến.')
  await returnQuantity.click()
  await expect(reviewer.getByText('Đã trả số lượng')).toBeVisible()
  const conflict = stale.waitForResponse(r => r.url().endsWith(record + '/quantity-review'))
  await approveQuantity(stale).click()
  expect((await conflict).status()).toBe(409)
  await expect(stale.getByText('Đã trả số lượng').locator('..')).toContainText('Quản trị viên #' + admin.user.id + ' ·')
  await expect(approveQuantity(stale)).toHaveCount(0)
  await page.getByRole('button', { name: 'Cập nhật trạng thái' }).click()
  await expect(page.getByText(/Chỉ cần một cảm biến\./)).toBeVisible()
  await page.getByLabel('Số lượng 1').fill('1')
  await page.getByRole('button', { name: 'Gửi lại đề nghị' }).click()
  await expect(page.getByText('Chờ duyệt số lượng', { exact: true })).toBeVisible()
  await reviewer.reload()
  await approveQuantity(reviewer).click()
  await expect(reviewer.getByText('Đã giữ lượng · Chờ khai serial')).toBeVisible()
  await page.reload()
  await expect(page.getByText('Đã giữ lượng · Chờ khai serial')).toBeVisible()
  await page.getByText('Lịch sử phiếu (1 bản trước)').click()
  await expect(page.getByText(/Chỉ cần một cảm biến\./)).toBeVisible()
  await page.getByPlaceholder('Mỗi dòng một serial').fill('SN-21')
  await page.getByRole('button', { name: 'Gửi danh sách serial' }).click()
  await expect(page.getByText('Chờ duyệt xuất kho', { exact: true })).toBeVisible()
  await reviewer.reload()
  const approveIssue = reviewer.getByRole('button', { name: 'Duyệt xuất serial' })
  await reviewer.getByLabel(/Ghi chú quyết định/).fill('Kiểm tra lại serial trước khi xuất.')
  await reviewer.getByRole('button', { name: 'Trả danh sách serial' }).click()
  await expect(reviewer.getByText('Đã giữ lượng · Cần khai lại serial')).toBeVisible()
  await page.reload()
  await page.getByPlaceholder('Mỗi dòng một serial').fill('SN-21')
  await page.getByRole('button', { name: /Gửi danh sách serial|Gửi lại danh sách serial/ }).click()
  await expect(page.getByText('Chờ duyệt xuất kho', { exact: true })).toBeVisible()
  await reviewer.reload()
  for (const width of [1440, 768, 390]) {
    await reviewer.setViewportSize({ width, height: 900 })
    await approveIssue.scrollIntoViewIfNeeded()
    await expect(approveIssue).toBeInViewport()
    expect(await reviewer.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await reviewer.screenshot({ path: info.outputPath('admin-review-' + width + '.png'), animations: 'disabled' })
  }
  const committed = Promise.withResolvers()
  const release = Promise.withResolvers()
  let issues = 0
  await reviewer.route(url => url.pathname === record + '/issue-review', async route => {
    issues++
    const response = await route.fetch()
    committed.resolve(response.status())
    await release.promise
    await route.abort('failed')
  })
  await approveIssue.click()
  expect(await committed.promise).toBe(200)
  await expect(approveIssue).toBeDisabled()
  await expect(reviewer.getByRole('button', { name: 'Trả danh sách serial' })).toBeDisabled()
  release.resolve()
  await expect(reviewer.getByText('Đã xuất kho', { exact: true })).toBeVisible()
  expect(issues).toBe(1)
  expect(sql(`SELECT count(*) FROM service_material_decisions WHERE request_id = ${id} AND stage = 'Issue' AND approved`)).toBe('1')
  const movements = sql(`SELECT m."Id" FROM stock_movements m JOIN service_material_serials s
    ON s.id = m.service_material_serial_id WHERE s.request_id = ${id}`)
  expect(movements).toMatch(/^\d+$/)
  const receipt = reviewer.getByRole('link', { name: 'Chứng từ xuất #' + movements, exact: true })
  await receipt.click()
  await reviewer.reload()
  await expect(reviewer.getByText('Serial: SN-21')).toBeVisible()
  await expect(reviewer.getByText(/Người xuất:/)).toContainText('#' + admin.user.id + ' ·')
  await reviewer.goBack()
  await expect(receipt).toBeVisible()
  await receipt.click()
  await reviewer.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Phiếu vật tư #' + id }).click()
  await expect(receipt).toBeVisible()
  const unknown = await request.get(origin + '/api/admin/inventory/history?movementId=2147483647', { headers })
  expect(unknown.status()).toBe(200)
  expect((await unknown.json()).data).toEqual([])
  await reviewer.goto(materialUrl + '&movement=2147483647')
  await expect(reviewer.getByText('Chứng từ không thuộc phiếu vật tư này.')).toBeVisible()
  await reviewer.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Công việc #' + job }).click()
  await expect(reviewer.getByRole('link', { name: 'Phiếu vật tư' })).toBeVisible()
  await reviewer.context().close()
  await stale.context().close()
  await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Công việc #' + job }).click()
  await expect(page.getByRole('link', { name: 'Phiếu vật tư' })).toBeVisible()
})
