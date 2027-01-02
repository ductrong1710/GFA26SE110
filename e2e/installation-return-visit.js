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
    reason: 'Còn một serial không có spare phù hợp', proposedReturnVisitAt: originalAt, returnPreparationMinutes: 20, returnInstallationMinutes: 35, images: [image] })
  const [report] = (await progress()).reports
  const saved = await read(adminAccount, field + '/reports/' + report.id)
  const shortage = saved.shortages.filter(row => row.missing > 0)
  expect(shortage).toHaveLength(1)
  const line = shortage[0]
  expect(line).toMatchObject({ lineId: original(stillMissing.serialId).lineId, passed: 1, missing: 1, retained: 1, replacementRequired: 1 })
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
  const allocated = await read(technician, stockPath)
  expect(allocated.report.status).toBe('Allocated')
  expect(allocated.requirements).toEqual([expect.objectContaining({ lineId: line.lineId, quantity: 1 })])
  const returnMain = allocated.report.entries.find(entry => entry.proposalLineId === line.lineId).serials[0]
  expect(returnMain).not.toBe(failed.serial)
  const plan = (await progress()).trips.at(-1).plan
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(Date.parse(plan.earliestDepartureAt) + 1000))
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
  return { attempt: final }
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
  // New flow: no separate approval or manual Admin scheduling. The worker
  // rechecks the approved report as soon as stock and the prior return permit.
  let initial = await progress()
  const [report] = initial.reports
  const originalAt = report.proposedReturnVisitAt
  const jobScreen = '/app' + field.replace('/field-work', '') + '?work=devices'
  if (initial.supplementSchedule?.status === 'needsScheduling') {
    const returnAt = new Date(Date.parse(originalAt) + 86400000).toISOString()
    const job = field.replace('/field-work', '')
    const details = await read(technician, job)
    const response = await request.post(api + '/api/mf01/schedules/installation/' + details.id + '/confirm', {
      headers: headers(technician),
      data: { expectedRevision: initial.revision, expectedEventId: details.supplementScheduleEventId, outcome: 'AGREED', appointmentAt: returnAt },
    })
    expect(response.ok(), await response.text()).toBe(true)
  }
  await expect.poll(async () => (await progress()).trips.length, { timeout: 90000 }).toBe(2)
  const scheduled = await progress()
  expect(scheduled.reports[0]).toMatchObject({ id: report.id, status: 'APPROVED' })
  expect(scheduled.trips.map(trip => trip.number)).toEqual([1, 2])
  const second = scheduled.trips[1]
  await admin.goto(jobScreen)
  await expect(admin.getByText('Gợi ý và lập lịch chuyến lắp đặt bổ sung', { exact: true })).toHaveCount(0)
  await admin.screenshot({ path: testInfo.outputPath('approved-return-visit.png') })
  await writeFile(testInfo.outputPath('return-visit.json'), JSON.stringify({
    job: field, originalReportId: report.id, approvedReportId: report.id, previousTripId: report.tripId,
    newTripId: second.id, appointmentAt: second.plan.appointmentAt,
  }, null, 2))
  return second.plan.appointmentAt
}
