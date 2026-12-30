import { ensureRentalTemplate } from './rental-template.js'
import { postFixtureAccount } from './account-mail.js'
import { join } from 'node:path'
import { expect, test } from '@playwright/test'
import { publishRentalFixture, publishFarmKitFixture, verifyRentalReport } from './rental-report-flow.js'

test.use({ actionTimeout: 12000 })

test('AE và Admin xử lý tư vấn trực tuyến trên PostgreSQL', async ({ page: guest, browser, request }, testInfo) => {
  let page = guest
  const accountPages = new Map()
  const origin = process.env.E2E_API_URL
  const paidMock = process.env.E2E_ONLINE_FIXTURE === '1' && /^farm_auth_tests_[a-f0-9]{16}$/.test(process.env.E2E_TEST_DATABASE ?? '')
  test.skip(origin !== (paidMock ? 'http://127.0.0.1:5191' : 'http://127.0.0.1:5189') ||
    !process.env.TEST_POSTGRES_CONNECTION, 'Cần PostgreSQL tạm của repo')
  const evidence = name => page.screenshot({ path: process.env.CONSULTATION_PROCESS_EVIDENCE_DIR
    ? join(process.env.CONSULTATION_PROCESS_EVIDENCE_DIR, name + '.png') : testInfo.outputPath(name + '.png') })
  const email = 'engineer-online-' + Date.now() + '@example.test'
  const password = 'Browser-test-password-321!'
  async function json(response) {
    expect(response.ok(), await response.text()).toBe(true)
    return response.status() === 204 ? null : (await response.json()).data
  }
  async function login(email, password) {
    return json(await request.post(origin + '/api/auth/login', { data: { email, password } }))
  }
  async function openAs(account, path) {
    if (!accountPages.has(account.user.id)) {
      const session = await browser.newPage({ baseURL: new URL(guest.url()).origin, viewport: { width: 1440, height: 960 } })
      await session.addInitScript(account => {
        if (!localStorage.getItem('smartfarm.api.session')) localStorage.setItem('smartfarm.api.session', JSON.stringify(account))
      }, account)
      await session.route(url => ['tile.openstreetmap.org', 'services.arcgisonline.com'].includes(url.hostname), route => route.abort())
      accountPages.set(account.user.id, session)
    }
    page = accountPages.get(account.user.id)
    await page.goto(path)
  }

  const admin = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  await ensureRentalTemplate(request, origin, admin, testInfo)
  const adminHeaders = { Authorization: 'Bearer ' + admin.accessToken }
  const createdEngineer = await json(await postFixtureAccount(request, origin + '/api/users', {
    headers: adminHeaders, data: { email, fullName: 'Kỹ sư trực tuyến', password, roles: ['FarmEngineer'] },
  }))
  const engineer = await login(email, password)
  const locationApi = origin + '/api/consultation-location/google-maps'
  const positionHeaders = { Authorization: 'Bearer ' + engineer.accessToken }
  const sharedPin = 'https://www.google.com/maps/place/Test/@11,107,15z/data=!3d10.25!4d106.75'
  expect(await json(await request.post(locationApi, { headers: positionHeaders, data: { link: sharedPin } })))
    .toEqual({ latitude: 10.25, longitude: 106.75, isValid: true })
  for (const [link, status] of [
    ['https://www.google.com/maps/@11,107,15z', 422],
    ['https://example.test/maps?q=10.25,106.75', 400],
  ]) {
    expect((await request.post(locationApi, { headers: positionHeaders, data: { link } })).status()).toBe(status)
  }
  expect((await request.post(locationApi, { headers: adminHeaders, data: { link: sharedPin } })).status()).toBe(403)
  await page.route(url => ['tile.openstreetmap.org', 'services.arcgisonline.com'].includes(url.hostname), route => route.abort())
  await page.goto('/tu-van')
  const throughVite = await json(await page.request.get(new URL('/api/auth/me', page.url()).href, { headers: adminHeaders }))
  expect(throughVite.id).toBe(admin.user.id)
  const submission = page.waitForResponse(response => response.url().endsWith('/api/consultations') && response.request().method() === 'POST')
  await page.getByLabel('Hình thức tư vấn mong muốn').selectOption('ONLINE')
  for (const [label, value] of [['Họ tên', 'Khách hàng kiểm thử'], ['Số điện thoại', '0901234567'],
    ['Email', 'farm-online@example.test'], ['Vị trí nông trại', 'Cần Thơ'], ['Diện tích (ha)', '3'],
    ['Loại cây đang trồng', 'Cà phê'], ['Dịch vụ cần tư vấn', 'Giám sát'], ['Mô tả nhu cầu', 'Theo dõi độ ẩm']])
    await page.getByLabel(label, { exact: false }).fill(value)
  await page.getByRole('button', { name: 'Gửi yêu cầu' }).click()
  const { id } = await json(await submission)
  const path = '/app/consultations/' + id
  await json(await request.post(origin + '/api/consultations/' + id + '/assign', { headers: adminHeaders, data: { engineerId: createdEngineer.id } }))
  await openAs(engineer, path)
  await page.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
  const reportApi = origin + '/api/consultations/' + id + '/online-report'
  const engineerHeaders = { Authorization: 'Bearer ' + engineer.accessToken }
  const surveyTab = () => page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
  const visitTab = () => page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
  expect(await json(await request.get(reportApi, { headers: engineerHeaders }))).toEqual([])
  await surveyTab()
  await page.getByRole('link', { name: 'Tạo báo cáo khảo sát' }).scrollIntoViewIfNeeded()
  await evidence('01-truc-tuyen')
  await visitTab()
  await page.getByRole('button', { name: 'Đổi hình thức', exact: true }).click()
  await expect(page.getByRole('radio', { name: 'Tư vấn trực tuyến' })).toBeChecked()
  await expect(page.getByRole('button', { name: 'Xác nhận thay đổi' })).toBeDisabled()
  await page.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await surveyTab()
  await expect(page.getByRole('link', { name: 'Tạo báo cáo khảo sát' })).toBeVisible()
  await visitTab()
  await page.getByRole('button', { name: 'Đổi hình thức', exact: true }).click()
  await page.getByRole('radio', { name: 'Tư vấn tại vườn' }).check()
  await page.getByRole('button', { name: 'Hủy', exact: true }).click()
  await surveyTab()
  await expect(page.getByRole('link', { name: 'Tạo báo cáo khảo sát' })).toBeVisible()
  await visitTab()
  await page.getByRole('button', { name: 'Đổi hình thức', exact: true }).click()
  await page.getByRole('radio', { name: 'Tư vấn tại vườn' }).check()
  await evidence('03-doi-hinh-thuc')
  await page.getByRole('button', { name: 'Xác nhận thay đổi' }).click()
  await expect(page.getByRole('region', { name: 'Báo cáo chi phí và lịch khảo sát' })).toBeVisible()
  await evidence('04-sau-khi-doi-tai-vuon')
  await page.reload()
  await expect(page.getByRole('region', { name: 'Báo cáo chi phí và lịch khảo sát' })).toBeVisible()
  expect(await json(await request.get(origin + '/api/consultations/' + id, { headers: engineerHeaders })))
    .toMatchObject({ channel: 'ON_SITE', preferredChannel: 'ONLINE' })
  await page.getByRole('button', { name: 'Đổi hình thức', exact: true }).click()
  await page.getByRole('radio', { name: 'Tư vấn trực tuyến' }).check()
  await page.getByRole('button', { name: 'Xác nhận thay đổi' }).click()
  await expect(page.getByLabel('Lý do chuyển sang tại vườn')).toHaveCount(0)
  const apiPath = '/consultations/' + id
  const visit = apiPath + '/site-visit'
  const auth = account => ({ Authorization: 'Bearer ' + account.accessToken })
  const read = async (account, resource) => json(await request.get(origin + '/api' + resource, { headers: auth(account) }))
  const write = async (account, resource, data, method = 'POST') =>
    json(await request.fetch(origin + '/api' + resource, { headers: account ? auth(account) : {}, method, data }))
  await expect.poll(async () => (await read(engineer, visit)).processingChannel).toBe('ONLINE')
  expect(await read(engineer, apiPath)).toMatchObject({ status: 'IN_PROGRESS', engineerId: createdEngineer.id })
  await surveyTab()
  await expect(page.getByRole('link', { name: 'Tạo báo cáo khảo sát' })).toHaveAttribute('href', path + '/survey/edit')
  await page.getByRole('link', { name: 'Tạo báo cáo khảo sát' }).click()
  await expect(page).toHaveURL(/\/survey\/edit$/)
  await expect(page.getByRole('button', { name: 'Đổi hình thức', exact: true })).toHaveCount(0)
  const farmName = page.getByLabel('Tên trang trại')
  const back = page.getByRole('link', { name: /Quay lại chi tiết yêu cầu/ })
  const dialog = page.getByRole('dialog', { name: 'Bạn có thay đổi chưa được lưu' })
  await farmName.fill('Nháp đã lưu')
  await back.click()
  await dialog.getByRole('button', { name: 'Tiếp tục chỉnh sửa' }).click()
  await expect(farmName).toHaveValue('Nháp đã lưu')
  await back.click()
  await dialog.getByRole('button', { name: 'Lưu nháp và thoát' }).click()
  await surveyTab()
  await expect(page.getByRole('link', { name: 'Tiếp tục lập báo cáo' })).toBeVisible()
  const [prior] = await read(engineer, apiPath + '/online-report')
  expect(prior.content.farmName).toBe('Nháp đã lưu')

  await page.getByRole('link', { name: 'Tiếp tục lập báo cáo' }).click()
  await farmName.fill('Thay đổi chưa lưu')
  const draftPattern = '**/api/consultations/' + id + '/online-report/draft'
  const failDraft = route => route.fulfill({ status: 503, json: { success: false, message: 'Lỗi lưu nháp kiểm thử' } })
  await page.route(draftPattern, failDraft)
  await back.click()
  await dialog.getByRole('button', { name: 'Lưu nháp và thoát' }).click()
  await expect(dialog.getByRole('alert')).toContainText('Không thể lưu bản nháp')
  await expect(page).toHaveURL(/\/survey\/edit$/)
  await expect(farmName).toHaveValue('Thay đổi chưa lưu')
  expect((await read(engineer, apiPath + '/online-report'))[0]).toMatchObject({ version: prior.version, content: prior.content })
  await dialog.getByRole('button', { name: 'Rời đi không lưu' }).click()
  await expect(page.getByRole('link', { name: 'Tiếp tục lập báo cáo' })).toBeVisible()
  await page.unroute(draftPattern, failDraft)
  await page.getByRole('link', { name: 'Tiếp tục lập báo cáo' }).click()
  await expect(farmName).toHaveValue('Nháp đã lưu')
  await farmName.fill('Nháp thử lại thành công')
  await back.click()
  await dialog.getByRole('button', { name: 'Lưu nháp và thoát' }).click()
  await expect(page.getByRole('link', { name: 'Tiếp tục lập báo cáo' })).toBeVisible()
  const [savedAgain] = await read(engineer, apiPath + '/online-report')
  expect(savedAgain.content.farmName).toBe('Nháp thử lại thành công')
  const changeChannel = async (name, channel) => {
    await visitTab()
    await page.getByRole('button', { name: 'Đổi hình thức', exact: true }).click()
    await page.getByRole('radio', { name }).check()
    await page.getByRole('button', { name: 'Xác nhận thay đổi' }).click()
    await expect.poll(async () => (await read(engineer, visit)).processingChannel).toBe(channel)
    await expect(page).toHaveURL(url => url.pathname === path)
    expect((await read(engineer, apiPath + '/online-report'))[0]).toMatchObject({
      version: savedAgain.version, content: savedAgain.content,
    })
  }
  await changeChannel('Tư vấn tại vườn', 'ON_SITE')
  await changeChannel('Tư vấn trực tuyến', 'ONLINE')
  const editorVersion = (await read(engineer, visit)).processingVersion
  expect(await read(engineer, visit)).toMatchObject({ processingChannel: 'ONLINE', current: null, history: [] })
  const farmKit = await publishFarmKitFixture({ admin, engineer, read, write, suffix: Date.now() })
  const rental = await publishRentalFixture({ admin, read, write, suffix: Date.now() })
  const secondaryRental = await publishRentalFixture({ admin, read, write, suffix: 'SECOND-' + Date.now() })
  let workload
  if (paidMock) {
    const probe = await write(null, '/consultations', { customerName: 'Kiểm tra tải AE', phone: '0901234567',
      email: 'load@example.test', farmLocation: 'Cần Thơ', farmArea: 1, cropType: 'Cà phê',
      serviceNeed: 'Giám sát', content: 'Hồ sơ kiểm thử', preferredChannel: 'ONLINE' })
    workload = async () => (await read(admin, '/consultations/' + probe.id + '/assignment-candidates'))
      .find(candidate => candidate.id === engineer.user.id).openCount
    expect(await workload()).toBe(1)
  }
  const ae = page
  await verifyRentalReport({ ae, admin, engineer, request, api: origin, path: apiPath, detail: path, visit, version: editorVersion,
    auth, read, open: async account => { await openAs(account, path); return page }, onSite: false, rental, secondaryRental, farmKit })
  const channel = await read(admin, visit)
  expect(channel).toMatchObject({ channel: 'ONLINE', current: null, history: [] })
  if (paidMock) {
    expect(await workload()).toBe(0)
    expect(await read(admin, apiPath)).toMatchObject({ engineerTaskCompleted: true, canAssignNormally: false })
    await openAs(engineer, path)
    await expect(page.locator('.consultation-record-task-status')).toHaveText('Đã hoàn thành nhiệm vụ')
    await openAs(admin, path)
    await expect(page.getByRole('heading', { name: 'Hồ sơ tư vấn', exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Phân công lại', exact: true })).toHaveCount(0)
    const [plan] = await read(admin, apiPath + '/proposals')
    const deposit = await read(admin, apiPath + '/proposals/' + plan.id + '/deposit-payment/details')
    expect(plan.status).toBe('WAITING_DEPOSIT')
    expect(deposit.currentCheckout.checkoutUrl).toBeTruthy()
    expect(deposit.holds.find(hold => hold.id === deposit.currentHoldId).status).toBe('Temporary')
  }
})
