import { expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { writeFile } from 'node:fs/promises'
import { restrictBrowserApi } from './test-isolation.js'

export async function approveAllocation({ read, write, technician, adminAccount, stockPath, quantities }) {
  expect(quantities.report.status).toBe('AllocationPending')
  await write(adminAccount, '/admin/inventory/stock-requests/' + quantities.report.id + '/review',
    { expectedVersion: quantities.report.version, expectedJobRevision: quantities.jobRevision, approve: true })
  const allocated = await read(technician, stockPath)
  expect(allocated.report.status).toBe('Allocated')
  const entries = allocated.report.entries
  for (const line of allocated.requirements) {
    const entry = entries.find(row => row.proposalLineId === line.lineId && row.typeId === line.typeId)
    expect(entry.serials).toHaveLength(line.quantity)
  }
  const serials = entries.flatMap(row => row.serials)
  expect(new Set(serials).size).toBe(serials.length)
  const spare = entries.filter(row => row.proposalLineId == null)
  expect(spare).toHaveLength(1)
  expect(spare[0].serials).toHaveLength(1)
  return allocated
}

export async function confirmPickup(write, technician, stockPath, allocated) {
  const received = await write(technician, stockPath + '/receive', {
    expectedRevision: allocated.jobRevision, reportId: allocated.report.id, receivedInFull: true,
  })
  expect(received.jobStatus).toBe('READY_TO_TRAVEL')
  expect(received.receivedAt).toBeTruthy()
}

export async function verifyInstallationReturnVisit({ api, request, data, read, write, auth, adminAccount, technician, field,
  image, placed, mobileGateway, stationaryGateways, gatewayCredentials, configurations, syncFieldSensors,
  stockPath, officeCode, appointmentAt, firstSpare, visitStock, admin, browser, baseURL, testInfo }) {
  const gatewayHeaders = gatewayCredentials.get(mobileGateway.serialId)
  const progress = () => read(technician, field)
  const revision = async () => (await progress()).revision
  const change = async (suffix, body, method) => write(technician, field + suffix, { expectedRevision: await revision(), ...body }, method)
  const sync = (configs, omit) => syncFieldSensors({ api, request, data, write, technician, field, revision,
    gatewayHeaders, configurations: configs, omit })
  const cluster = configurations.find(entry => entry.configuration.sensors.length > 1)
  const companion = configurations.find(entry => entry.id !== cluster?.id)
  const [failed, stillMissing] = cluster.configuration.sensors
  const [repair] = companion.configuration.sensors
  const initialSpare = placed.devices.find(row => row.serial === firstSpare)
  const original = id => placed.devices.find(row => row.serialId === id)
  const first = await sync(configurations, [failed.serialId, stillMissing.serialId, repair.serialId])
  const revise = (sensor, values) => change('/tests/' + first.id + '/sensors/' + sensor.serialId + '/remediations',
    { requestId: randomUUID(), reason: 'Cảm biến không gửi dữ liệu trong lượt đầu', ...values })

  const techContext = await browser.newContext({ baseURL, viewport: { width: 390, height: 850 } })
  try {
    await restrictBrowserApi(techContext, baseURL, api)
    await techContext.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), technician)
    const page = await techContext.newPage()
    const screen = '/app' + field.replace('/field-work', '') + '?work=issues'
    await page.goto(screen)
    const picker = page.getByRole('list', { name: 'Thiết bị cần xử lý' })
    await page.getByLabel('Khu vực kiểm thử').selectOption(String(companion.configuration.zoneId))
    const deviceCard = picker.getByRole('button').filter({ hasText: repair.serial })
    await expect(deviceCard.locator('img')).toBeVisible()
    await deviceCard.click()
    await expect(page.getByText('SKU ' + repair.sku, { exact: true }).first()).toBeVisible()
    await page.getByLabel('Mô tả lỗi thực tế').fill('Cảm biến không gửi dữ liệu trong lượt đầu')
    await page.getByLabel('Nội dung đã sửa chữa').fill('Kiểm tra và cố định lại chân tín hiệu tại Farm')
    await page.getByRole('button', { name: /Lưu xử lý/ }).click()
    await expect.poll(async () => (await read(technician, field + '/tests'))[0].remediations?.some(x => x.action === 'repair')).toBe(true)
    for (const width of [390, 768, 1440]) {
      await page.setViewportSize({ width, height: 850 })
      await page.getByRole('heading', { name: 'Xử lý kết quả kiểm thử' }).scrollIntoViewIfNeeded()
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
      await page.screenshot({ path: testInfo.outputPath('return-visit-remediation-' + width + '.png') })
    }
    const wrong = await request.post(api + '/api' + field + '/tests/' + first.id + '/sensors/' + failed.serialId + '/remediations', {
      headers: auth(technician), data: { expectedRevision: await revision(), requestId: randomUUID(), action: 'replace',
        reason: 'Kiểm thử chọn sai thiết bị', replacementSerialId: repair.serialId },
    })
    expect(wrong.status()).toBe(409)
    await revise(failed, { action: 'replace', replacementSerialId: initialSpare.serialId })
    const reused = await request.post(api + '/api' + field + '/tests/' + first.id + '/sensors/' + stillMissing.serialId + '/remediations', {
      headers: auth(technician), data: { expectedRevision: await revision(), requestId: randomUUID(), action: 'replace',
        reason: 'Kiểm thử dùng trùng serial dự phòng', replacementSerialId: initialSpare.serialId },
    })
    expect(reused.status()).toBe(409)
    await revise(stillMissing, { action: 'unresolved', confirmedDamaged: true })
  } finally { await techContext.close() }

  const stationary = stationaryGateways.find(device => device.zoneId === cluster.configuration.zoneId)
  const place = async (serialId, template) => change('/devices/' + serialId, {
    kind: 'sensor', latitude: template.latitude, longitude: template.longitude, functionalCheck: false,
    rawGpsLatitude: template.latitude, rawGpsLongitude: template.longitude,
  }, 'PUT')
  async function configure(items) {
    const config = await change('/connections/sensor-gateways/' + stationary.serialId,
      { uavGatewaySerialId: mobileGateway.serialId, sensors: items }, 'PUT')
    for (const headers of [gatewayHeaders, gatewayCredentials.get(stationary.serialId)]) {
      await data(await request.post(api + '/api/device/installation-configurations/' + config.id + '/acknowledge',
        { headers, data: { version: config.version, hash: config.hash } }))
    }
    return config
  }
  await place(initialSpare.serialId, original(failed.serialId))
  const spareConfig = { serialId: initialSpare.serialId, signalPin: 'GPIO4' }
  const partialConfig = await configure([spareConfig])
  const partial = await sync([partialConfig, companion])
  expect(partial.snapshot.isPartial).toBe(true)
  expect((await progress()).canComplete).toBe(false)

  const originalAt = new Date(Date.parse(appointmentAt) + 86400000).toISOString()
  await change('/reports', { complete: false, notes: 'Đã kiểm thử phần cấu hình còn hoạt động',
    reason: 'Còn một serial không có spare phù hợp', proposedReturnVisitAt: originalAt, images: [image] })
  const [report] = (await progress()).reports
  const saved = await read(adminAccount, field + '/reports/' + report.id)
  const shortage = saved.shortages.filter(row => row.missing > 0)
  expect(shortage).toHaveLength(1)
  const line = shortage[0]
  expect(line).toMatchObject({ lineId: original(stillMissing.serialId).lineId, passed: 1, missing: 1 })
  const schedule = { officeCode, appointmentAt: originalAt, preparationMinutes: 20, installationMinutes: 35 }
  const attemptSchedule = async trip => request.post(api + '/api' + field + '/trip/schedule',
    { headers: auth(adminAccount), data: { expectedRevision: await revision(), trip } })
  expect((await attemptSchedule(schedule)).status()).toBe(409)
  await write(adminAccount, field + '/reports/review', { expectedRevision: await revision(), reportId: report.id, accept: true })
  expect((await attemptSchedule(schedule)).status()).toBe(409)
  await change('/trip/start-return')
  const beforeReturn = await progress()
  await change('/trip/finish-return', { stockReturns: beforeReturn.stockReturns.map(row =>
    ({ serialId: row.serialId, condition: row.condition })) })
  const returnAt = await verifyReturnVisitSchedule({ api, request, admin, adminAccount, technician, field, testInfo })
  const requested = await read(technician, stockPath)
  expect(requested.requiresQuantityApproval).toBe(true)
  expect(requested.requirements).toEqual([expect.objectContaining({ lineId: line.lineId, quantity: 1 })])
  const entries = [{ proposalLineId: line.lineId, typeId: line.typeId, serials: [visitStock[1]] },
    { typeId: line.typeId, serials: [visitStock[2]], reason: 'Dự phòng khi lắp lại' }]
  const submitStock = async planned => request.post(api + '/api' + stockPath + '/submit',
    { headers: auth(technician), data: { expectedRevision: await revision(), entries: planned } })
  expect((await submitStock(entries)).status()).toBe(409)
  const quantities = await write(technician, stockPath + '/quantities', { expectedRevision: await revision(),
    spares: [{ typeId: line.typeId, quantity: 1, reason: 'Dự phòng khi lắp lại' }] })
  const allocated = await approveAllocation({ read, write, technician, adminAccount, stockPath, quantities })
  const returnMain = allocated.report.entries.find(entry => entry.proposalLineId === line.lineId).serials[0]
  const returnSpare = allocated.report.entries.find(entry => entry.proposalLineId == null).serials[0]
  expect([returnMain, returnSpare]).not.toContain(failed.serial)
  expect((await submitStock(entries)).status()).toBe(409)
  const plan = (await progress()).trips.at(-1).plan
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(Date.parse(plan.earliestDepartureAt) + 1000))
  expect((await submitStock([{ ...entries[0], serials: [failed.serial] }, entries[1]])).status()).toBe(409)
  const beforeDeparture = await request.post(api + '/api' + field + '/trip/depart',
    { headers: auth(technician), data: { expectedRevision: await revision() } })
  expect(beforeDeparture.status()).toBe(409)
  await confirmPickup(write, technician, stockPath, allocated)
  await change('/trip/depart')
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(Date.parse(returnAt) + 1000))
  await change('/trip/arrive', { images: [image] })
  await change('/trip/start-installation')
  const installed = (await progress()).devices.find(row => row.serial === returnMain)
  await place(installed.serialId, original(stillMissing.serialId))
  const completedConfiguration = await configure([spareConfig, { serialId: installed.serialId, signalPin: 'GPIO5' }])
  const final = await sync([completedConfiguration, companion])
  expect(final.snapshot.isPartial).toBe(false)
  expect((await progress()).trips.map(trip => trip.number)).toEqual([1, 2])
  return { attempt: final, returnSpare }
}

export async function verifyReturnVisitSchedule({ api, request, admin, adminAccount, technician, field, testInfo }) {
  const headers = account => ({ Authorization: 'Bearer ' + account.accessToken })
  async function read(account, path) {
    const response = await request.get(api + '/api' + path, { headers: headers(account) })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  const progress = () => read(technician, field)
  async function post(account, path, body, status = 204) {
    const response = await request.post(api + '/api' + field + path, {
      headers: headers(account), data: { expectedRevision: (await progress()).revision, ...body },
    })
    expect(response.status(), await response.text()).toBe(status)
  }
  const initial = await progress()
  const [report] = initial.reports
  const originalAt = report.proposedReturnVisitAt
  const returnAt = new Date(Date.parse(originalAt) + 2 * 3600000).toISOString()
  const { officeCode, preparationMinutes, installationMinutes } = initial.trips.at(-1).plan
  const trip = { officeCode, preparationMinutes, installationMinutes, appointmentAt: returnAt }
  const { images } = await read(technician, field + '/reports/' + report.id)
  await post(adminAccount, '/trip/schedule', { trip }, 409)
  const jobScreen = '/app' + field.replace('/field-work', '') + '?work=devices'
  await admin.goto(jobScreen)
  const disclosure = admin.getByText('Gợi ý và lập lịch chuyến lắp đặt bổ sung', { exact: true })
  await disclosure.click()
  await expect(admin.getByText(/Giờ đã thống nhất còn khả thi/)).toBeVisible()
  await disclosure.click()
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(Date.parse(originalAt) + 1000))
  await disclosure.click()
  await expect(admin.getByText(/Giờ quay lại đã duyệt đã qua/)).toBeVisible()
  const reason = 'Khách đã thống nhất đổi giờ quay lại.'
  await admin.getByRole('button', { name: 'Yêu cầu xác nhận lại giờ hẹn' }).click()
  const dialog = admin.getByRole('dialog')
  await dialog.getByLabel('Lý do').fill(reason)
  await dialog.getByRole('button', { name: 'Xác nhận', exact: true }).click()
  await expect.poll(async () => (await progress()).status).toBe('REWORK')
  const notices = await read(technician, '/notifications?feed=true&term=' + encodeURIComponent(reason))
  expect(notices.items).toContainEqual(expect.objectContaining({ subject: 'Cần xác nhận lại lịch lắp đặt bổ sung', message: reason }))
  await post(technician, '/reports', { complete: false, notes: report.notes, reason: report.reason, images, proposedReturnVisitAt: returnAt })
  const pending = await progress()
  const revised = pending.reports[0]
  expect(revised).toMatchObject({ tripId: report.tripId, revision: report.revision + 1, status: 'PENDING' })
  expect(revised.id).not.toBe(report.id)
  expect(pending.trips).toHaveLength(1)
  await post(adminAccount, '/trip/schedule', { trip }, 409)
  await post(adminAccount, '/reports/review', { reportId: revised.id, accept: true })
  await admin.reload()
  await disclosure.click()
  await expect(admin.getByText(/Giờ đã thống nhất còn khả thi/)).toBeVisible()
  const form = admin.getByRole('form', { name: 'Lập lịch và phân công kỹ thuật viên' })
  await expect(form.getByLabel('Giờ hẹn lắp đặt')).toHaveAttribute('readonly', '')
  await form.getByRole('button', { name: 'Tính lịch công tác' }).click()
  const confirm = form.getByRole('button', { name: 'Xác nhận lịch bổ sung' })
  await expect(confirm).toBeEnabled()
  await confirm.scrollIntoViewIfNeeded()
  await admin.screenshot({ path: testInfo.outputPath('approved-return-visit.png') })
  const response = admin.waitForResponse(res => new URL(res.url()).pathname === '/api' + field + '/trip/schedule' && res.request().method() === 'POST')
  await confirm.click()
  expect((await response).status()).toBe(204)
  const scheduled = await progress()
  expect(scheduled.trips.map(trip => trip.number)).toEqual([1, 2])
  const second = scheduled.trips[1]
  expect(Date.parse(second.plan.appointmentAt)).toBe(Date.parse(returnAt))
  expect(Date.parse(second.plan.earliestDepartureAt)).toBeLessThan(Date.parse(returnAt))
  expect(Date.parse(second.plan.expectedReturnAt)).toBeGreaterThan(Date.parse(returnAt))
  await writeFile(testInfo.outputPath('return-visit.json'), JSON.stringify({
    job: field, originalReportId: report.id, approvedReportId: revised.id, previousTripId: report.tripId,
    newTripId: second.id, appointmentAt: second.plan.appointmentAt,
  }, null, 2))
  return returnAt
}
