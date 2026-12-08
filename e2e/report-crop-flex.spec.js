import { completeFixtureAccount } from './account-mail.js'
import { expect, test } from '@playwright/test'
import { publishRentalFixture, publishFarmKitFixture, farmKitProposal } from './rental-report-flow'

test('supplemental CropFlex confirms two Zones once and reopens Approved on PostgreSQL', async ({ page, browser, request }) => {
  const api = process.env.E2E_API_URL
  test.skip(api !== 'http://127.0.0.1:5189' ||
    !/^Host=127\.0\.0\.1;Port=(?!5432;)\d+;Database=postgres;Username=auth_test;/.test(process.env.TEST_POSTGRES_CONNECTION ?? ''),
  'Cần PostgreSQL cách ly')
  const auth = account => account ? { Authorization: 'Bearer ' + account.accessToken } : {}
  async function write(account, path, data, method = 'POST') {
    const result = await request.fetch(api + '/api' + path, { method, headers: auth(account), data })
    expect(result.ok(), await result.text()).toBe(true)
    return result.status() === 204 ? null : (await result.json()).data
  }
  const read = (account, path) => write(account, path, undefined, 'GET')
  const login = (email, password) => write(null, '/auth/login', { email, password })
  const admin = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  const email = 'cropflex-extra-' + Date.now() + '@example.test'
  const password = 'Browser-test-password-321!'
  const engineer = await write(admin, '/users', { email, fullName: 'AE CropFlex', roles: ['FarmEngineer'] })
  await completeFixtureAccount(email, password)
  let ae = await login(email, password)
  const consultation = await write(null, '/consultations', {
    customerName: 'Kiểm thử CropFlex', phone: '0901234567', email: 'cropflex-customer@example.test',
    farmLocation: 'Cần Thơ', farmArea: 3, cropType: 'Lúa', preferredChannel: 'ONLINE',
    serviceNeed: 'Độ ẩm', content: 'Kiểm thử báo cáo',
  })
  const path = '/consultations/' + consultation.id
  const assigned = await write(admin, path + '/assign', { engineerId: engineer.id })
  await write(ae, path + '/assignment-response', { assignmentId: assigned.assignment.id, accept: true })
  expect((await read(ae, path + '/site-visit')).processingChannel).toBe('ONLINE')
  const rental = await publishRentalFixture({ admin, read, write, suffix: String(consultation.id), monthlyRent: 500000 })
  await write(admin, '/admin/inventory/imports', { entries: [{ sku: rental.sku, deviceCode: rental.sku + '-03' }] })
  const [catalog] = (await read(ae, '/consultations/rental-catalog')).filter(item => item.id === rental.product.id)
  const farmKit = await publishFarmKitFixture({ admin, engineer: ae, read, write, suffix: consultation.id })
  const farmRent = farmKit.reduce((sum, item) => sum + item.monthlyRent, 0) * 12
  const policyPath = '/admin/crop-flex-policies/current'
  const policy = await read(ae, path + '/crop-flex-policy')
  const codes = ['BASIC', 'STANDARD', 'NONE']
  const zones = codes.map((packageCode, index) => ({
    key: '91928cf7-a0d0-41fa-94ba-cb65c7fd576' + index, name: 'Zone ' + (index + 1), declaredAreaHa: 1,
    verification: 'UNVERIFIED', power: 'UNKNOWN', rentalMonths: index === 2 ? 3 : 12,
    crop: 'Lúa', growth: 'Đẻ nhánh', description: 'Khu canh tác', cropCondition: 'Sinh trưởng bình thường', notes: 'Không có',
    deviceRecommendations: [{ publicContentId: catalog.id, quantity: 1,
      monthlyRentVnd: catalog.estimatedMonthlyRentVnd, priceRevision: catalog.revision }],
    cropFlex: packageCode === 'NONE' ? { packageCode } : { packageCode, policyVersionId: policy.policyVersionId,
      policyVersionCode: policy.policyVersionCode, previewTerms: policy[packageCode.toLowerCase()] },
  }))
  const reportPath = path + '/online-report'
  const report = await write(ae, reportPath + '/draft', { expectedVersion: 0, content: {
    farmDevices: farmKitProposal(farmKit), farmName: 'Vườn CropFlex', address: 'Cần Thơ', areaUnit: 'ha', draftStep: 2, zones, verification: 'CUSTOMER',
    notes: 'Kiểm thử', monitoringNeeds: 'Độ ẩm', declaredArea: 3, crop: 'Lúa', description: 'Đất bằng',
    requestedInstallationAt: new Date(Date.now() + 86400000).toISOString(),
    boundary: { type: 'Polygon', coordinates: [[[106, 10], [106.01, 10], [106, 10.01], [106, 10]]] },
  } }, 'PUT')
  const publish = (expectedVersion, basic, standard, premium) => write(admin, policyPath,
    { expectedVersion, basic, standard, premium, changeReason: 'Kiểm thử CropFlex' }, 'PUT')
  const second = await publish(policy.policyVersionId, { ...policy.basic, packageRateBps: 600 },
    { ...policy.standard, packageRateBps: 1200 }, policy.premium)
  await page.addInitScript(account => {
    if (!localStorage.getItem('smartfarm.api.session')) localStorage.setItem('smartfarm.api.session', JSON.stringify(account))
  }, ae)
  await page.route(url => url.hostname !== '127.0.0.1', route => route.abort())
  await page.goto('/app' + path + '/survey/edit')
  const comparison = page.getByRole('dialog', { name: 'Chính sách CropFlex đã thay đổi' })
  const fmt = value => value.toLocaleString('vi-VN') + ' ₫'
  const savedFees = [policy.basic, policy.standard].map(terms => 6000000 * terms.packageRateBps / 10000)
  for (const [index, terms] of [policy.basic, policy.standard].entries()) {
    const fee = savedFees[index]
    await expect(comparison.getByText(`Phí ${fmt(fee)} · Hạn mức ${fmt(fee * terms.supportMultiplier)}`, { exact: false })).toBeVisible()
  }
  await expect(comparison.getByText('Phí 360.000 ₫ · Hạn mức 720.000 ₫', { exact: false })).toBeVisible()
  await expect(comparison.getByText('Phí 720.000 ₫ · Hạn mức 2.160.000 ₫', { exact: false })).toBeVisible()
  const difference = 1080000 - savedFees.reduce((total, fee) => total + fee, 0)
  await expect(comparison.getByText('Tổng chênh lệch phí của khu vực đã lưu', { exact: false }))
    .toContainText((difference > 0 ? '+' : '') + fmt(difference))
  await expect(comparison.getByRole('heading', { name: 'Zone 3' })).toHaveCount(0)
  await comparison.getByRole('button', { name: 'Xác nhận chính sách mới' }).click()
  await expect(page.getByText(/Tổng phí đăng ký CropFlex.*1\.080\.000/)).toBeVisible()
  await page.getByRole('link', { name: /Quay lại/ }).first().click()
  await page.getByRole('button', { name: 'Lưu nháp và thoát' }).click()
  await expect(page).toHaveURL('/app' + path + '?section=survey')
  const [saved] = await read(ae, reportPath)
  expect(saved.content.zones.map(zone => zone.cropFlex.policyVersionId)).toEqual([second.id, second.id, null])
  expect(saved.content.zones.map(zone => zone.deviceRecommendations)).toEqual(report.content.zones.map(zone => zone.deviceRecommendations))
  expect(saved.content.zones.map(zone => zone.rentalMonths)).toEqual([12, 12, 3])
  expect(saved.status).toBe('Draft')
  const logout = await request.post(api + '/api/auth/logout', { headers: auth(ae), data: { refreshToken: ae.refreshToken } })
  expect(logout.ok(), await logout.text()).toBe(true)
  ae = await login(email, password)
  const fresh = await browser.newPage()
  await fresh.addInitScript(account => localStorage.setItem('smartfarm.api.session', JSON.stringify(account)), ae)
  await fresh.route(url => url.hostname !== '127.0.0.1', route => route.abort())
  await fresh.goto(new URL('/app' + path + '/survey/edit', page.url()).href)
  await expect(fresh.getByText(/Tổng phí đăng ký CropFlex.*1\.080\.000/)).toBeVisible()
  await fresh.getByRole('button', { name: 'Gửi quản trị viên phê duyệt' }).click()
  await fresh.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
  await expect.poll(async () => (await read(ae, reportPath))[0].status).toBe('Pending')
  const [pending] = await read(admin, reportPath)
  const approved = await write(admin, reportPath + '/review', { expectedVersion: pending.version, approve: true })
  await publish(second.id, { ...policy.basic, packageRateBps: 700 }, { ...policy.standard, packageRateBps: 1300 }, policy.premium)
  const [reopened] = await read(admin, reportPath)
  expect(reopened.content).toEqual(approved.content)
  const reviewer = await browser.newPage()
  await reviewer.addInitScript(account => localStorage.setItem('smartfarm.api.session', JSON.stringify(account)), admin)
  await reviewer.route(url => url.hostname !== '127.0.0.1', route => route.abort())
  await reviewer.goto(new URL('/app' + path + '/survey/' + approved.id, page.url()).href)
  await reviewer.getByRole('button', { name: 'Phương án thuê', exact: true }).click()
  expect(approved.content.farmDevices.pricing.rentalTotalVnd).toBe(farmRent)
  await expect(reviewer.locator('.report-review-total')).toContainText(fmt(14580000 + farmRent))
  await reviewer.getByRole('button', { name: 'Xem thiết bị · Zone 2' }).click()
  await expect(reviewer.locator('.report-review-zone-body')).toContainText('2.160.000 ₫')
  await expect(reviewer.locator('.report-review-zone-body')).toContainText(second.versionCode)
  await fresh.close()
  await reviewer.close()
})

test('CropFlex selection, draft restore and policy comparison in the existing Zone dialog', async ({ page, baseURL }) => {
  const origin = new URL(baseURL).origin
  const user = { id: 4, fullName: 'AE kiểm thử', roles: ['FarmEngineer'] }
  const consultation = { id: 946, engineerId: 4, status: 'IN_PROGRESS', processingChannel: 'ONLINE', farmLocation: 'Cần Thơ', history: [] }
  const key = '2861ff13-e831-43ee-8a0f-e5e4eebd29ff'
  const zone = { key, name: 'Zone A', crop: 'Lúa', declaredAreaHa: 1, verification: 'UNVERIFIED', power: 'UNKNOWN', deviceRecommendations: [],
    growth: 'Đẻ nhánh', description: 'Khu canh tác', cropCondition: 'Sinh trưởng bình thường', notes: 'Không có' }
  let draft = {
    id: 151, revision: 1, version: 1, status: 'Draft',
    content: { farmName: 'Vườn kiểm thử', address: 'Cần Thơ', areaUnit: 'ha', verification: 'CUSTOMER',
      notes: 'Ghi chú khảo sát', draftStep: 1, rentalPlanVersion: 1, zones: [], images: [],
      declaredArea: 3, crop: 'Lúa', description: 'Đất bằng', monitoringNeeds: '',
      requestedInstallationAt: new Date(Date.now() + 86400000).toISOString(),
      boundary: { type: 'Polygon', coordinates: [[[106, 10], [106.1, 10], [106, 10.1], [106, 10]]] },
      draftEditor: { zone, creatingZone: true, selectedTarget: key },
    },
  }
  let policyVersion = 1
  let failPolicy = true
  let saves = 0
  let submits = 0
  let rejectSubmit = true
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/crop-flex-policy') && failPolicy) return route.fulfill({ status: 503, json: { message: 'Unavailable' } })
    if (path.endsWith('/draft')) {
      saves++
      draft = { ...draft, version: draft.version + 1, content: route.request().postDataJSON().content }
    }
    if (path.endsWith('/submit')) {
      submits++
      if (rejectSubmit) return route.fulfill({ status: 500, json: { message: 'Lỗi máy chủ' } })
      draft = { ...draft, status: 'Pending', version: draft.version + 1, submittedAt: new Date().toISOString() }
    }
    const data = /\/(draft|submit)$/.test(path) ? draft : path.endsWith('/online-report') ? [draft]
      : path === '/api/auth/me' ? user
      : path.endsWith('/rental-catalog') ? [{ id: 9, title: 'DHT11', measurementsJson: '["air_humidity"]',
        inventoryDeviceTypeId: 4, availableQuantity: 10, estimatedMonthlyRentVnd: 400000 },
      ...['UAV', 'UAV_GATEWAY'].map((deploymentRole, index) => ({
        id: 90 + index, inventoryDeviceTypeId: 90 + index, title: 'Farm ' + deploymentRole,
        sku: 'FARM-' + deploymentRole, deploymentRole, revision: 1,
        availableQuantity: 1, estimatedMonthlyRentVnd: 1000, measurementsJson: '[]',
      }))]
      : path.endsWith('/crop-flex-policy') ? {
        policyVersionId: policyVersion, policyVersionCode: 'CROPFLEX-' + policyVersion,
        basic: { packageRateBps: 500, supportRateBps: 2000, supportMultiplier: 2 },
        standard: { packageRateBps: policyVersion === 1 ? 1000 : 1200, supportRateBps: 5000, supportMultiplier: 3 },
        premium: { packageRateBps: 1500, supportRateBps: 10000, supportMultiplier: 3 },
      } : path.endsWith('/site-visit') ? { channel: 'ONLINE' } : path === '/api/consultations/946' ? consultation : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/app/consultations/946/survey/edit')
  const popup = page.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  const radio = name => popup.getByRole('radio', { name })
  const button = name => popup.getByRole('button', { name, exact: true })
  const standard = radio(/^CropFlex Standard/)
  await expect(radio('Không đăng ký CropFlex')).toBeChecked()
  await expect(standard).toBeDisabled()
  await expect(popup.getByText('Không thể tải chính sách CropFlex.')).toBeVisible()
  await button('Lưu nháp').click()
  await expect.poll(() => saves).toBe(1)
  failPolicy = false
  await button('Tải lại chính sách CropFlex').click()
  await expect(popup.getByText(/Phí đăng ký 10%/)).toBeVisible()
  await popup.getByLabel('Số lượng DHT11').fill('1')
  await expect(standard).toBeDisabled()
  await popup.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('12')
  await radio(/^CropFlex Basic/).check()
  await radio(/^CropFlex Premium/).check()
  await radio('Không đăng ký CropFlex').check()
  await standard.check()
  await expect(popup.getByRole('radio', { checked: true })).toHaveCount(1)
  await expect(popup.getByText(/480\.000/).first()).toBeVisible()
  await expect(popup.getByText(/1\.440\.000/)).toBeVisible()
  await expect(popup).toBeVisible()
  expect(await popup.evaluate(dialog => dialog.scrollWidth <= dialog.clientWidth + 1)).toBe(true)
  expect(await popup.locator('.online-zone-form').evaluate(panel => panel.scrollWidth <= panel.clientWidth + 1)).toBe(true)
  await button('Lưu nháp').click()
  await expect.poll(() => saves).toBe(2)
  expect(draft.content.draftEditor.zone.cropFlex.policyVersionId).toBe(1)
  await page.reload()
  await expect(standard).toBeChecked()
  policyVersion = 2
  await page.evaluate(() => window.dispatchEvent(new Event('focus')))
  const comparison = page.getByRole('dialog', { name: 'Chính sách CropFlex đã thay đổi' })
  await expect(comparison.getByText('Zone A')).toBeVisible()
  await expect(comparison.getByText(/CROPFLEX-1.*480\.000.*1\.440\.000/)).toBeVisible()
  await expect(comparison.getByText(/CROPFLEX-2.*576\.000.*1\.728\.000/)).toBeVisible()
  await comparison.getByRole('button', { name: 'Xem lại sau' }).click()
  await expect(standard).toBeChecked()
  await button('Đối chiếu chính sách').click()
  await comparison.getByRole('button', { name: 'Xác nhận chính sách mới' }).click()
  await expect(standard).toBeChecked()
  await expect(popup.getByText(/1\.728\.000/)).toBeVisible()
  expect(submits).toBe(0)
  expect(draft.content.zones).toHaveLength(0)
  await page.setViewportSize({ width: 1440, height: 900 })
  expect(await popup.evaluate(dialog => dialog.scrollWidth <= dialog.clientWidth + 1)).toBe(true)
  await button('Lưu khu vực').click()
  await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
  await expect.poll(() => draft.content.zones[0]?.cropFlex?.policyVersionId).toBe(2)
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await expect(page.getByText(/Tổng phí đăng ký CropFlex.*576\.000/)).toBeVisible()
  // The total also includes twelve months of the required shared UAV and gateway.
  await expect(page.getByText(/Tổng chi phí dự kiến.*5\.400\.000/)).toBeVisible()
  await expect(page.getByText('Gửi báo cáo thành công', { exact: true })).toHaveCount(0)
  await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt' }).click()
  const validation = page.getByRole('alert').filter({ hasText: 'Báo cáo chưa đủ điều kiện gửi' })
  await expect(validation).toContainText('Chưa nhập nhu cầu giám sát')
  expect(submits).toBe(0)
  await validation.getByRole('listitem').filter({ hasText: 'Chưa nhập nhu cầu giám sát' })
    .getByRole('button', { name: 'Chỉnh sửa', exact: true }).click()
  const monitoring = page.getByLabel('Nhu cầu giám sát', { exact: true })
  await expect(monitoring).toBeFocused()
  await monitoring.fill('Độ ẩm')
  await expect(monitoring).not.toHaveAttribute('aria-invalid', 'true')
  await page.getByRole('button', { name: '3. Tổng hợp và gửi báo cáo' }).click()
  await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt' }).click()
  await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
  const failure = page.getByRole('alert').filter({ hasText: 'Gửi báo cáo thất bại' })
  await expect(failure).toContainText('Máy chủ vẫn ghi nhận bản nháp')
  await expect(page.getByText('Gửi báo cáo thành công', { exact: true })).toHaveCount(0)
  rejectSubmit = false
  await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt' }).click()
  await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
  await expect.poll(() => submits).toBe(2)
  await expect(page.getByText('Gửi báo cáo thành công', { exact: true })).toHaveCount(1)
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page).toHaveURL('/app/consultations/946?section=survey')
})
