import { completeFixtureAccount, postFixtureAccount } from './account-mail.js'
import { publishRentalFixture, verifyRentalReport } from './rental-report-flow.js'
import { expect, test } from '@playwright/test'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'
import { writeFile } from 'node:fs/promises'
import { randomUUID } from 'node:crypto'
import { verifyRepair } from './complete-service.js'

test.use({ actionTimeout: 15000 })

test('activates the public Farm rental from Excel stock and repairs its device in place', async ({ page: admin, browser, request, baseURL }, testInfo) => {
  test.setTimeout(300000)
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
  const search = admin.getByRole('searchbox', { name: 'Search workspace pages' })
  await search.fill('no-such-page-908')
  await expect(admin.getByRole('search').getByRole('status')).toHaveText('No results found.')
  await search.press('Escape')
  await importWorkbook(admin, testInfo)
  await admin.getByRole('button', { name: /^Account:/ }).click()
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
    data: { newType: true, entries: [{ sku, deviceCode: sku + '-01', title, driverCode: 'SOIL_MOISTURE_ANALOG',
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
    await admin.getByRole('button', { name: 'Phân công', exact: true }).click()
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
    const quantities = await write(technician, stockPath + '/quantities', { expectedRevision: stockPreparation.jobRevision, spares: [] })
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
    const hardware = new Map()
    for (const device of work.devices) {
      const point = [...unusedPoints].find(candidate => candidate.proposalLineId === device.lineId)
      expect(point).toBeTruthy()
      unusedPoints.delete(point)
      const role = device.deploymentRole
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
        latitude: point.latitude, longitude: point.longitude, proposedPointKey: point.key, functionalCheck: false,
      }, 'PUT')
    }
    const placed = await read(technician, field)
    expect(placed.devices).toHaveLength(7)
    expect(placed.devices.every(device => device.positionConfirmed && device.proposedPointKey)).toBe(true)
    expect(placed.canComplete).toBe(false)
    await testAndActivateFarm({ api, request, data, read, write, auth, adminAccount, technician, owner, field,
      image, placed, hardware, job, contract, paymentReference: consultationId })
    const ownerContext = await browser.newContext({ baseURL, viewport: { width: 1440, height: 940 } })
    try {
      await restrictBrowserApi(ownerContext, baseURL, api)
      await ownerContext.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), owner)
      const ownerPage = await ownerContext.newPage()
      await verifyRepair({ browser, request, baseURL, origin: api, owner: ownerPage, session: owner, electronicId: contractId,
        testInfo, technicianEmail, technicianPassword: password })
    } finally {
      await ownerContext.close()
    }
  } finally {
    await aeContext.close()
  }
}

async function testAndActivateFarm({ api, request, data, read, write, auth, adminAccount, technician, owner, field,
  image, placed, hardware, job, contract, paymentReference }) {
  const revision = async () => (await read(technician, field)).revision
  const aircraft = placed.devices.find(device => device.deploymentRole === 'UAV')
  const mobileGateway = placed.devices.find(device => device.deploymentRole === 'UAV_GATEWAY')
  const stationaryGateways = placed.devices.filter(device => device.deploymentRole === 'SENSOR_GATEWAY')
  const sensors = placed.devices.filter(device => device.deploymentRole === 'SENSOR')
  expect([aircraft.zoneId, mobileGateway.zoneId]).toEqual([null, null])
  await write(technician, field + '/connections/assign-uav', {
    expectedRevision: await revision(), uavSerialId: aircraft.serialId, uavGatewaySerialId: mobileGateway.serialId,
  }, 'PUT')

  async function deviceHeaders(serialId) {
    const device = hardware.get(serialId)
    const credential = await write(adminAccount, '/gateways/' + device.id + '/credential', null)
    return { 'X-Gateway-Code': device.code, 'X-Api-Key': credential.apiKey }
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
  const records = configurations.flatMap(configuration => configuration.configuration.sensors.flatMap(sensor =>
    sensor.channels.map(channel => ({ key: channel.channelCode, configurationId: configuration.id,
      configurationHash: configuration.hash, serialId: sensor.serialId, channelCode: channel.channelCode,
      sampleKey: 'farm-sample', value: channel.measurementCode === 'air_temperature' ? 26 : 65,
      measuredAt: started.attempt.flightStartedAt }))))
  const receipt = await send('records', syncId, { records })
  expect(receipt.receiptKeys).toHaveLength(records.length)
  const synchronized = (await send('sync-complete', syncId, { receiptKeys: receipt.receiptKeys })).attempt
  expect(synchronized.state).toBe('Synchronized')
  expect(synchronized.results.map(result => result.status)).toEqual(sensors.map(() => 'Passed'))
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
  await write(technician, field + '/trip/finish-return', { expectedRevision: await revision() })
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
}
