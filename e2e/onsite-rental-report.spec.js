import { completeFixtureAccount } from './account-mail.js'
import { execFileSync } from 'node:child_process'
import { renameSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { expect, test } from '@playwright/test'
import { ensureRentalTemplate } from './rental-template.js'
import { publishRentalFixture, publishFarmKitFixture, verifyRentalReport } from './rental-report-flow.js'

const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII='

const routedFixture = process.env.E2E_PAID_FIXTURE === '1'
const paid = routedFixture && process.env.E2E_FREE_VISIT_FIXTURE !== '1'
const reprice = paid && process.env.E2E_REPRICE_FIXTURE === '1'
const adjust = reprice && process.env.E2E_ADJUST_FIXTURE === '1'
const amount = reprice ? 150000 : 100000
const amountLabel = reprice ? '150.000 đ' : '100.000 đ'
const tariffVersion = reprice ? 'TRAVEL-2' : 'ROAD-40-65-100-v3'
const appliedMeters = adjust ? 52000 : 50000

test.use({ actionTimeout: 12000 })

test(paid ? 'completes a paid 50 km site visit and rental survey with PayOS mock' : 'completes a free site visit and approves a rental survey during the return trip', async ({ browser, request, baseURL }) => {
  const api = process.env.E2E_API_URL
  const connection = /^Host=127\.0\.0\.1;Port=(\d+);Database=postgres;Username=auth_test;Password=([^;]+)(?:;|$)/.exec(process.env.TEST_POSTGRES_CONNECTION ?? '')
  if (!routedFixture || api !== 'http://127.0.0.1:5191' || !connection ||
      Number(connection[1]) === 5432 || Number(connection[1]) < 1 || Number(connection[1]) > 65535)
    throw new Error('Requires the isolated routing and test-clock fixture')
  const database = process.env.E2E_TEST_DATABASE
  if (!/^farm_auth_tests_[0-9a-f]{16}$/.test(database ?? '')) throw new Error('Expected a disposable routing fixture database')
  function advanceWorkflow(instant) {
    const file = join(process.env.E2E_MAILBOX, 'workflow-clock.txt')
    if (file !== process.env.E2E_PAID_CLOCK_FILE || !Number.isSafeInteger(instant))
      throw new Error('Expected the current disposable PayOS fixture clock')
    writeFileSync(file + '.next', String(instant))
    renameSync(file + '.next', file)
  }
  const sql = statement => execFileSync(process.env.CONSULTATION_TEST_PSQL ?? 'psql',
    ['-XAt', '-h', '127.0.0.1', '-p', connection[1], '-U', 'auth_test', '-d', database, '-v', 'ON_ERROR_STOP=1', '-c', statement],
    { env: { ...process.env, PGPASSWORD: connection[2] }, windowsHide: true })
  async function call(path, options = {}) {
    const response = await request.fetch(api + '/api' + path, options)
    expect(response.ok(), await response.text()).toBe(true)
    return response.status() === 204 ? null : (await response.json()).data
  }
  const login = (email, password) => call('/auth/login', { method: 'POST', data: { email, password } })
  const admin = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  await ensureRentalTemplate(request, api, admin, test.info())
  const auth = account => ({ Authorization: 'Bearer ' + account.accessToken })
  const write = (account, path, data, method = 'POST') => call(path, { method, headers: auth(account), data })
  const read = (account, path) => call(path, { headers: auth(account) })
  const suffix = Date.now()
  const email = 'field-' + suffix + '@example.test'
  const password = 'Fixture-password-123!'
  const user = await write(admin, '/users', { email, fullName: 'AE tại vườn', roles: ['FarmEngineer'] })
  await completeFixtureAccount(email, password)
  const engineer = await login(email, password)
  const farmKit = await publishFarmKitFixture({ admin, engineer, read, write, suffix: Date.now() })
  const rental = await publishRentalFixture({ admin, read, write, suffix })
  const createLead = (name, channel) => call('/consultations', { method: 'POST', data: {
    customerName: name, phone: '0901234567', email: 'customer-' + suffix + '@example.test',
    farmLocation: 'Cần Thơ', farmArea: 3, cropType: 'Cà phê', preferredChannel: channel,
    serviceNeed: 'Giám sát', content: 'Cần tư vấn',
  } })
  const lead = await createLead('Khách kiểm thử', 'ONLINE')
  const path = '/consultations/' + lead.id
  const detail = '/app' + path
  const visit = path + '/site-visit'
  await write(admin, path + '/assign', { engineerId: user.id })
  const alternateEmail = 'alternate-' + suffix + '@example.test'
  const alternateUser = paid && await write(admin, '/users', {
    email: alternateEmail, fullName: 'AE không phụ trách', roles: ['FarmEngineer'],
  })
  if (alternateUser) await completeFixtureAccount(alternateEmail, password)
  const checkAssignment = paid ? async stage => {
    const state = await read(admin, path)
    expect(state.canAssignNormally, stage).toBe(false)
    expect(state.engineerTaskCompleted, stage).toBe(false)
    const deniedCandidates = await request.get(api + '/api' + path + '/assignment-candidates', { headers: auth(admin) })
    expect(deniedCandidates.status(), stage).toBe(409)
    const denied = await request.post(api + '/api' + path + '/assign', {
      headers: auth(admin), data: { engineerId: alternateUser.id, expectedEngineerId: user.id },
    })
    expect(denied.status(), stage).toBe(409)
  } : undefined
  async function open(account, url = detail) {
    const page = await browser.newPage({ baseURL, viewport: { width: 1920, height: 1080 } })
    await page.addInitScript(session => localStorage.setItem('smartfarm.api.session', JSON.stringify(session)), account)
    await page.route(url => url.origin !== new URL(baseURL).origin, route => route.abort())
    await page.goto(url, { waitUntil: 'domcontentloaded', timeout: 45000 })
    return page
  }
  const candidate = async id => (await read(admin, '/consultations/' + id + '/assignment-candidates'))
    .find(item => item.id === user.id)
  let capacityProbe
  let sameDayLead
  let officeCode
  if (paid) {
    const workloadLeads = []
    for (let n = 0; n < 8; n++) {
      const extra = await createLead('Tải thử ' + n, n === 0 ? 'ON_SITE' : 'ONLINE')
      await write(admin, '/consultations/' + extra.id + '/assign', { engineerId: user.id })
      workloadLeads.push(extra)
      if (n === 0) sameDayLead = extra
    }
    const tenth = await createLead('Hồ sơ thứ mười', 'ONLINE')
    expect(await candidate(tenth.id)).toMatchObject({ openCount: 9, canAssign: true })
    await write(admin, '/consultations/' + tenth.id + '/assign', { engineerId: user.id })
    workloadLeads.push(tenth)
    capacityProbe = await createLead('Hồ sơ thứ mười một', 'ONLINE')
    expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 10, canAssign: false })
    const countPage = await open(admin, '/app/consultations/' + capacityProbe.id)
    await countPage.getByRole('button', { name: 'Phân công AE', exact: true }).click()
    await expect(countPage.getByRole('radio', { name: /AE tại vườn/ })).toBeDisabled()
    await expect(countPage.getByText('10/10 hồ sơ', { exact: true })).toBeVisible()
    await countPage.close()
    const denied = await request.post(api + '/api/consultations/' + capacityProbe.id + '/assign', {
      headers: auth(admin), data: { engineerId: user.id },
    })
    expect(denied.status()).toBe(409)
    // Keep the workload active when the fixture clock advances past assignment deadlines.
    for (const workloadLead of workloadLeads) {
      const workloadPath = '/consultations/' + workloadLead.id
      const { assignment } = await read(engineer, workloadPath)
      await write(engineer, workloadPath + '/assignment-response', { assignmentId: assignment.id, accept: true })
    }
  }
  const ae = await open(engineer)
  const button = name => ae.getByRole('button', { name, exact: true })
  await button('Chấp nhận').click()
  await button('Đổi hình thức').click()
  await ae.getByRole('radio', { name: 'Tư vấn tại vườn' }).check()
  await button('Xác nhận thay đổi').click()
  await expect.poll(async () => (await read(engineer, visit)).processingChannel).toBe('ON_SITE')
  const version = (await read(engineer, visit)).processingVersion
  if (paid) {
    const office = await write(admin, '/site-visit-offices', {
      name: 'Trụ sở 50 km', mapsUrl: 'https://maps.google.com/?q=10.1,105.1',
    })
    officeCode = office.code
    await ae.reload()
    await ae.getByLabel('Trụ sở xuất phát').selectOption(office.code)
    const search = ae.getByRole('combobox', { name: 'Tìm địa chỉ hoặc liên kết Google Maps' })
    await search.fill('https://maps.google.com/?q=13,106.75')
    const rejected = ae.waitForResponse(response => response.url().endsWith(visit + '/fee-preview') && response.status() === 400)
    await search.press('Enter')
    await rejected
    await expect(ae.getByText(/Không tìm được tuyến đường từ trang trại về trụ sở/)).toBeVisible()
    await expect(ae.getByRole('button', { name: 'Gửi báo cáo', exact: true })).toBeDisabled()
    await search.fill('https://maps.google.com/?q=10.25,106.75')
    const feeResponse = ae.waitForResponse(response => response.url().endsWith(visit + '/fee-preview') && response.ok())
    await search.press('Enter')
    const { data: fee } = await (await feeResponse).json()
    expect(fee).toMatchObject({ status: 'CALCULATED', amountVnd: 100000, routeDistanceMeters: 50000 })
    expect(fee.route.destination).toMatchObject({ latitude: 10.25, longitude: 106.75 })
    await expect(ae.locator('.visit-proposal-fee .visit-route-fee__total')).toHaveText('100.000 đ')
    await ae.getByLabel('Điểm đến (B)').fill('Cần Thơ')
    await ae.getByRole('textbox', { name: 'Thời gian chuẩn bị và dự phòng', exact: true }).fill('01:00')
    await ae.getByRole('textbox', { name: 'Thời lượng khảo sát dự kiến', exact: true }).fill('01:00')
    const vietNam = new Date(Date.now() + 5 * 86400000 + 7 * 3600000).toISOString().slice(0, 16)
    const appointmentDate = ae.getByRole('textbox', { name: 'Ngày tư vấn tại vườn dự kiến', exact: true })
    const appointmentTime = ae.getByRole('textbox', { name: 'Giờ khảo sát', exact: true })
    const displayedDate = vietNam.slice(0, 10).split('-').reverse().join('/')
    await appointmentDate.fill(displayedDate)
    await appointmentDate.blur()
    await appointmentTime.fill(vietNam.slice(11))
    if (reprice) {
      const note = ae.getByLabel('Ghi chú địa chỉ cụ thể (không bắt buộc)')
      await note.fill('Cổng phía đông')
      const adjustment = { distanceKm: 52, source: 'CUSTOMER', reason: 'Đường vào cổng phía đông' }
      if (adjust) {
        await button('Điều chỉnh khoảng cách và thời gian').click()
        const dialog = ae.getByRole('dialog', { name: 'Điều chỉnh khoảng cách và thời gian' })
        await dialog.getByLabel('Khoảng cách tham khảo (km)').fill('52')
        await dialog.getByLabel('Nguồn tham khảo').selectOption(adjustment.source)
        await dialog.getByLabel('Lý do điều chỉnh').fill(adjustment.reason)
        const adjusted = ae.waitForResponse(response => response.url().endsWith(visit + '/fee-preview') &&
          response.ok() && response.request().postDataJSON().adjustment)
        await dialog.getByRole('button', { name: 'Áp dụng' }).click()
        expect((await (await adjusted).json()).data).toMatchObject({
          amountVnd: 100000, route: { appliedDistanceMeters: 52000, adjustment, systemRoute: { distanceMeters: 50000 } },
        })
        await expect(button('Gửi báo cáo')).toBeEnabled()
      }
      const pricing = await open(admin)
      await pricing.goto('/app/service-pricing')
      await pricing.getByRole('button', { name: 'Chỉnh sửa biểu phí' }).click()
      const editor = pricing.getByRole('dialog', { name: 'Chỉnh sửa biểu phí' })
      await editor.getByLabel('Mức phí thứ nhất (VNĐ)').fill('150000')
      await editor.getByLabel('Lý do thay đổi biểu phí').fill('Kiểm thử báo giá đang mở')
      await expect(editor.getByRole('table', { name: 'Xem trước biểu phí' })).toContainText('150.000 đ')
      await editor.getByRole('button', { name: 'Lưu thay đổi' }).click()
      await editor.getByRole('button', { name: 'Xác nhận áp dụng' }).click()
      await expect(pricing.getByRole('table', { name: 'Biểu phí đang áp dụng' })).toContainText('150.000 đ')
      expect(await read(admin, '/admin/travel-fee-policies/current')).toMatchObject({ id: 2 })
      const stale = ae.waitForResponse(response => response.url().endsWith(visit + '/proposals') &&
        response.request().method() === 'POST')
      const refreshedAdjustment = adjust ? ae.waitForResponse(response => response.url().endsWith(visit + '/fee-preview') &&
        response.ok() && response.request().postDataJSON().adjustment) : null
      await button('Gửi báo cáo').click()
      expect((await stale).status()).toBe(409)
      await expect(ae.getByText(/Biểu phí đã thay đổi.*kiểm tra lại/)).toBeVisible()
      if (refreshedAdjustment) {
        expect((await (await refreshedAdjustment).json()).data).toMatchObject({
          amountVnd: 150000, tariff: { version: 'TRAVEL-2' },
          route: { appliedDistanceMeters: 52000, adjustment, systemRoute: { distanceMeters: 50000 } },
        })
      }
      await expect(ae.locator('.visit-proposal-fee .visit-route-fee__total')).toHaveText(amountLabel)
      expect(await read(engineer, visit)).toMatchObject({ revision: 0, processingVersion: version, current: null })
      await expect(ae.getByLabel('Trụ sở xuất phát')).toHaveValue(office.code)
      await expect(ae.getByLabel('Điểm đến (B)')).toHaveValue('Cần Thơ')
      await expect(appointmentDate).toHaveValue(displayedDate)
      await expect(appointmentTime).toHaveValue(vietNam.slice(11))
      await expect(ae.getByRole('textbox', { name: 'Thời gian chuẩn bị và dự phòng', exact: true })).toHaveValue('01:00')
      await expect(ae.getByRole('textbox', { name: 'Thời lượng khảo sát dự kiến', exact: true })).toHaveValue('01:00')
      await expect(note).toHaveValue('Cổng phía đông')
      await pricing.close()
    }
    await button('Gửi báo cáo').click()
    await expect.poll(async () => (await read(engineer, visit)).current?.reviewStatus).toBe('PENDING')
    const pending = (await read(engineer, visit)).current
    expect(pending).toMatchObject({ amountVnd: amount, tariffVersion, revision: 1 })
    if (reprice) {
      expect(pending.pricingSnapshot).toMatchObject({
        tariff: { version: tariffVersion, freeBelowKm: 40, firstTierThroughKm: 65, baseThroughKm: 100,
          firstTierVnd: 150000, baseVnd: 200000, extraVndPerKm: 3000 },
        appliedDistanceMeters: appliedMeters,
        source: adjust ? 'CUSTOMER' : 'OSRM',
      })
      expect(Date.parse(pending.pricingSnapshot.calculatedAt)).toBeGreaterThan(0)
      expect(pending.route.systemRoute.distanceMeters).toBe(50000)
      expect(pending.breakdown.totalVnd).toBe(amount)
    }
    expect(pending.route.appliedDistanceMeters).toBe(appliedMeters)
    const operator = await open(admin)
    await operator.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
    await expect(operator.getByText(amountLabel, { exact: true }).first()).toBeVisible()
    await operator.getByRole('button', { name: 'Duyệt báo giá', exact: true }).click()
    await expect.poll(async () => (await read(admin, visit)).current?.reviewStatus).toBe('APPROVED')
    if (adjust) {
      const declined = operator.waitForResponse(response => response.url().endsWith(visit + '/payments/payos/checkout') &&
        response.request().method() === 'POST')
      await operator.getByRole('button', { name: 'Tạo liên kết thanh toán PayOS' }).click()
      expect((await declined).status()).toBe(500)
      await expect(operator.getByText('Không thể tạo liên kết thanh toán PayOS. Hãy kiểm tra trạng thái giao dịch trước khi thử lại.')).toBeVisible()
      const afterDecline = (await read(admin, visit)).current
      expect(afterDecline).toMatchObject({
        revision: 1, amountVnd: amount, payment: null,
        payOs: { amountVnd: amount, status: 'RECONCILIATION_REQUIRED' },
      })
      expect(afterDecline.pricingSnapshot).toEqual(pending.pricingSnapshot)
      expect(await write(admin, '/payments/payos/' + afterDecline.payOs.orderCode + '/reconcile', {}))
        .toMatchObject({ status: 'FAILED', amountVnd: amount })
    }
    const checkout = await write(admin, visit + '/payments/payos/checkout', { expectedRevision: 1 })
    const duplicate = await write(admin, visit + '/payments/payos/checkout', { expectedRevision: 1 })
    expect(duplicate.orderCode).toBe(checkout.orderCode)
    const policy = await read(admin, '/admin/travel-fee-policies/current')
    await write(admin, '/admin/travel-fee-policies/current', {
      ...policy.tariff, expectedVersion: policy.id, firstTierVnd: reprice ? 160000 : 150000, changeReason: 'Kiểm thử bảo toàn giá',
    }, 'PUT')
    expect(await read(admin, '/payments/payos/' + checkout.orderCode)).toMatchObject({ amountVnd: amount, status: 'PENDING' })
    const expiredAt = Math.max(Date.parse(checkout.expiresAt), Date.parse(pending.paymentDeadlineAt)) + 60_000
    advanceWorkflow(expiredAt)
    expect(await write(admin, '/payments/payos/' + checkout.orderCode + '/reconcile', {})).toMatchObject({ status: 'EXPIRED' })
    await write(admin, visit + '/review', { expectedRevision: 1, decision: 'REQUEST_RESCHEDULE' })
    const revised = (await write(engineer, visit + '/proposals', { expectedRevision: 1, expectedProcessingVersion: version,
      proposedAt: new Date(expiredAt + 2 * 86400000).toISOString(), preparationHours: 1, surveyDurationMinutes: 60 })).current
    expect(revised).toMatchObject({ revision: 2, amountVnd: amount, tariffVersion: pending.tariffVersion })
    expect(revised.route).toEqual(pending.route)
    await write(admin, visit + '/review', { expectedRevision: 2, decision: 'APPROVE' })
    const replacement = await write(admin, visit + '/payments/payos/checkout', { expectedRevision: 2 })
    expect(replacement.orderCode).not.toBe(checkout.orderCode)
    expect(await write(admin, '/payments/payos/' + replacement.orderCode + '/reconcile', {}))
      .toMatchObject({ status: 'SUCCEEDED', amountVnd: amount, providerAmountVnd: amount })
    await operator.reload()
    const confirmed = (await read(admin, visit)).current
    expect(confirmed).toMatchObject({ amountVnd: amount, paymentStatus: 'CONFIRMED' })
    expect(confirmed.route).toEqual(pending.route)
    const updatedPolicy = await read(admin, '/admin/travel-fee-policies/current')
    await write(admin, '/admin/travel-fee-policies/current', {
      ...updatedPolicy.tariff, expectedVersion: updatedPolicy.id, firstTierVnd: 175000, changeReason: 'Kiểm thử sau thanh toán',
    }, 'PUT')
    expect(await read(admin, '/payments/payos/' + replacement.orderCode)).toMatchObject({ amountVnd: amount, status: 'SUCCEEDED' })
    expect((await read(admin, visit)).current.payment.paidAmountVnd).toBe(amount)
    expect(confirmed.workStatus).toBe('WAITING_DEPARTURE')
    await expect(operator.getByRole('button', { name: 'Chốt lịch và thông báo kỹ sư' })).toHaveCount(0)
    await operator.close()
  } else {
    const office = await write(admin, '/site-visit-offices', {
      name: 'Trụ sở kiểm thử miễn phí', mapsUrl: 'https://maps.google.com/?q=10.1,105.1',
    })
    const fee = await write(engineer, visit + '/fee-preview', {
      officeCode: office.code, destination: { latitude: 10.25, longitude: 106.75 },
    })
    expect(fee).toMatchObject({ status: 'CALCULATED', amountVnd: 0, routeDistanceMeters: 30000 })
    await write(engineer, visit + '/proposals', { expectedRevision: 0, expectedProcessingVersion: version,
      channel: 'ON_SITE', officeCode: office.code, quoteId: fee.quoteId, destination: fee.route.destination,
      proposedAt: new Date(Date.now() + 5 * 86400000).toISOString(), pricingVersion: fee.pricingVersion,
      preparationHours: 1, surveyDurationMinutes: 60, gardenAddress: 'Cần Thơ', reason: 'Khảo sát thực tế' })
    await write(admin, visit + '/review', { expectedRevision: 1, decision: 'APPROVE' })
  }
  const scheduled = (await read(engineer, visit)).current
  expect(scheduled.scheduledAt).toBeTruthy()
  expect(Number.isSafeInteger(lead.id)).toBe(true)
  advanceWorkflow(Date.parse(scheduled.workStartAt) + 60_000)
  const work = async () => (await read(engineer, visit)).current.workStatus
  await ae.reload()
  await button('Khảo sát và báo cáo').click()
  const transition = async (label, confirmation = 'Xác nhận') => {
    await button(label).click()
    await ae.getByRole('dialog').getByRole('button', { name: confirmation, exact: true }).click()
  }
  await button('Khảo sát và báo cáo').click()
  await expect(ae.getByRole('link', { name: 'Tạo báo cáo khảo sát' })).toHaveCount(0)
  await button('Khảo sát và báo cáo').click()
  await transition('Bắt đầu di chuyển')
  await expect.poll(work).toBe('TRAVELING')
  await checkAssignment?.('TRAVELING')
  const file = { name: 'evidence.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64') }
  await ae.locator('.site-work-progress input[type=file]').setInputFiles(file)
  await transition('Xác nhận đến trang trại')
  await expect.poll(work).toBe('ARRIVED')
  await transition('Bắt đầu khảo sát →', 'Bắt đầu khảo sát')
  await expect.poll(work).toBe('SURVEYING')
  await checkAssignment?.('SURVEYING')
  const adjustRental = paid && process.env.B0671_ONSITE_ADJUSTMENT === '1'
  const returnOrder = paid ? process.env.E2E_RETURN_ORDER ?? 'after-approval' : undefined
  const afterEarlyReturn = async () => {
    expect((await read(admin, path)).engineerTaskCompleted).toBe(false)
    expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 10 })
    await expect(ae.getByRole('link', { name: 'Chỉnh sửa báo cáo' })).toBeVisible()
    await expect(ae.getByRole('button', { name: /quay về|đã về trụ sở/i })).toHaveCount(0)
    await expect(ae.getByText('Đã hoàn thành nhiệm vụ', { exact: true })).toHaveCount(0)
    await checkAssignment('Returned and completed trip')
  }
  let sourcePlan
  let sourceReport
  let rentalBeforeFinish
  const rentalCounts = () => sql(`SELECT
    (SELECT count(*) FROM device_proposals),
    (SELECT count(*) FROM rental_stock_holds),
    (SELECT count(*) FROM payos_transactions WHERE "PaymentType" = 'RENTAL_DEPOSIT')`).toString().trim()
  const beforeReturn = adjustRental ? async approved => {
    sourceReport = approved
    sourcePlan = (await read(admin, path + '/proposals'))[0]
    const state = await read(admin, path)
    expect(state).toMatchObject({ canAssignNormally: false, engineerTaskCompleted: false })
    expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 10 })
    const tables = ['consultations', 'consultation_history', 'online_consultation_reports', 'device_proposals',
      'proposal_lines', 'rental_stock_holds', 'rental_stock_hold_lines', 'rental_deposits', 'payos_transactions',
      'site_visit_proposals', 'site_visit_payments']
    const snapshot = () => sql('SELECT jsonb_build_array(' + tables.map(table =>
      `(SELECT jsonb_agg(to_jsonb(t) ORDER BY to_jsonb(t)::text) FROM ${table} t)`).join(',') + ')').toString()
    const before = snapshot()
    await checkAssignment('Approved and waiting for deposit')
    expect(snapshot()).toBe(before)
    const sameDayPath = '/consultations/' + sameDayLead.id
    const sameDayVisit = sameDayPath + '/site-visit'
    await write(engineer, sameDayPath + '/channel', {
      channel: 'ON_SITE', expectedRevision: 0, expectedProcessingVersion: 0,
    }, 'PUT')
    const destination = { latitude: 10.25, longitude: 106.75 }
    const quote = await write(engineer, sameDayVisit + '/fee-preview', { officeCode, destination })
    const reserved = await request.post(api + '/api' + sameDayVisit + '/proposals', {
      headers: auth(engineer), data: {
        expectedRevision: 0, expectedProcessingVersion: 1, officeCode, destination,
        quoteId: quote.quoteId, pricingVersion: quote.pricingVersion, gardenAddress: 'Vườn kiểm thử',
        preparationHours: 1, surveyDurationMinutes: 60, proposedAt: (await read(engineer, visit)).current.proposedAt,
      },
    })
    expect(reserved.status(), await reserved.text()).toBe(409)
    expect((await reserved.json()).message).toContain('đã có lịch công tác')
    await ae.goto(detail)
    const elapsedLabel = ae.getByText('Thời gian đã di chuyển về', { exact: true })
    const elapsed = async () => {
      const time = await elapsedLabel.evaluate(element => element.nextElementSibling.textContent.trim())
      return time.split(':').reduce((seconds, part) => seconds * 60 + Number(part), 0)
    }
    await expect(elapsedLabel).toBeVisible()
    await expect.poll(elapsed).toBeGreaterThanOrEqual(2)
    const elapsedBeforeReload = await elapsed()
    const returnStartedAt = (await read(engineer, visit)).current.returnStartedAt
    await ae.reload()
    await expect(elapsedLabel).toBeVisible()
    expect(await elapsed()).toBeGreaterThanOrEqual(elapsedBeforeReload)
    expect((await read(engineer, visit)).current.returnStartedAt).toBe(returnStartedAt)
    const outsider = await login(alternateEmail, password)
    const outsiderPage = await open(outsider)
    const scopeCheck = outsiderPage.waitForResponse(response =>
      new URL(response.url()).pathname === '/api' + path && response.request().method() === 'GET')
    await outsiderPage.reload({ waitUntil: 'domcontentloaded' })
    expect((await scopeCheck).status()).toBe(403)
    await expect(outsiderPage.getByRole('button', { name: /quay về|đã về trụ sở/i })).toHaveCount(0)
    for (const action of ['start-return', 'finish-return']) {
      const blocked = await request.post(api + '/api' + visit + '/' + action, {
        headers: auth(outsider), data: { expectedRevision: 2 },
      })
      expect(blocked.status()).toBe(403)
    }
    await outsiderPage.close()
    await write(admin, path + '/proposals/' + sourcePlan.id + '/request-adjustment',
      { reason: 'Khách đề nghị thuê bảy tháng', customerConfirmed: true })
    const premature = await request.post(api + '/api' + path + '/assign',
      { headers: auth(admin), data: { engineerId: user.id, expectedEngineerId: user.id } })
    expect(premature.status()).toBe(409)
    rentalBeforeFinish = rentalCounts()
  } : undefined
  await verifyRentalReport({ ae, admin, engineer, request, api, path, detail, visit, version,
    auth, read, open, onSite: true, work, transition, rental, farmKit, beforeReturn, checkAssignment, returnOrder, afterEarlyReturn })
  if (adjustRental) {
    const previousVisit = await read(admin, visit)
    expect((await read(admin, path)).engineerTaskCompleted).toBe(true)
    await expect(ae.getByText('Tổng thời gian di chuyển về thực tế', { exact: true })).toBeVisible()
    expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 9, canAssign: true })
    expect(rentalCounts()).toBe(rentalBeforeFinish)
    const workloadPath = '/consultations/' + capacityProbe.id
    await write(admin, workloadPath + '/assign', { engineerId: user.id })
    const workloadAssignment = (await read(engineer, workloadPath)).assignment
    const adjustmentProbe = await createLead('Kiểm tra tải khi điều chỉnh', 'ONLINE')
    expect(await candidate(adjustmentProbe.id)).toMatchObject({ openCount: 10, canAssign: false })
    await write(engineer, workloadPath + '/assignment-response', {
      assignmentId: workloadAssignment.id, accept: false, reason: 'Kiểm tra lại tải khi điều chỉnh',
    })
    capacityProbe = adjustmentProbe
    expect((await read(admin, path)).canAssignNormally).toBe(false)
    const assignmentPage = await open(admin)
    await assignmentPage.getByRole('button', { name: 'Phân công lại AE', exact: true }).click()
    const assignmentDialog = assignmentPage.getByRole('dialog')
    await assignmentDialog.getByRole('radio', { name: /AE tại vườn/ }).check()
    await assignmentDialog.getByRole('button', { name: 'Phân công', exact: true }).click()
    await expect.poll(async () => (await read(admin, path)).status).toBe('PENDING_ACCEPTANCE')
    await assignmentPage.close()
    await ae.reload()
    await button('Chấp nhận').click()
    await expect.poll(async () => (await read(engineer, path)).status).toBe('IN_PROGRESS')
    const page = await browser.newPage({ baseURL })
    await page.route(url => url.origin !== new URL(baseURL).origin, route => route.abort())
    async function signIn() {
      await page.goto('/dang-nhap')
      await page.locator('input[name=email]').fill(email)
      await page.locator('input[name=password]').fill(password)
      await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
      await expect(page.getByRole('button', { name: /^Tài khoản / })).toBeVisible()
    }
    const [draft] = await read(engineer, path + '/online-report')
    expect(draft.revision).toBe(sourceReport.revision + 1)
    expect((await read(engineer, path + '/online-report')).filter(report => report.status === 'Draft')).toHaveLength(1)
    expect((await read(engineer, path + '/online-report')).find(report => report.id === sourceReport.id)).toEqual(sourceReport)
    expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 10 })
    const editorUrl = detail + '/survey/edit'
    await signIn()
    await page.goto(editorUrl)
    const step = page.getByRole('button', { name: '2. Bản đồ và khu vực canh tác' })
    const edit = page.getByRole('button', { name: 'Điều chỉnh Zone tại vườn' })
    const zone = page.getByRole('dialog', { name: 'Điều chỉnh thiết bị thuê' })
    await expect(step).toHaveAttribute('aria-current', 'step')
    await edit.click()
    await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('7')
    await zone.getByRole('button', { name: 'Lưu khu vực' }).click()
    await page.getByRole('button', { name: /^Lưu nháp/ }).click()
    const reports = () => read(engineer, path + '/online-report')
    await expect.poll(async () => (await reports())[0].content.zones[0].rentalMonths).toBe(7)
    await page.reload()
    await expect(step).toHaveAttribute('aria-current', 'step')
    await page.getByRole('button', { name: /^Tài khoản / }).click()
    await page.getByRole('button', { name: 'Đăng xuất' }).click()
    await expect(page).toHaveURL(/dang-nhap/)
    await signIn()
    await page.goto(detail)
    await page.getByRole('link', { name: 'Mở bản nháp điều chỉnh', exact: true }).click()
    await expect(step).toHaveAttribute('aria-current', 'step')
    await edit.click()
    await expect(zone.getByLabel('Tên khu vực')).toBeDisabled()
    await expect(zone.getByLabel('Thời hạn thuê dự kiến (tháng)')).toHaveValue('7')
    await expect(zone.getByLabel('Số lượng ' + rental.title)).toHaveValue('2')
    await expect(zone.getByRole('radio', { name: /CropFlex/ })).toHaveCount(0)
    await zone.getByRole('button', { name: 'Hủy', exact: true }).click()
    const [restored] = await reports()
    expect(restored).toMatchObject({ id: draft.id, revision: draft.revision })
    expect(restored.content.boundary).toEqual(sourceReport.content.boundary)
    expect(restored.content.images).toEqual(sourceReport.content.images)
    await page.getByRole('button', { name: /3\. Tổng hợp/ }).click()
    await page.getByRole('button', { name: 'Xác nhận giá thuê hiện hành' }).click()
    await page.getByRole('button', { name: 'Áp dụng giá hiện hành' }).click()
    await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt' }).click()
    await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
    await expect.poll(async () => (await reports())[0].status).toBe('Pending')
    const [pending] = await reports()
    const depositPolicy = await read(admin, '/admin/rental-deposit-policies/current')
    await write(admin, path + '/online-report/review', { expectedVersion: pending.version, approve: true,
      expectedDepositPolicyVersionId: depositPolicy.id, expectedProcessingVersion: version })
    const proposals = await read(admin, path + '/proposals')
    const revised = proposals.find(item => item.id !== sourcePlan.id)
    expect(proposals).toHaveLength(2)
    const checkout = await read(admin, path + '/proposals/' + revised.id + '/deposit-payment/details')
    expect(checkout.currentCheckout.checkoutUrl).toBeTruthy()
    expect(checkout.holds.find(item => item.id === checkout.currentHoldId).status).toBe('Temporary')
    const currentVisit = await read(admin, visit)
    expect(currentVisit.current).toEqual(previousVisit.current)
    expect(currentVisit.history).toEqual(previousVisit.history)
    expect(currentVisit.processingVersion).toBe(previousVisit.processingVersion)
    expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 9, canAssign: true })
  }
  if (paid) {
    const final = (await read(admin, visit)).current
    expect(final).toMatchObject({ amountVnd: amount, tariffVersion, workStatus: 'COMPLETED' })
    expect(final.route.appliedDistanceMeters).toBe(appliedMeters)
    expect(final.departedAt).toBeTruthy()
    expect(final.returnStartedAt).toBeTruthy()
    expect(Date.parse(final.returnedAt)).toBeGreaterThanOrEqual(Date.parse(final.returnStartedAt))
    expect((await read(admin, path)).engineerTaskCompleted).toBe(true)
    if (!adjustRental) expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 9 })
    if (returnOrder === 'before-approval') {
      const filter = `"ConsultationId" = ${lead.id} AND "Revision" = 2`
      const saved = sql(`SELECT to_jsonb(p) FROM site_visit_proposals p WHERE ${filter}`).toString().trim()
      const previous = JSON.parse(saved)
      const asTimestamp = value => {
        if (!/^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?[+-]\d\d:\d\d$/.test(value))
          throw new Error('Expected PostgreSQL timestamp with timezone in fixture snapshot')
        return `'${value}'::timestamptz`
      }
      const originalScheduledAt = asTimestamp(previous.ScheduledAt)
      let legacyEventId
      try {
        sql(`UPDATE site_visit_proposals SET survey_duration_minutes = NULL, return_duration_seconds = NULL,
          expected_return_at = NULL, return_started_at = NULL, returned_at = NULL WHERE ${filter}`)
        expect((await read(admin, path)).engineerTaskCompleted).toBe(false)
        expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 10 })
        sql(`UPDATE site_visit_proposals SET "ScheduledAt" = '2026-11-27 12:00:00+00' WHERE ${filter}`)
        legacyEventId = Number(sql(`WITH inserted AS (
          INSERT INTO consultation_history (consultation_id, user_id, action, status, notes, created_at)
          SELECT ${lead.id}, ${user.id}, 'SITE_VISIT_COMPLETED', 'IN_PROGRESS', '2', survey_completed_at
          FROM site_visit_proposals WHERE ${filter} RETURNING id
        ) SELECT id FROM inserted`).toString().trim())
        expect(legacyEventId).toBeGreaterThan(0)
        const before = sql(`SELECT to_jsonb(p) FROM site_visit_proposals p WHERE ${filter}`).toString()
        expect(await read(admin, path)).toMatchObject({ engineerTaskCompleted: true, canAssignNormally: false })
        expect(await candidate(capacityProbe.id)).toMatchObject({ openCount: 9 })
        await ae.goto(detail)
        await expect(ae.getByText('Đã hoàn thành nhiệm vụ', { exact: true })).toBeVisible()
        await expect(ae.getByText('Chưa ghi nhận', { exact: true }).first()).toBeVisible()
        await expect(ae.getByRole('button', { name: /quay về|đã về trụ sở|phân công lại/i })).toHaveCount(0)
        expect(sql(`SELECT to_jsonb(p) FROM site_visit_proposals p WHERE ${filter}`).toString()).toBe(before)
      } finally {
        if (legacyEventId) sql(`DELETE FROM consultation_history WHERE id = ${legacyEventId} AND consultation_id = ${lead.id}`)
        sql(`UPDATE site_visit_proposals SET "ScheduledAt" = ${originalScheduledAt}, survey_duration_minutes = ${previous.survey_duration_minutes},
          return_duration_seconds = ${previous.return_duration_seconds}, expected_return_at = ${asTimestamp(previous.expected_return_at)},
          return_started_at = ${asTimestamp(previous.return_started_at)}, returned_at = ${asTimestamp(previous.returned_at)}
          WHERE ${filter}`)
      }
    }
  }
})
