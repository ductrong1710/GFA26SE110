import { expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { writeFile } from 'node:fs/promises'
import { restrictBrowserApi } from './test-isolation.js'

export async function verifyInstallationReturnVisit({ api, request, data, read, write, auth, adminAccount, technician, field,
  image, placed, mobileGateway, stationaryGateways, gatewayCredentials, configurations, syncFieldSensors,
  stockPath, officeCode, appointmentAt, firstSpare, returnMain, returnSpare, browser, baseURL, testInfo }) {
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
    proposedPointKey: template.proposedPointKey,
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

  const returnAt = new Date(Date.parse(appointmentAt) + 86400000).toISOString()
  await change('/reports', { complete: false, notes: 'Đã kiểm thử phần cấu hình còn hoạt động',
    reason: 'Còn một serial không có spare phù hợp', proposedReturnVisitAt: returnAt, images: [image] })
  const [report] = (await progress()).reports
  const saved = await read(adminAccount, field + '/reports/' + report.id)
  const shortage = saved.shortages.filter(row => row.missing > 0)
  expect(shortage).toHaveLength(1)
  const line = shortage[0]
  expect(line).toMatchObject({ lineId: original(stillMissing.serialId).lineId, passed: 1, missing: 1 })
  await write(adminAccount, field + '/reports/review', { expectedRevision: await revision(), reportId: report.id, accept: true })
  const schedule = { officeCode, appointmentAt: returnAt, preparationMinutes: 20, installationMinutes: 35 }
  const attemptSchedule = async trip => request.post(api + '/api' + field + '/trip/schedule',
    { headers: auth(adminAccount), data: { expectedRevision: await revision(), trip } })
  expect((await attemptSchedule(schedule)).status()).toBe(409)
  await change('/trip/start-return')
  const beforeReturn = await progress()
  await change('/trip/finish-return', { stockReturns: beforeReturn.stockReturns.map(row =>
    ({ serialId: row.serialId, condition: row.condition })) })
  expect((await attemptSchedule({ ...schedule, appointmentAt: new Date(Date.parse(returnAt) + 3600000).toISOString() })).status()).toBe(409)
  await data(await attemptSchedule(schedule))
  expect((await progress()).trips).toHaveLength(2)
  const requested = await read(technician, stockPath)
  expect(requested.requiresQuantityApproval).toBe(true)
  expect(requested.requirements).toEqual([expect.objectContaining({ lineId: line.lineId, quantity: 1 })])
  const entries = [{ proposalLineId: line.lineId, typeId: line.typeId, serials: [returnMain] },
    { typeId: line.typeId, serials: [returnSpare], reason: 'Dự phòng khi lắp lại' }]
  const submitStock = async planned => request.post(api + '/api' + stockPath + '/submit',
    { headers: auth(technician), data: { expectedRevision: await revision(), entries: planned } })
  expect((await submitStock(entries)).status()).toBe(409)
  const quantities = await write(technician, stockPath + '/quantities', { expectedRevision: await revision(),
    spares: [{ typeId: line.typeId, quantity: 1, reason: 'Dự phòng khi lắp lại' }] })
  await write(adminAccount, '/admin/inventory/stock-requests/' + quantities.report.id + '/review',
    { expectedVersion: quantities.report.version, approve: true })
  expect((await submitStock(entries)).status()).toBe(409)
  const plan = (await progress()).trips.at(-1).plan
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(Date.parse(plan.earliestDepartureAt) + 1000))
  expect((await submitStock([{ ...entries[0], serials: [failed.serial] }, entries[1]])).status()).toBe(409)
  const stocked = await data(await submitStock(entries))
  const beforeDeparture = await request.post(api + '/api' + field + '/trip/depart',
    { headers: auth(technician), data: { expectedRevision: await revision() } })
  expect(beforeDeparture.status()).toBe(409)
  await write(adminAccount, '/admin/inventory/stock-requests/' + stocked.report.id + '/review',
    { expectedVersion: stocked.report.version, approve: true })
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
  return final
}
