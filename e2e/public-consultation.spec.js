import { completeFixtureAccount, postFixtureAccount } from './account-mail.js'
import { publishRentalFixture, verifyRentalReport } from './rental-report-flow.js'
import { expect, test } from '@playwright/test'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'
import { readFile, writeFile } from 'node:fs/promises'
import { randomUUID } from 'node:crypto'
import { verifyRepair } from './complete-service.js'
import { verifyZoneRetrieval } from './zone-retrieval-flow.js'
import { verifyInstallationReturnVisit } from './installation-return-visit.js'

// This long scenario explicitly captures checkpoints. Streaming trace archives can race multiple contexts on Windows.
test.use({ actionTimeout: 15000, navigationTimeout: 30000, trace: 'off' })

test('activates the public Farm rental, declines a supplement, repairs a device, converts crops, renews and retrieves by Zone', async ({ page: admin, browser, request, baseURL }, testInfo) => {
  test.setTimeout(420000)
  const api = process.env.E2E_API_URL
  if (api !== 'http://127.0.0.1:5191' || process.env.E2E_PUBLIC_CONSULTATION_FIXTURE !== '1' ||
    !/^farm_auth_tests_[a-f0-9]{16}$/.test(process.env.E2E_TEST_DATABASE ?? '')) {
    throw new Error('Run the public consultation with E2E_PUBLIC_CONSULTATION_FIXTURE=1 and the isolated PayOS fixture.')
  }
  await assertIsolatedApi(api)
  await admin.goto('/dang-nhap')
  await admin.getByLabel('Email', { exact: true }).fill(process.env.SEED_ADMIN_EMAIL)
  await admin.locator('input[name=password]').fill(process.env.SEED_ADMIN_PASSWORD)
  await admin.locator('button[type=submit]').click()
  const search = admin.getByRole('searchbox', { name: 'Tìm kiếm trang trong không gian làm việc' })
  await search.fill('no-such-page-908')
  await expect(admin.getByRole('search').getByRole('status')).toHaveText('Không tìm thấy kết quả.')
  await search.press('Escape')
  await importWorkbook(admin, testInfo)
  await admin.getByRole('button', { name: /^Tài khoản / }).click()
  await admin.getByRole('link', { name: 'Nội dung trang chủ' }).click()
  const title = 'Cảm biến độ ẩm vườn'
  const sku = 'PUBLIC-SOIL-' + Date.now()
  const session = await request.post(api + '/api/auth/login', { data: {
    email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD,
  } })
  expect(session.ok()).toBe(true)
  const { data: adminAccount } = await session.json()
  const { accessToken } = adminAccount
  const received = await request.post(api + '/api/admin/inventory/imports', {
    headers: { Authorization: 'Bearer ' + accessToken },
    data: { newType: true, entries: [{ sku, deviceCode: sku + '-01', title, driverCode: 'SOIL_MOISTURE',
      technicalSpecifications: 'Cảm biến điện trở và ngõ ra analog.',
      image: { contentType: 'image/png', dataBase64: 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=' } }] },
  })
  expect(received.ok(), await received.text()).toBe(true)
  await admin.getByRole('button', { name: 'Thiết bị', exact: true }).click()
  await admin.getByRole('button', { name: 'Đăng sản phẩm' }).click()
  const posting = admin.getByRole('dialog')
  await posting.getByLabel('Tìm thiết bị trong kho').fill(sku)
  await posting.getByRole('button', { name: 'Tìm kiếm', exact: true }).click()
  await posting.getByRole('radio', { name: 'Chọn ' + sku, exact: true }).check()
  await posting.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await posting.getByLabel('Mô tả giới thiệu sản phẩm').fill('Theo dõi độ ẩm đất tại vùng rễ.')
  await posting.getByLabel('Giá thuê mỗi thiết bị/tháng (VNĐ)').fill('35000')
  await posting.getByRole('button', { name: 'Lưu bản nháp' }).click()
  await admin.getByLabel('Tìm theo tên, SKU hoặc model').fill(sku)
  const entry = admin.getByRole('row').filter({ has: admin.getByText(title, { exact: true }) })
  const openDetails = () => entry.getByRole('button', { name: 'Xem chi tiết' }).click()
  await expect(entry.getByText('Đã ẩn')).toBeVisible()
  const guest = await browser.newContext({ baseURL })
  try {
    const page = await guest.newPage()
    // The public homepage embeds external decorative media. Exercise local product requests only.
    await page.route(/^https:\/\//, route => route.abort())
    await page.goto('/')
    const listing = page.locator('#rental')
    await expect(listing.getByRole('heading', { name: title })).toHaveCount(0)
    await openDetails()
    await admin.getByRole('checkbox', { name: /Đã đối chiếu thông số/ }).check()
    await admin.getByRole('button', { name: 'Công khai nội dung' }).click()
    await expect(entry.getByText('Đang hiển thị')).toBeVisible()
    await page.reload()
    await expect(listing.getByRole('heading', { name: title })).toBeVisible()
    await expect(listing.locator('.homepage-equipment-card').filter({ hasText: title }).getByText(/35\.000/)).toBeVisible()
    await page.locator('.equipment-consultation').getByRole('link', { name: 'Tư vấn thiết bị' }).click()
    await page.getByRole('button', { name: 'Gửi yêu cầu', exact: true }).click()
    await expect(page.getByLabel('Họ tên')).toHaveJSProperty('validationMessage', 'Nhập họ tên.')
    await page.getByLabel('Số điện thoại').fill('abc123')
    await page.getByLabel('Email').fill('invalid')
    await page.getByRole('button', { name: 'Gửi yêu cầu', exact: true }).click()
    await expect(page.getByLabel('Số điện thoại')).toHaveJSProperty('validationMessage', 'Kiểm tra lại số điện thoại.')
    await expect(page.getByLabel('Email')).toHaveJSProperty('validationMessage', 'Kiểm tra lại email.')
    await page.getByLabel('Email').fill('customer@example.test')
    await page.getByLabel('Họ tên').fill('Khách tư vấn')
    await page.getByLabel('Hình thức tư vấn').selectOption('ONLINE')
    await page.getByLabel('Số điện thoại').fill('0901234567')
    await page.getByLabel('Vị trí nông trại').fill('Đồng Tháp')
    await page.getByLabel('Diện tích (ha)').fill('4')
    await page.getByLabel('Loại cây đang trồng').fill('Lúa')
    await page.getByLabel('Dịch vụ cần tư vấn').fill('Thuê cảm biến độ ẩm')
    await page.getByLabel('Mô tả nhu cầu').fill('Cần tư vấn lắp đặt cảm biến cho vườn.')
    await page.getByRole('button', { name: 'Gửi yêu cầu', exact: true }).click()
    await expect(page.getByText(/Đã nhận yêu cầu #\d+/)).toBeVisible()
    const receipt = await page.getByText(/Đã nhận yêu cầu #\d+/).innerText()
    const consultationId = Number(receipt.match(/#(\d+)/)[1])
    await openDetails()
    await admin.getByRole('button', { name: 'Ẩn nội dung' }).click()
    await expect(entry.getByText('Đã ẩn')).toBeVisible()
    await page.goto('/')
    await expect(listing.getByRole('heading', { name: title })).toHaveCount(0)
    await verifyCurrentConsultation({ api, request, browser, admin, adminAccount, consultationId, baseURL, testInfo })
  } finally { await guest.close() }
})

async function importWorkbook(page, testInfo) {
  await page.goto('/app/inventory')
  await page.getByRole('button', { name: 'Nhập kho', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Nhập kho', exact: true })
  await dialog.getByRole('button', { name: 'Nhập Excel', exact: true }).click()
  const downloaded = page.waitForEvent('download')
  await dialog.getByRole('button', { name: 'Tải Excel mẫu', exact: true }).click()
  const empty = testInfo.outputPath('inventory-template.xlsx')
  await (await downloaded).saveAs(empty)
  await dialog.getByLabel('Tệp Excel').setInputFiles(empty)
  await dialog.getByRole('button', { name: 'Kiểm tra dữ liệu' }).click()
  await expect(dialog.getByRole('alert')).toContainText('Sửa tệp')
  await expect(dialog.getByRole('button', { name: 'Xác nhận nhập kho' })).toBeDisabled()
  if (process.env.E2E_PAYOS_PILOT_WORKBOOK) {
    await dialog.getByLabel('Tệp Excel').setInputFiles(process.env.E2E_PAYOS_PILOT_WORKBOOK)
    const checked = page.waitForResponse(response => response.url().endsWith('/imports/excel/preview'))
    await dialog.getByRole('button', { name: 'Kiểm tra dữ liệu' }).click()
    const response = await checked
    expect(response.ok(), await response.text()).toBe(true)
    const { data } = await response.json()
    expect(data.issues).toEqual([])
    expect(data.validDevices).toBe(4)
    expect(data.totalPurchaseValue).toBe(2650000)
  }
  await dialog.getByLabel('Tệp Excel').setInputFiles(process.env.E2E_PUBLIC_INVENTORY_WORKBOOK)
  await dialog.getByRole('button', { name: 'Kiểm tra dữ liệu' }).click()
  await expect(dialog.getByText(/10\/10 thiết bị hợp lệ/)).toBeVisible()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 950 })
    for (const tab of ['Danh_Muc', 'San_Pham', 'Nhap_Kho_Serial']) {
      await dialog.getByRole('tab', { name: tab, exact: true }).click()
      await expect(dialog.getByRole('table', { name: tab, exact: true })).toBeVisible()
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      const overflow = await dialog.evaluate(element => {
        const bounds = element.getBoundingClientRect()
        const controls = element.querySelectorAll('.inventory-workbook-form > :not(.inventory-workbook-tabs), .app-ui-table-scroll')
        return Math.max(0, ...[...controls].filter(control => control.getClientRects().length)
          .map(control => control.getBoundingClientRect().right - bounds.right))
      })
      expect(overflow, `Import controls fit in ${tab} at ${width}px`).toBeLessThanOrEqual(1)
      await page.screenshot({ path: testInfo.outputPath(`inventory-${tab}-${width}.png`), animations: 'disabled' })
    }
  }
  await page.setViewportSize({ width: 1440, height: 950 })
  await dialog.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
  await expect(dialog.getByText('PUBLIC-RENTAL-XLSX · 10 thiết bị')).toBeVisible()
  await dialog.getByRole('button', { name: 'Hoàn tất' }).click()
}

async function verifyCurrentConsultation({ api, request, browser, admin, adminAccount, consultationId, baseURL, testInfo }) {
  const path = '/consultations/' + consultationId
  const detail = '/app' + path
  const visit = path + '/site-visit'
  const auth = account => ({ Authorization: 'Bearer ' + account.accessToken })
  async function data(response) {
    expect(response.ok(), await response.text()).toBe(true)
    if (response.status() === 204) return null
    const body = await response.json()
    return body.items ?? body.data
  }
  const read = async (account, resource) => data(await request.get(api + '/api' + resource, { headers: auth(account) }))
  const write = async (account, resource, payload, method = 'POST') => data(await request.fetch(api + '/api' + resource,
    { headers: auth(account), method, data: payload }))
  const engineerEmail = `public-ae-${consultationId}@example.test`
  const password = 'Browser-public-consultation-49!'
  const staff = await data(await postFixtureAccount(request, api + '/api/users', { headers: auth(adminAccount),
    data: { email: engineerEmail, fullName: 'Kỹ sư hồ sơ công khai', password, roles: ['FarmEngineer'] } }))
  const engineer = await data(await request.post(api + '/api/auth/login', { data: { email: engineerEmail, password } }))
  const aeContext = await browser.newContext({ baseURL, viewport: { width: 1440, height: 960 } })
  try {
    await aeContext.route(url => url.origin !== new URL(baseURL).origin, route => route.abort())
    const ae = await aeContext.newPage()
    await admin.goto(detail + '?section=assignment')
    await admin.getByRole('button', { name: 'Phân công AE', exact: true }).click()
    const assignment = admin.getByRole('dialog')
    await assignment.getByRole('radio', { name: new RegExp(staff.fullName) }).check()
    await assignment.getByRole('button', { name: 'Phân công', exact: true }).click()
    await expect.poll(async () => (await read(adminAccount, path)).status).toBe('PENDING_ACCEPTANCE')
    const unassignedReport = await request.get(api + '/api' + path + '/online-report')
    expect(unassignedReport.status()).toBe(401)
    await ae.goto('/dang-nhap')
    await ae.getByLabel('Email', { exact: true }).fill(engineerEmail)
    await ae.locator('input[name=password]').fill(password)
    await ae.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    await expect(ae).toHaveURL(/\/app\/dashboard$/)
    await ae.goto(detail + '?section=assignment')
    await ae.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
    await expect.poll(async () => (await read(engineer, visit)).processingChannel).toBe('ONLINE')
    expect(await read(engineer, path)).toMatchObject({ status: 'IN_PROGRESS', engineerId: staff.id, preferredChannel: 'ONLINE' })
    await ae.goto(detail + '?section=survey')
    await ae.getByRole('link', { name: 'Tạo báo cáo khảo sát' }).click()
    await ae.getByLabel('Tên trang trại').fill('Vườn kiểm thử từ danh mục')
    await ae.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
    await expect.poll(async () => (await read(engineer, path + '/online-report'))[0]?.status).toBe('Draft')
    await ae.goto(detail + '?section=survey')
    const version = (await read(engineer, visit)).processingVersion
    const rental = await publishRentalFixture({ admin: adminAccount, read, write, suffix: 'PUBLIC-MF01', fromInventory: true })
    const secondaryRental = await publishRentalFixture({ admin: adminAccount, read, write, suffix: 'PUBLIC-MF01-SECOND', fromInventory: true })
    const gateway = await publishRentalFixture({ admin: adminAccount, read, write, suffix: 'PUBLIC-MF01-GATEWAY',
      title: 'Sensor Gateway kiểm thử PUBLIC-MF01-GATEWAY', monthlyRent: 4000, fromInventory: true })
    const uav = await publishRentalFixture({ admin: adminAccount, read, write, suffix: 'PUBLIC-MF01-UAV',
      title: 'UAV kiểm thử PUBLIC-MF01', monthlyRent: 10000, fromInventory: true })
    const uavGateway = await publishRentalFixture({ admin: adminAccount, read, write, suffix: 'PUBLIC-MF01-UAV-GATEWAY',
      title: 'UAV Gateway kiểm thử PUBLIC-MF01', monthlyRent: 4000, fromInventory: true })
    await verifyRentalReport({ ae, admin: adminAccount, engineer, request, api, path, detail, visit, version,
      auth, read, open: async () => { await admin.goto(detail + '?section=survey'); return admin },
      onSite: false, rental, secondaryRental, gateway, farmKit: [uav, uavGateway] })

    const [plan] = await read(adminAccount, path + '/proposals')
    expect(plan.status).toBe('WAITING_DEPOSIT')
    const payment = path + '/proposals/' + plan.id + '/deposit-payment/details'
    const paymentDetails = await read(adminAccount, payment)
    const order = paymentDetails.currentCheckout
    expect(new URL(order.checkoutUrl).hostname).toBe('payos.invalid')
    expect(paymentDetails.holds.find(hold => hold.id === paymentDetails.currentHoldId)?.status).toBe('Temporary')
    await data(await request.post(api + '/api/payments/payos/webhook', { data: {
      Success: true, Code: '00', OrderCode: order.orderCode, Amount: paymentDetails.depositOverview.initialPaymentVnd,
      PaymentLinkId: order.paymentLinkId, Reference: 'public-consultation-fixture', TransactionDateTime: new Date().toISOString(),
    } }))
    await expect.poll(async () => (await read(adminAccount, path + '/proposals'))[0].status).toBe('DEPOSIT_CONFIRMED')
    const confirm = '/installation-dossiers/' + plan.id + '/confirm-paid'
    const denied = await request.post(api + '/api' + confirm, { headers: auth(engineer), data: { expectedRevision: plan.revision } })
    expect(denied.status()).toBe(403)
    const dossier = await write(adminAccount, confirm, { expectedRevision: plan.revision })
    expect(dossier.installationRequestId).toBeGreaterThan(0)
    const installation = await read(adminAccount, '/installation-requests/' + dossier.installationRequestId)
    expect(installation.proposalId).toBe(plan.id)
    const customerEmail = 'customer@example.test'
    await completeFixtureAccount(customerEmail, password)
    const owner = await data(await request.post(api + '/api/auth/login', { data: { email: customerEmail, password } }))
    const gatePath = '/electronic-rentals/assignment/' + dossier.installationRequestId
    const { contractId } = await read(adminAccount, gatePath)
    const contract = '/electronic-rentals/' + contractId
    expect((await read(owner, contract)).proposalId).toBe(plan.id)
    await write(adminAccount, '/electronic-rentals/terms', {
      company: 'Trang trại kiểm thử', address: 'Đồng Tháp', taxId: 'FIXTURE', representative: 'Người quản lý',
      contact: 'support@example.test',
      terms: [
        'Hai bên đối chiếu chủng loại, số lượng và vị trí của thiết bị theo bản vẽ lắp đặt.',
        'Bên thuê phối hợp nghiệm thu và liên hệ bộ phận hỗ trợ khi phát sinh sự cố kỹ thuật.',
        'Lịch bảo trì, thay đổi phạm vi và thu hồi thiết bị được xác nhận trong hồ sơ dịch vụ.',
        'Hệ thống ghi phiên bản và mã xác thực khi các bên ký hợp đồng điện tử.',
      ].join('\n'),
    })
    await write(owner, contract + '/tenant', { name: 'Khách tư vấn', identityNumber: '000000000001',
      phone: '0901234567', email: customerEmail, address: 'Địa chỉ kiểm thử, Đồng Tháp' })
    const tenant = await read(adminAccount, contract + '/tenant')
    await write(adminAccount, contract + '/tenant/review', { revision: tenant.revision, approve: true })
    await write(adminAccount, contract + '/publish')
    const { document } = await read(owner, contract)
    const pdf = await request.get(api + '/api' + contract + '/documents/' + document.version, { headers: auth(owner) })
    expect(pdf.status()).toBe(200)
    expect(pdf.headers()['content-type']).toContain('application/pdf')
    await write(owner, contract + '/confirm', { version: document.version, sha256: document.sha256, agreed: true })
    expect((await read(owner, contract)).document.acceptedAt).toBeTruthy()
    expect((await read(owner, '/device-incidents/reportable-contracts')).some(row => row.electronicRentalId === contractId)).toBe(false)
    const technicianEmail = `public-technician-${consultationId}@example.test`
    const technicianUser = await data(await postFixtureAccount(request, api + '/api/users', { headers: auth(adminAccount),
      data: { email: technicianEmail, password, fullName: 'Kỹ thuật viên lắp đặt công khai', roles: ['Technician'] } }))
    const technician = await data(await request.post(api + '/api/auth/login', { data: { email: technicianEmail, password } }))
    const office = await write(adminAccount, '/site-visit-offices', {
      name: 'Trụ sở kiểm thử lắp đặt', mapsUrl: 'https://www.google.com/maps?q=10,105',
    })
    const appointmentAt = new Date(Date.now() + 4 * 3600000).toISOString()
    const job = await write(adminAccount, `/installation-requests/${installation.id}/jobs`, {
      technicianId: technicianUser.id, scheduledAt: appointmentAt, note: 'Lắp thiết bị theo hợp đồng đã ký',
      trip: { officeCode: office.code, appointmentAt, preparationMinutes: 20, installationMinutes: 30 },
    })
    const installationJob = `/installation-jobs/${job.id}`
    await write(technician, installationJob + '/assignment-response', { expectedRevision: job.revision, accept: true })
    const stockPath = installationJob + '/stock-preparation'
    let stockPreparation = await read(technician, stockPath)
    expect(stockPreparation.requirements).toHaveLength(6)
    const firstSpare = rental.sku + '-FIRST-SPARE'
    const returnMain = rental.sku + '-RETURN-MAIN'
    const returnSpare = rental.sku + '-RETURN-SPARE'
    for (const serial of [firstSpare, returnMain, returnSpare])
      await write(adminAccount, '/admin/inventory/imports', { entries: [{ sku: rental.sku, deviceCode: serial }] })
    const quantities = await write(technician, stockPath + '/quantities', { expectedRevision: stockPreparation.jobRevision,
      spares: [{ typeId: rental.type.id, quantity: 1, reason: 'Thiết bị dự phòng cho chuyến đầu' }] })
    await write(adminAccount, `/admin/inventory/stock-requests/${quantities.report.id}/review`,
      { expectedVersion: quantities.report.version, approve: true })
    stockPreparation = await read(technician, stockPath)
    const products = new Map([rental, secondaryRental, gateway, uav, uavGateway].map(product => [product.type.id, product.sku]))
    const issuedByType = new Map()
    const entries = stockPreparation.requirements.map(row => ({
      proposalLineId: row.lineId, typeId: row.typeId,
      serials: Array.from({ length: row.quantity }, () => {
        const next = (issuedByType.get(row.typeId) ?? 0) + 1
        issuedByType.set(row.typeId, next)
        return products.get(row.typeId) + '-0' + next
      }),
    }))
    entries.push({ typeId: rental.type.id, serials: [firstSpare], reason: 'Thiết bị dự phòng cho chuyến đầu' })
    if (stockPreparation.serialEntryOpensAt) {
      await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(Date.parse(stockPreparation.serialEntryOpensAt) + 5000))
    }
    const stock = await write(technician, stockPath + '/submit', { expectedRevision: stockPreparation.jobRevision, entries })
    await write(adminAccount, `/admin/inventory/stock-requests/${stock.report.id}/review`, { expectedVersion: stock.report.version, approve: true })
    const field = installationJob + '/field-work'
    const start = await read(technician, field)
    await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(Date.parse(appointmentAt)))
    await write(technician, field + '/trip/depart', { expectedRevision: start.revision })
    const image = { contentType: 'image/png', dataBase64: 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=' }
    await write(technician, field + '/trip/arrive', { expectedRevision: (await read(technician, field)).revision, images: [image] })
    await write(technician, field + '/trip/start-installation', { expectedRevision: (await read(technician, field)).revision })
    const work = await read(technician, field)
    expect(work.trips.at(-1).installationStartedAt).toBeTruthy()
    const survey = work.surveyGeometry
    const confirmSurveyBoundary = boundary => ({ boundary, method: 'SURVEY_CONFIRMED', confirmedOnSite: true })
    await write(technician, field + '/reports/draft', {
      expectedRevision: work.revision,
      complete: false,
      geometry: {
        farmId: survey.farmId,
        farm: confirmSurveyBoundary(survey.boundary),
        zones: survey.zones.map(zone => ({ zoneId: zone.id, shape: confirmSurveyBoundary(zone.boundary) })),
      },
    }, 'PUT')
    const unusedPoints = new Set(survey.proposedDevicePoints)
    const farmCorners = survey.boundary.coordinates[0].slice(0, -1)
    expect(farmCorners).toHaveLength(3)
    const [farmLongitude, farmLatitude] = farmCorners[0].map((_, axis) =>
      farmCorners.reduce((sum, point) => sum + point[axis], 0) / farmCorners.length)
    expect(work.canConfigureFarm).toBe(true)
    const hardware = new Map()
    for (const device of work.devices) {
      if (device.lineId == null) continue
      const role = device.deploymentRole
      const isFarm = device.equipmentScope === 'FARM'
      const point = isFarm ? null : [...unusedPoints].find(candidate =>
        candidate.proposalLineId === device.lineId && candidate.zoneId === device.zoneId)
      if (isFarm) expect(['UAV', 'UAV_GATEWAY']).toContain(role)
      else {
        expect(point, 'Each Zone serial must match its approved placement point').toBeTruthy()
        unusedPoints.delete(point)
      }
      const kind = role === 'UAV' ? 'uav' : role === 'SENSOR' ? 'sensor' : 'gateway'
      if (kind === 'uav') {
        hardware.set(device.serialId, await write(adminAccount, '/uavs', {
          code: device.serial, name: device.name, status: 'READY',
        }))
      } else if (kind === 'gateway') {
        hardware.set(device.serialId, await write(adminAccount, '/gateways', {
          code: device.serial, name: device.name, gatewayType: role, status: 'OFFLINE',
        }))
      }
      await write(technician, field + '/devices/' + device.serialId, {
        expectedRevision: (await read(technician, field)).revision, kind,
        hardwareCode: kind === 'sensor' ? null : device.serial,
        latitude: isFarm ? role === 'UAV' ? farmLatitude : null : point.latitude,
        longitude: isFarm ? role === 'UAV' ? farmLongitude : null : point.longitude,
        proposedPointKey: point?.key ?? null, functionalCheck: false,
      }, 'PUT')
    }
    const placed = await read(technician, field)
    const assignedDevices = placed.devices.filter(device => device.lineId != null)
    expect(assignedDevices).toHaveLength(7)
    expect(assignedDevices.every(device => device.positionConfirmed)).toBe(true)
    expect(unusedPoints.size).toBe(0)
    const zoneDevices = assignedDevices.filter(device => device.equipmentScope === 'ZONE')
    expect(zoneDevices).toHaveLength(5)
    for (const device of zoneDevices) {
      const point = survey.proposedDevicePoints.find(candidate => candidate.key === device.proposedPointKey)
      expect(point).toMatchObject({ proposalLineId: device.lineId, zoneId: device.zoneId })
      expect(device.latitude).toBeCloseTo(point.latitude, 6)
      expect(device.longitude).toBeCloseTo(point.longitude, 6)
    }
    const farmDevices = assignedDevices.filter(device => device.equipmentScope === 'FARM')
    expect(farmDevices.map(device => device.deploymentRole).sort()).toEqual(['UAV', 'UAV_GATEWAY'])
    expect(farmDevices.every(device => device.proposedPointKey == null)).toBe(true)
    const farmUav = farmDevices.find(device => device.deploymentRole === 'UAV')
    expect(farmUav.latitude).toBeCloseTo(farmLatitude, 6)
    expect(farmUav.longitude).toBeCloseTo(farmLongitude, 6)
    expect(farmDevices.find(device => device.deploymentRole === 'UAV_GATEWAY'))
      .toMatchObject({ latitude: null, longitude: null })
    expect(placed.canComplete).toBe(false)
    const gatewayCredentials = await testAndActivateFarm({ api, request, data, read, write, auth, adminAccount, technician, owner, field,
      image, placed, hardware, job, contract, paymentReference: consultationId,
      returnVisit: { stockPath, officeCode: office.code, appointmentAt, firstSpare, returnMain, returnSpare,
        admin, browser, baseURL, testInfo } })
    const ownerContext = await browser.newContext({ baseURL, viewport: { width: 1440, height: 940 } })
    try {
      await restrictBrowserApi(ownerContext, baseURL, api)
      await ownerContext.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), owner)
      const ownerPage = await ownerContext.newPage()
      await verifyRepair({ browser, request, baseURL, origin: api, owner: ownerPage, session: owner, electronicId: contractId,
        testInfo, technicianEmail, technicianPassword: password })
      const zoneId = (await Promise.all([...new Set(placed.devices.map(device => device.zoneId).filter(Boolean))]
        .map(id => read(owner, '/crop-conversions/zones/' + id + '/eligibility')))).find(zone => zone.cropFlex.limitVnd > 0)?.zoneId
      expect(zoneId).toBeTruthy()
      await test.step('Owner declines the supplement after opening mock checkout', () =>
        verifyDeclinedSupplement({ read, write, adminAccount, owner, ownerPage, zoneId, officeCode: office.code, rental, testInfo }))
      await verifyNoWorkConversion({ read, write, admin, adminAccount, engineer, owner, ownerPage, zoneId, testInfo })
      await verifyFieldConversion({ api, request, data, read, write, admin, adminAccount, engineer, owner, ownerPage,
        technician, officeCode: office.code, zoneId, image, testInfo, placed, gatewayCredentials, rental })
      const conversionList = '/crop-conversions?electronicRentalId=' + contractId
      const conversions = await read(owner, conversionList)
      expect(conversions).toHaveLength(2)
      expect(conversions.every(row => row.electronicRentalId === contractId && row.status === 'Completed')).toBe(true)
      expect(await read(owner, '/crop-conversions?electronicRentalId=2147483647')).toEqual([])
      await ownerPage.goto('/app/rental-contracts/electronic/' + contractId)
      await expect(ownerPage.getByRole('link', { name: 'Chuyển cây #' + conversions[0].id + ' · ' + conversions[0].zone })).toBeVisible()
      await test.step('Owner renews the active Zone', () =>
        verifyRentalRenewal({ api, request, data, read, admin, adminAccount, owner, ownerPage, contract, zoneId, testInfo }))
      await test.step('Owner declines a new crop conversion', () =>
        verifyDeclinedConversion({ read, write, adminAccount, engineer, owner, ownerPage, zoneId }))
      await test.step('Admin assists the expired Zone renewal', () =>
        verifyAssistedRenewal({ api, request, data, read, admin, adminAccount, owner, ownerPage, contract, zoneId }))
      const otherZone = (await read(adminAccount, contract)).zonePeriods.find(term => term.zoneId !== zoneId)
      const sharedGateway = placed.devices.find(device => device.deploymentRole === 'UAV_GATEWAY')
      await test.step('Retrieve the expired Zone and preserve the shared Gateway', () =>
        verifyZoneRetrieval({ api, browser, baseURL, request, data, read, admin, adminAccount, technician, contract,
          zoneId: otherZone.zoneId, checkZoneId: zoneId, owner, gateway: hardware.get(sharedGateway.serialId),
          gatewayHeaders: gatewayCredentials.get(sharedGateway.serialId), officeCode: office.code, image, testInfo }))
      await test.step('Retrieve the final Zone after its term ends', () =>
        verifyZoneRetrieval({ api, browser, baseURL, read, admin, adminAccount, technician, contract, zoneId,
          officeCode: office.code, image, testInfo }))
    } finally {
      await ownerContext.close()
    }
  } finally {
    await aeContext.close()
  }
}

async function verifyRentalRenewal({ api, request, data, read, admin, adminAccount, owner, ownerPage, contract, zoneId, testInfo }) {
  const path = contract + '/renewals'
  const screen = '/app/rental-contracts/electronic/' + contract.split('/').at(-1) + '?renewZone=' + zoneId
  const before = await read(owner, contract)
  const initialZone = before.zonePeriods.find(zone => zone.zoneId === zoneId)
  await ownerPage.goto(screen)
  const renewal = ownerPage.getByRole('heading', { name: 'Gia hạn thuê theo khu vực' })
  await expect(renewal).toBeVisible()
  await ownerPage.getByRole('button', { name: 'Gia hạn ngay' }).click()
  await ownerPage.getByRole('dialog').getByLabel('Thời lượng gia hạn').fill('1')
  await ownerPage.getByRole('dialog').getByRole('button', { name: 'Gửi yêu cầu' }).click()
  await expect.poll(async () => (await read(owner, path)).requests[0]?.status).toBe('PendingAdminApproval')
  await admin.goto(screen)
  await admin.getByRole('button', { name: 'Duyệt báo giá' }).click()
  await admin.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click()
  await expect.poll(async () => (await read(adminAccount, path)).requests[0]?.status).toBe('PendingOwnerConfirmation')
  await ownerPage.reload()
  await ownerPage.getByRole('button', { name: 'Xác nhận báo giá' }).click()
  await ownerPage.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click()
  await expect(ownerPage.getByRole('link', { name: 'Mở liên kết PayOS' })).toBeVisible()
  const payment = (await read(owner, path)).requests[0]
  const link = new URL(payment.checkoutUrl)
  expect(link.hostname).toBe('payos.invalid')
  expect(payment.deadlineAt).toBe(initialZone.endsAt)
  await data(await request.post(api + '/api/payments/payos/webhook', { data: {
    Success: true, Code: '00', OrderCode: Number(payment.orderCode), Amount: payment.amountVnd,
    PaymentLinkId: link.pathname.slice(1), Reference: 'RENEWAL-' + payment.orderCode, TransactionDateTime: payment.createdAt,
  } }))
  await expect.poll(async () => {
    const row = (await read(owner, path)).requests[0]
    return { status: row.status, issue: row.issue }
  }).toEqual({ status: 'Completed', issue: null })
  const updated = await read(owner, contract)
  expect(updated.depositVnd).toBe(before.depositVnd)
  expect(updated.cropFlexVnd).toBe(before.cropFlexVnd)
  expect(updated.document.sha256).toBe(before.document.sha256)
  expect(Date.parse(updated.zonePeriods.find(zone => zone.zoneId === zoneId).endsAt)).toBeGreaterThan(Date.parse(initialZone.endsAt))
  expect(updated.zonePeriods.filter(zone => zone.zoneId !== zoneId)).toEqual(before.zonePeriods.filter(zone => zone.zoneId !== zoneId))
  await ownerPage.reload()
  const completedRenewal = ownerPage.locator('#rental-renewals details').filter({
    has: ownerPage.locator('summary').filter({ hasText: new RegExp('^#' + payment.id + ' ·') }),
  })
  await expect(completedRenewal).toBeVisible()
  if (!(await completedRenewal.evaluate(element => element.open))) await completedRenewal.locator('summary').click()
  await expect(completedRenewal.getByRole('button', { name: 'Xem phụ lục' })).toBeVisible()
  for (const width of [390, 768, 1440]) {
    await ownerPage.setViewportSize({ width, height: 940 })
    await renewal.scrollIntoViewIfNeeded()
    expect(await ownerPage.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
    await ownerPage.screenshot({ path: testInfo.outputPath('rental-renewal-' + width + '.png'), animations: 'disabled' })
  }
}

async function verifyAssistedRenewal({ api, request, data, read, admin, adminAccount, owner, ownerPage, contract, zoneId }) {
  const path = contract + '/renewals'
  const before = await read(owner, contract)
  const expired = before.zonePeriods.find(zone => zone.zoneId !== zoneId)
  const now = new Date(Date.parse(expired.endsAt) + 60 * 60 * 1000)
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(now.getTime()))
  await admin.clock.setFixedTime(now)
  await ownerPage.clock.setFixedTime(now)
  const screen = '/app/rental-contracts/electronic/' + contract.split('/').at(-1) + '?renewZone=' + expired.zoneId
  await ownerPage.goto(screen, { waitUntil: 'domcontentloaded' })
  await expect(ownerPage.getByRole('heading', { name: 'Gia hạn thuê theo khu vực' })).toBeVisible()
  await expect(ownerPage.getByRole('button', { name: 'Hỗ trợ gia hạn sau hạn' })).toHaveCount(0)
  await admin.goto(screen, { waitUntil: 'domcontentloaded' })
  await admin.getByRole('button', { name: 'Hỗ trợ gia hạn sau hạn' }).click()
  const dialog = admin.getByRole('dialog')
  await dialog.getByLabel('Thời lượng gia hạn').fill('1')
  await dialog.getByLabel('Đơn vị').selectOption('days')
  await dialog.getByLabel('Lý do').fill('Customer accepted the assisted renewal.')
  await dialog.getByRole('button', { name: 'Tạo yêu cầu và liên kết 24 giờ' }).click()
  await expect(admin.getByRole('link', { name: 'Mở liên kết PayOS' })).toBeVisible()
  const payment = (await read(adminAccount, path)).requests.find(row => row.zoneId === expired.zoneId)
  expect(payment.assisted).toBe(true)
  expect(Date.parse(payment.deadlineAt) - now.getTime()).toBe(24 * 60 * 60 * 1000)
  const link = new URL(payment.checkoutUrl)
  expect(link.hostname).toBe('payos.invalid')
  await data(await request.post(api + '/api/payments/payos/webhook', { data: {
    Success: true, Code: '00', OrderCode: Number(payment.orderCode), Amount: payment.amountVnd,
    PaymentLinkId: link.pathname.slice(1), Reference: 'ASSISTED-' + payment.orderCode, TransactionDateTime: payment.createdAt,
  } }))
  await expect.poll(async () => {
    const row = (await read(owner, path)).requests.find(item => item.id === payment.id)
    return { status: row.status, issue: row.issue }
  }).toEqual({ status: 'Completed', issue: null })
  const after = (await read(owner, path)).requests.find(item => item.id === payment.id)
  expect(Date.parse(after.effectiveFrom)).toBe(now.getTime())
  expect(Date.parse(after.effectiveUntil)).toBe(now.getTime() + 24 * 60 * 60 * 1000)
  expect(after.hasAppendix).toBe(true)
}

async function offerConversion({ read, write, adminAccount, engineer, owner, zoneId, crop, field, officeCode, completionDate, newProduct }) {
  const zonePath = '/crop-conversions/zones/' + zoneId
  const before = await read(owner, zonePath + '/eligibility')
  expect(before.devices.length).toBeGreaterThan(0)
  const id = await write(owner, zonePath, { crop })
  const path = '/crop-conversions/' + id
  const created = await read(owner, path)
  const consultation = '/consultations/' + created.request.consultationId
  const assignment = await write(adminAccount, consultation + '/assign', { engineerId: engineer.user.id })
  await write(engineer, consultation + '/assignment-response', { assignmentId: assignment.assignment.id, accept: true })
  let channel = await read(engineer, consultation + '/site-visit')
  if (channel.processingChannel !== 'ONLINE') {
    await write(engineer, consultation + '/channel', { channel: 'ONLINE', expectedRevision: channel.revision,
      expectedProcessingVersion: channel.processingVersion }, 'PUT')
    channel = await read(engineer, consultation + '/site-visit')
  }
  const report = consultation + '/online-report'
  const draft = await write(engineer, report + '/draft', { expectedVersion: 0, expectedProcessingVersion: channel.processingVersion,
    content: { farmName: before.farm, address: 'Cần Thơ', areaUnit: 'ha', crop, description: 'Giữ nguyên cấu hình thiết bị.',
      monitoringNeeds: 'Nhiệt độ', verification: 'CUSTOMER', zones: [{ key: randomUUID(), name: before.zone, crop,
        growth: 'Cây con', description: 'Giữ thiết bị đang thuê', cropCondition: 'Bình thường', power: 'UNKNOWN',
        monitoring: [], notes: 'Không có công tác hiện trường', verification: 'CUSTOMER' }] } }, 'PUT')
  const submitted = await write(engineer, report + '/submit',
    { expectedVersion: draft.version, expectedProcessingVersion: channel.processingVersion })
  await write(adminAccount, report + '/review', { expectedVersion: submitted.version, approve: true })
  const plan = await write(engineer, path + '/plan', { expectedVersion: 0, input: {
    completionDate, officeCode, configureZone: false,
    lines: [...before.devices.map(device => ({ setupId: device.setupId, action: device.setupId === field ? 1 : 0, quantity: 0,
      reason: device.setupId === field ? 'Di chuyển trong Zone để phù hợp cây mới.' : null })),
    ...(newProduct ? [{ action: 4, productId: newProduct, quantity: 1, reason: 'Bổ sung phép đo cho cây mới' }] : [])],
  } }, 'PUT')
  await write(engineer, path + '/plan/' + plan.version + '/submit')
  await write(adminAccount, path + '/plan/review', { version: plan.version, approve: true })
  return { before, path, zonePath }
}

const vietnamDay = value => new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh',
  year: 'numeric', month: '2-digit', day: '2-digit' }).format(value)

const fixtureTime = async () => Number(await readFile(process.env.E2E_PAID_CLOCK_FILE, 'utf8'))

async function verifyDeclinedSupplement({ read, write, adminAccount, owner, ownerPage, zoneId, officeCode, rental, testInfo }) {
  const requests = '/rental-supplements'
  const eligibility = requests + '/zones/' + zoneId + '/eligibility'
  const input = { zoneId, revision: 0, lines: [{ productId: rental.product.id, quantity: 1 }] }
  await write(adminAccount, '/admin/inventory/imports', { entries: [{ sku: rental.sku, deviceCode: rental.sku + '-B911' }] })
  const id = await write(owner, requests, input)
  const path = requests + '/' + id
  await write(adminAccount, path + '/quotes', {
    revision: (await read(adminAccount, path)).revision, officeCode,
    estimatedCompletion: new Date(await fixtureTime() + 6 * 86400000).toISOString(), configurationRequired: true,
  })
  await ownerPage.goto('/app' + path)
  await ownerPage.getByRole('checkbox', { name: /Tôi đồng ý với thiết bị/ }).check()
  await ownerPage.getByRole('button', { name: 'Đồng ý báo phí' }).click()
  await ownerPage.getByRole('button', { name: 'Thanh toán phí dịch vụ' }).click()
  const payLink = ownerPage.getByRole('link', { name: 'Mở trang thanh toán' })
  await expect(payLink).toBeVisible()
  expect(new URL(await payLink.getAttribute('href')).hostname).toBe('payos.invalid')
  const reason = 'Đã điều chỉnh kế hoạch thuê thiết bị.'
  await ownerPage.getByRole('button', { name: 'Từ chối báo giá' }).click()
  const dialog = ownerPage.getByRole('dialog', { name: 'Từ chối báo giá thuê bổ sung' })
  await dialog.getByLabel('Lý do từ chối (không bắt buộc)').fill(reason)
  for (const width of [390, 768, 1440]) {
    await ownerPage.setViewportSize({ width, height: 920 })
    await expect(dialog.getByRole('button', { name: 'Xác nhận từ chối' })).toBeVisible()
    expect(await ownerPage.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await ownerPage.screenshot({ path: testInfo.outputPath('supplement-decline-' + width + '.png'), animations: 'disabled' })
  }
  await dialog.getByRole('button', { name: 'Xác nhận từ chối' }).click()
  await expect(ownerPage.getByText('Đã hủy', { exact: true })).toBeVisible()
  await expect(ownerPage.getByText(reason, { exact: false }).first()).toBeVisible()
  await expect(payLink).toHaveCount(0)
  const row = await read(owner, path)
  expect(row.installationRequestId).toBeNull()
  expect(row.quotes[0]).toMatchObject({ declineReason: reason })
  expect((await read(owner, eligibility)).openRequestId).toBeNull()
}

async function verifyNoWorkConversion({ read, write, admin, adminAccount, engineer, owner, ownerPage, zoneId, testInfo }) {
  const crop = 'Dưa lưới kiểm thử'
  const { before, path, zonePath } = await offerConversion({ read, write, adminAccount, engineer, owner, zoneId, crop,
    completionDate: vietnamDay(await fixtureTime() + 86400000) })
  await ownerPage.goto('/app' + path)
  await ownerPage.getByRole('checkbox', { name: /Tôi đồng ý với phương án/ }).check()
  await ownerPage.getByRole('button', { name: 'Xác nhận báo giá dự kiến' }).click()
  await expect.poll(async () => (await read(owner, path)).request.status).toBe('ReadyWithoutFieldWork')
  expect((await read(owner, zonePath + '/eligibility')).crop).toBe(before.crop)
  await admin.goto('/app' + path)
  await admin.getByRole('button', { name: 'Ghi nhận kết quả chuyển đổi' }).click()
  const dialog = admin.getByRole('dialog', { name: 'Ghi nhận kết quả chuyển đổi' })
  await dialog.getByLabel('Kết quả thực hiện').fill('Giữ nguyên toàn bộ thiết bị và cấu hình đang vận hành.')
  await dialog.getByRole('button', { name: 'Ghi nhận kết quả chuyển đổi' }).click()
  await expect.poll(async () => (await read(owner, path)).request.status).toBe('AwaitingOwnerResult')

  for (const width of [1440, 768, 390]) {
    await ownerPage.setViewportSize({ width, height: 920 })
    await ownerPage.goto('/app' + path)
    const confirm = ownerPage.getByRole('button', { name: 'Xác nhận kết quả', exact: true })
    await expect(confirm).toBeDisabled()
    await confirm.scrollIntoViewIfNeeded()
    await ownerPage.screenshot({ path: testInfo.outputPath('crop-result-' + width + '.png'), animations: 'disabled' })
  }
  await ownerPage.getByRole('checkbox', { name: 'Tôi đồng ý với kết quả chuyển đổi đã ghi nhận.' }).check()
  await ownerPage.getByRole('button', { name: 'Xác nhận kết quả', exact: true }).click()
  await expect.poll(async () => (await read(owner, path)).request.status).toBe('Completed')
  const after = await read(owner, zonePath + '/eligibility')
  const completed = await read(owner, path)
  expect(after.crop).toBe(crop)
  expect(after.devices).toEqual(before.devices)
  expect(after.cropFlex).toEqual(before.cropFlex)
  expect(after.openRequestId).toBeNull()
  expect(completed.result.snapshot).toMatchObject({ customerPayableVnd: 0, supportUsedVnd: 0 })
  expect(completed.result.completedAt).toBeTruthy()
  expect(completed.estimate.installationRequestId).toBeNull()
}

async function verifyDeclinedConversion({ read, write, adminAccount, engineer, owner, ownerPage, zoneId }) {
  const crop = 'Cây thử từ chối'
  const { before, path, zonePath } = await offerConversion({ read, write, adminAccount, engineer, owner, zoneId, crop,
    completionDate: vietnamDay(await fixtureTime() + 72 * 3600000) })
  await ownerPage.goto('/app' + path)
  await ownerPage.getByRole('button', { name: 'Từ chối báo giá', exact: true }).click()
  const dialog = ownerPage.getByRole('dialog', { name: 'Từ chối báo giá' })
  await dialog.getByLabel('Nhóm lý do').selectOption('NO_DEMAND')
  await dialog.getByLabel('Giải thích chi tiết').fill('Chủ vườn giữ phương án hiện tại.')
  await dialog.getByRole('button', { name: 'Từ chối báo giá', exact: true }).click()
  await expect.poll(async () => (await read(owner, path)).request.status).toBe('EstimateDeclined')
  expect((await read(owner, zonePath + '/eligibility')).crop).toBe(before.crop)
  expect(await read(owner, path + '/payments')).toEqual([])
}

async function verifyFieldConversion({ api, request, data, read, write, admin, adminAccount, engineer, owner, ownerPage,
  technician, officeCode, zoneId, image, testInfo, placed, gatewayCredentials, rental }) {
  const zoneBefore = await read(owner, '/crop-conversions/zones/' + zoneId + '/eligibility')
  const target = zoneBefore.devices.find(device => device.sensorNodeId)
  expect(target).toBeTruthy()
  const appointment = new Date(await fixtureTime() + 48 * 3600000)
  const crop = 'Dưa leo công tác'
  const newSerial = rental.sku + '-CROP'
  const spareSerial = newSerial + '-SPARE'
  const unusedSpareSerial = newSerial + '-UNUSED'
  for (const serial of [newSerial, spareSerial, unusedSpareSerial])
    await write(adminAccount, '/admin/inventory/imports', { entries: [{ sku: rental.sku, deviceCode: serial }] })
  const { path, zonePath } = await offerConversion({ read, write, adminAccount, engineer, owner, zoneId, crop,
    completionDate: vietnamDay(appointment), field: target.setupId, officeCode, newProduct: rental.product.id })
  const { estimate } = await read(owner, path)
  await write(owner, path + '/estimate/confirm', { version: estimate.version, sha256: estimate.sha256, agreed: true })
  const initial = await read(adminAccount, path)
  expect(initial.canSchedule).toBe(true)
  await admin.goto('/app' + path)
  await expect(admin.getByRole('link', { name: 'Lập lịch và phân công KTV' })).toBeVisible()
  const job = await write(adminAccount, '/installation-requests/' + initial.estimate.installationRequestId + '/jobs', {
    technicianId: technician.user.id, scheduledAt: appointment.toISOString(), note: 'Công tác chuyển cây',
    trip: { officeCode, appointmentAt: appointment.toISOString(), preparationMinutes: 20, installationMinutes: 30 },
  })
  const jobPath = '/installation-jobs/' + job.id
  await write(technician, jobPath + '/assignment-response', { expectedRevision: job.revision, accept: true })
  const stock = jobPath + '/stock-preparation'
  const beforeStock = await read(technician, stock)
  const [line] = beforeStock.requirements
  expect(line).toMatchObject({ sku: rental.sku, quantity: 1 })
  const quantities = await write(technician, stock + '/quantities', { expectedRevision: beforeStock.jobRevision,
    spares: [{ typeId: line.typeId, quantity: 2, reason: 'Dự phòng cùng SKU' }] })
  await write(adminAccount, '/admin/inventory/stock-requests/' + quantities.report.id + '/review',
    { expectedVersion: quantities.report.version, approve: true })
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(appointment.getTime()))
  const prepared = await write(technician, stock + '/submit', { expectedRevision: (await read(technician, stock)).jobRevision, entries: [
    { proposalLineId: line.lineId, typeId: line.typeId, serials: [newSerial] },
    { typeId: line.typeId, serials: [spareSerial, unusedSpareSerial], reason: 'Dự phòng cùng SKU' },
  ] })
  await write(adminAccount, '/admin/inventory/stock-requests/' + prepared.report.id + '/review',
    { expectedVersion: prepared.report.version, approve: true })
  const scope = estimate.snapshot.plan.input
  const modify = (session, route, method, body) => request.fetch(api + '/api' + route,
    { headers: { Authorization: 'Bearer ' + session.accessToken }, method, data: body })
  const add = scope.lines.find(item => item.action === 4)
  for (const altered of [{ ...add, quantity: 2 }, { ...add, productId: add.productId + 1 }]) {
    const response = await modify(engineer, path + '/plan', 'PUT', { expectedVersion: estimate.snapshot.planVersion,
      input: { ...scope, lines: scope.lines.map(item => item.action === 4 ? altered : item) } })
    expect(response.status()).toBe(409)
    expect((await response.json()).message).toContain('Giữ nguyên SKU và số lượng')
  }
  const returnPlan = await modify(adminAccount, path + '/plan/review', 'POST',
    { version: estimate.snapshot.planVersion, approve: false, reason: 'Thử chỉnh phương án sau xuất kho' })
  expect(returnPlan.status()).toBe(409)
  expect((await read(owner, path)).estimate.sha256).toBe(estimate.sha256)
  const work = jobPath + '/field-work'
  const change = async (session, action, body = {}) => write(session, work + action,
    { expectedRevision: (await read(technician, work)).revision, ...body })
  await change(technician, '/trip/depart')
  await change(technician, '/trip/arrive', { images: [image] })
  await change(technician, '/trip/start-installation')
  const inProgress = await read(technician, work)
  expect(inProgress.canComplete).toBe(false)
  const oldPosition = inProgress.cropRequirements.find(row => row.setupId === target.setupId)
  expect(oldPosition.action).toBe('Relocate')
  const vertices = inProgress.zones[0].boundary.coordinates[0].slice(0, -1)
  const center = vertices.reduce((sum, point) => [sum[0] + point[1] / vertices.length,
    sum[1] + point[0] / vertices.length], [0, 0])
  const moved = { latitude: Number(((center[0] + target.latitude) / 2).toFixed(7)),
    longitude: Number(((center[1] + target.longitude) / 2).toFixed(7)) }
  const cropActions = [{ setupId: target.setupId, note: 'Đã di chuyển và kiểm tra hoạt động tại chỗ.', ...moved }]
  await write(technician, work + '/reports/draft', { expectedRevision: inProgress.revision, complete: false, cropActions }, 'PUT')
  const issuedSensor = inProgress.devices.find(device => device.serial === newSerial)
  expect(issuedSensor.lineId).toBe(line.lineId)
  const permittedSpare = inProgress.devices.find(device => device.serial === spareSerial)
  const outsideSerial = placed.devices.find(device => device.deploymentRole === 'SENSOR')
  const invalidReplacement = await modify(technician, work + '/devices/' + issuedSensor.serialId + '/faults', 'POST', {
    expectedRevision: (await read(technician, work)).revision, replacementSerialId: outsideSerial.serialId,
    reason: 'Serial được cấp cho công tác khác.', images: [image],
  })
  expect(invalidReplacement.status()).toBe(409)
  expect((await read(technician, work)).faults).toHaveLength(0)
  await change(technician, '/devices/' + issuedSensor.serialId + '/faults',
    { replacementSerialId: permittedSpare.serialId, reason: 'Cảm biến lỗi, thay dự phòng cùng SKU.', images: [image] })
  const afterFault = await read(technician, work)
  expect(afterFault.faults).toEqual([expect.objectContaining({ serial: newSerial, replacementSerial: spareSerial })])
  expect(afterFault.devices.find(device => device.serial === spareSerial).lineId).toBe(line.lineId)
  await write(technician, work + '/devices/' + permittedSpare.serialId, { expectedRevision: afterFault.revision,
    kind: 'sensor', ...moved, functionalCheck: false }, 'PUT')
  const mobile = placed.devices.find(device => device.deploymentRole === 'UAV_GATEWAY')
  const stationary = placed.devices.find(device => device.deploymentRole === 'SENSOR_GATEWAY' && device.zoneId === zoneId)
  const configuration = await write(technician, work + '/connections/sensor-gateways/' + stationary.serialId,
    { expectedRevision: (await read(technician, work)).revision, uavGatewaySerialId: mobile.serialId,
      sensors: [{ serialId: permittedSpare.serialId, signalPin: 'GPIO12' }] }, 'PUT')
  expect(configuration.version).toBeGreaterThan(1)
  expect(configuration.configuration.sensors.map(sensor => sensor.serial)).toContain(spareSerial)
  expect(configuration.configuration.sensors.find(sensor => sensor.serial === target.serial)).toMatchObject(moved)
  const gatewayHeaders = gatewayCredentials.get(mobile.serialId)
  for (const headers of [gatewayHeaders, gatewayCredentials.get(stationary.serialId)]) {
    await data(await request.post(api + '/api/device/installation-configurations/' + configuration.id + '/acknowledge',
      { headers, data: { version: configuration.version, hash: configuration.hash } }))
  }
  await syncFieldSensors({ api, request, data, write, technician, field: work, revision: async () => (await read(technician, work)).revision,
    gatewayHeaders, configurations: [configuration] })
  const staged = (await read(technician, work)).devices.find(device => device.serial === spareSerial)
  const channelsPath = '/sensor-nodes/' + staged.sensorNodeId + '/channels'
  const beforeChannels = await read(owner, channelsPath)
  expect(JSON.stringify(beforeChannels)).not.toContain('mf01-' + staged.serialId + '-air_temperature')
  await change(technician, '/reports', { complete: true, notes: 'Đã di chuyển cảm biến theo phương án.', cropActions, images: [image] })
  const sent = await read(technician, work)
  const fieldReport = await read(adminAccount, work + '/reports/' + sent.reports[0].id)
  expect(fieldReport.faults).toEqual([expect.objectContaining({ serial: newSerial, replacementSerial: spareSerial })])
  await change(adminAccount, '/reports/review', { reportId: sent.reports[0].id, accept: true })
  await change(technician, '/trip/start-return')
  const returnState = await read(technician, work)
  const spare = returnState.stockReturns.find(device => device.serial === unusedSpareSerial)
  const faulty = returnState.stockReturns.find(device => device.serial === newSerial)
  expect(spare.condition).toBe('good')
  expect(faulty.condition).toBe('damaged')
  await change(technician, '/trip/finish-return', { stockReturns: [
    { serialId: spare.serialId, condition: 'good' }, { serialId: faulty.serialId, condition: 'damaged' },
  ] })
  const acceptance = '/installation-acceptances/' + job.id
  const { round } = await read(owner, acceptance)
  await write(owner, acceptance + '/decision', { roundId: round.id, reportRevision: round.reportRevision, agree: true })
  await admin.goto('/app' + path)
  await admin.getByRole('button', { name: 'Chốt quyết toán chuyển đổi' }).click()
  const dialog = admin.getByRole('dialog', { name: 'Chốt quyết toán chuyển đổi' })
  await dialog.getByLabel('Kết quả thực hiện').fill('KTV đã về trụ sở và chủ vườn đã nghiệm thu.')
  await dialog.getByRole('button', { name: 'Chốt quyết toán chuyển đổi' }).click()
  await expect.poll(async () => (await read(owner, path)).request.status).toBe('AwaitingOwnerResult')
  const final = (await read(owner, path)).result
  expect(final.snapshot.customerPayableVnd).toBeGreaterThan(0)
  expect(final.snapshot.supportUsedVnd).toBeGreaterThan(0)
  await ownerPage.goto('/app' + path)
  await ownerPage.getByRole('checkbox', { name: 'Tôi đồng ý với kết quả chuyển đổi đã ghi nhận.' }).check()
  await ownerPage.getByRole('button', { name: 'Xác nhận kết quả', exact: true }).click()
  await ownerPage.getByRole('button', { name: 'Tạo giao dịch PayOS' }).click()
  const pay = ownerPage.getByRole('link', { name: 'Thanh toán qua PayOS' })
  await expect(pay).toHaveAttribute('href', /^https:\/\/payos\.invalid\//)
  const [order] = await read(owner, path + '/payments')
  expect(order.paymentType).toBe('CROP_CONVERSION')
  expect((await read(owner, zonePath + '/eligibility')).crop).toBe(zoneBefore.crop)
  const callback = (amount, link) => request.post(api + '/api/payments/payos/webhook', { data: {
    Success: true, Code: '00', OrderCode: Number(order.orderCode), Amount: amount, PaymentLinkId: link,
    Reference: 'CROP-' + order.orderCode, TransactionDateTime: appointment.toISOString(),
  } }).then(data)
  await callback(order.amountVnd + 1, order.paymentLinkId)
  expect((await read(owner, path)).request.status).toBe('AwaitingPayment')
  await callback(order.amountVnd, order.paymentLinkId)
  await callback(order.amountVnd, order.paymentLinkId)
  await expect.poll(async () => (await read(owner, path)).request.status).toBe('Completed')
  const finished = await read(owner, path)
  expect(finished.result.pdfSha256).toMatch(/^[a-f0-9]{64}$/)
  const pdf = await request.get(api + '/api' + path + '/settlements/' + finished.result.version + '/pdf',
    { headers: { Authorization: 'Bearer ' + owner.accessToken } })
  expect(pdf.ok(), await pdf.text()).toBe(true)
  expect(pdf.headers()['content-type']).toContain('application/pdf')
  await ownerPage.reload()
  await expect(ownerPage.getByRole('button', { name: 'Tải chứng từ PDF' })).toBeVisible()
  const after = await read(owner, zonePath + '/eligibility')
  expect(after.crop).toBe(crop)
  expect(after.cropFlex.usedVnd).toBe(zoneBefore.cropFlex.usedVnd + final.snapshot.supportUsedVnd)
  expect(after.cropFlex.heldVnd).toBe(0)
  const added = after.devices.find(device => device.serial === spareSerial)
  expect(added).toMatchObject({ sku: rental.sku, channelIds: expect.any(Array), monthlyRentVnd: rental.product.estimatedMonthlyRentVnd })
  expect(added.channelIds).toHaveLength(2)
  const afterChannels = await read(owner, channelsPath)
  expect(JSON.stringify(afterChannels)).toContain('mf01-' + staged.serialId + '-air_temperature')
  expect(after.devices.find(device => device.setupId === target.setupId)).toMatchObject(moved)
  for (const width of [1440, 768, 390]) {
    await ownerPage.setViewportSize({ width, height: 920 })
    await ownerPage.getByRole('button', { name: 'Tải chứng từ PDF' }).scrollIntoViewIfNeeded()
    await ownerPage.screenshot({ path: testInfo.outputPath('crop-settlement-' + width + '.png'), animations: 'disabled' })
  }
}

async function syncFieldSensors({ api, request, data, write, technician, field, revision, gatewayHeaders, configurations, omit = [] }) {
  const executionId = randomUUID()
  const attempt = await write(technician, field + '/tests', { executionId, expectedRevision: await revision() })
  const deviceTests = api + '/api/device/installation-tests'
  const pendingTests = await data(await request.get(deviceTests, { headers: gatewayHeaders }))
  expect(pendingTests.some(candidate => candidate.id === attempt.id)).toBe(true)
  const events = deviceTests + '/' + attempt.id + '/events'
  const send = async (action, requestId = null, evidence = {}) => data(await request.post(events, {
    headers: gatewayHeaders, data: { executionId, action, requestId, ...evidence },
  }))
  const started = await send('flight-start')
  const syncId = randomUUID()
  await send('flight-end', syncId)
  await send('sync-start', syncId)
  const sensors = configurations.flatMap(configuration => configuration.configuration.sensors)
  const records = configurations.flatMap(configuration => configuration.configuration.sensors.filter(sensor => !omit.includes(sensor.serialId)).flatMap(sensor =>
    sensor.channels.map(channel => ({ key: channel.channelCode, configurationId: configuration.id,
      configurationHash: configuration.hash, serialId: sensor.serialId, channelCode: channel.channelCode,
      sampleKey: 'farm-sample', value: channel.measurementCode === 'air_temperature' ? 26 : 65,
      measuredAt: started.attempt.flightStartedAt }))))
  const receiptKeys = records.length ? (await send('records', syncId, { records })).receiptKeys : []
  expect(receiptKeys).toHaveLength(records.length)
  const synchronized = (await send('sync-complete', syncId, { receiptKeys })).attempt
  expect(synchronized.state).toBe('Synchronized')
  expect(synchronized.results).toHaveLength(sensors.length)
  for (const sensor of sensors) expect(synchronized.results.find(row => row.target.serial === sensor.serial)?.status)
    .toBe(omit.includes(sensor.serialId) ? 'NoData' : 'Passed')
  return synchronized
}

async function testAndActivateFarm({ api, request, data, read, write, auth, adminAccount, technician, owner, field,
  image, placed, hardware, job, contract, paymentReference, returnVisit }) {
  const revision = async () => (await read(technician, field)).revision
  const aircraft = placed.devices.find(device => device.deploymentRole === 'UAV')
  const mobileGateway = placed.devices.find(device => device.deploymentRole === 'UAV_GATEWAY')
  const stationaryGateways = placed.devices.filter(device => device.deploymentRole === 'SENSOR_GATEWAY')
  const sensors = placed.devices.filter(device => device.deploymentRole === 'SENSOR' && device.lineId != null)
  const gatewayCredentials = new Map()
  expect([aircraft.zoneId, mobileGateway.zoneId]).toEqual([null, null])
  await write(technician, field + '/connections/assign-uav', {
    expectedRevision: await revision(), uavSerialId: aircraft.serialId, uavGatewaySerialId: mobileGateway.serialId,
  }, 'PUT')

  async function deviceHeaders(serialId) {
    const device = hardware.get(serialId)
    const credential = await write(adminAccount, '/gateways/' + device.id + '/credential', null)
    const headers = { 'X-Gateway-Code': device.code, 'X-Api-Key': credential.apiKey }
    gatewayCredentials.set(serialId, headers)
    return headers
  }
  const gatewayHeaders = await deviceHeaders(mobileGateway.serialId)
  const configurations = []
  for (const gateway of stationaryGateways) {
    const zoneSensors = sensors.filter(sensor => sensor.zoneId === gateway.zoneId)
    const configuration = await write(technician, field + '/connections/sensor-gateways/' + gateway.serialId, {
      expectedRevision: await revision(), uavGatewaySerialId: mobileGateway.serialId,
      sensors: zoneSensors.map((sensor, index) => ({ serialId: sensor.serialId, signalPin: ['GPIO4', 'GPIO5'][index] })),
    }, 'PUT')
    expect(configuration.configuration.wiringValidated).toBe(true)
    expect(configuration.configuration.sensors).toHaveLength(zoneSensors.length)
    for (const sensor of configuration.configuration.sensors) {
      expect(sensor.driverCode).toBe('DHT11')
      expect(sensor.channels.map(channel => channel.measurementCode).sort()).toEqual(['air_humidity', 'air_temperature'])
    }
    const localHeaders = await deviceHeaders(gateway.serialId)
    for (const headers of [localHeaders, gatewayHeaders]) {
      const pending = await data(await request.get(api + '/api/device/installation-configurations', { headers }))
      expect(pending.some(entry => entry.id === configuration.id && entry.hash === configuration.hash)).toBe(true)
      await data(await request.post(api + '/api/device/installation-configurations/' + configuration.id + '/acknowledge', {
        headers, data: { version: configuration.version, hash: configuration.hash },
      }))
    }
    configurations.push(configuration)
  }

  const targets = api + '/api/device/gateways/' + hardware.get(mobileGateway.serialId).id + '/collection-targets'
  const attempt = await verifyInstallationReturnVisit({ ...returnVisit, api, request, data, read, write, auth, adminAccount, technician, field,
    image, placed, mobileGateway, stationaryGateways, gatewayCredentials, configurations, syncFieldSensors })
  expect((await request.get(targets, { headers: gatewayHeaders })).status()).toBe(403)

  const work = await read(technician, field)
  const verification = work.verification.checks.filter(check => check.required && check.kind !== 'boundary' &&
    !work.verification.results.some(result => result.id === check.id)).map(check =>
    ({ id: check.id, outcome: 'VERIFIED', actual: check.surveyValue ?? 'Confirmed on site' }))
  await write(technician, field + '/reports/draft', {
    expectedRevision: await revision(), complete: true, verification,
  }, 'PUT')
  await write(technician, field + '/reports', {
    expectedRevision: await revision(), complete: true, notes: 'All installed devices passed the Farm test.', images: [image],
  })
  const report = (await read(technician, field)).reports[0]
  expect((await read(adminAccount, field + '/reports/' + report.id)).basisTestId).toBe(attempt.id)
  await write(technician, field + '/trip/start-return', { expectedRevision: await revision() })
  await write(adminAccount, field + '/reports/review', { expectedRevision: await revision(), reportId: report.id, accept: true })
  const pendingReturns = (await read(technician, field)).stockReturns
  expect(pendingReturns).toEqual(expect.arrayContaining([expect.objectContaining({ serial: returnVisit.returnSpare, condition: 'good' })]))
  await write(technician, field + '/trip/finish-return', { expectedRevision: await revision(),
    stockReturns: pendingReturns.map(({ serialId, condition }) => ({ serialId, condition })) })
  const acceptance = '/installation-acceptances/' + job.id
  const { round } = await read(owner, acceptance)
  expect(round.reportId).toBe(report.id)
  await write(owner, acceptance + '/decision', { roundId: round.id, reportRevision: round.reportRevision, agree: true })
  const payments = await read(owner, contract + '/payments')
  expect(payments).toHaveLength(1)
  const balance = payments[0]
  expect(balance.status).toBe('PENDING')
  expect(balance.amountVnd).toBeGreaterThan(0)
  expect(new URL(balance.checkoutUrl).hostname).toBe('payos.invalid')
  await data(await request.post(api + '/api/payments/payos/webhook', { data: {
    Success: true, Code: '00', OrderCode: balance.orderCode, Amount: balance.amountVnd,
    PaymentLinkId: balance.paymentLinkId, Reference: 'public-farm-balance-' + paymentReference,
    TransactionDateTime: (await read(technician, field)).serverTime,
  } }))
  expect((await read(owner, contract + '/payments'))[0].status).toBe('SUCCEEDED')
  const activated = await read(owner, contract)
  expect(activated.activatedAt).toBeTruthy()
  const allowed = await data(await request.get(targets, { headers: gatewayHeaders }))
  expect([...new Set(allowed.map(target => target.zoneId))].sort()).toEqual(
    [...new Set(sensors.map(sensor => sensor.zoneId))].sort())
  const aircraftId = hardware.get(aircraft.serialId).id
  expect((await read(owner, '/uavs/' + aircraftId)).id).toBe(aircraftId)
  await write(adminAccount, '/uavs/' + aircraftId + '/status', { status: 'OFFLINE', isActive: true }, 'PATCH')
  expect((await request.get(api + '/api' + contract, { headers: auth(owner) })).ok()).toBe(true)
  return gatewayCredentials
}
