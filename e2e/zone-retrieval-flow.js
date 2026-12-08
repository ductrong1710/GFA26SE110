import { expect } from '@playwright/test'
import { writeFile } from 'node:fs/promises'
import { restrictBrowserApi } from './test-isolation.js'

const vietnamDate = value => new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Bangkok', year: 'numeric', month: '2-digit',
  day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(new Date(value)).replace(' ', 'T')

export async function verifyZoneRetrieval({ api, browser, baseURL, request, data, read, admin, adminAccount, technician, contract,
  zoneId, checkZoneId, owner, gateway, gatewayHeaders, officeCode, image, testInfo }) {
  const contractId = contract.split('/').at(-1)
  const terms = (await read(adminAccount, contract)).zonePeriods
  const lastEnd = checkZoneId ? Date.parse(terms.find(term => term.zoneId === zoneId).endsAt) :
    Math.max(...terms.map(term => Date.parse(term.endsAt)))
  const expired = new Date(lastEnd + (checkZoneId ? 3600000 : 86400000))
  const appointment = new Date(expired.getTime() + 4 * 3600000)
  await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(expired.getTime()))
  await admin.clock.setFixedTime(expired)
  await admin.goto('/app/rental-contracts/electronic/' + contractId)
  await admin.getByRole('link', { name: 'Xem phạm vi thu hồi' }).click()
  const screen = admin.locator('.retrieval-page')
  const scope = await read(adminAccount, '/rental-retrievals/rentals/' + contractId)
  const zone = scope.zones.find(item => item.zoneId === zoneId)
  const serials = scope.eligible.filter(item => item.zoneId === zoneId || !checkZoneId && item.zoneId === null)
  expect(serials.length).toBeGreaterThan(0)
  if (checkZoneId) {
    expect(scope.eligible.every(item => item.zoneId === zoneId)).toBe(true)
    expect(scope.protected.filter(item => item.zoneId === null)).toHaveLength(2)
  } else expect(scope.eligible.some(item => item.zoneId === null)).toBe(true)
  await screen.getByRole('checkbox', { name: zone.name, exact: true }).check()
  if (!checkZoneId) await screen.getByRole('checkbox', { name: 'Thiết bị dùng chung cấp nông trại' }).check()
  await screen.getByLabel('Trụ sở').selectOption(officeCode)
  await screen.getByLabel('Giờ hẹn tại nông trại (UTC+7)').fill(vietnamDate(appointment))
  await screen.getByLabel('Thời gian chuẩn bị (phút)').fill('20')
  await screen.getByLabel('Thời gian làm việc (phút)').fill('30')
  await screen.getByRole('button', { name: 'Tính lộ trình và kiểm tra lịch KTV' }).click()
  await screen.getByRole('combobox', { name: 'Kỹ thuật viên', exact: true }).selectOption({ label: 'Kỹ thuật viên lắp đặt công khai' })
  await screen.getByRole('button', { name: 'Phân công thu hồi' }).click()
  await expect(admin).toHaveURL(/\/app\/rental-retrievals\/\d+$/)
  const pathname = new URL(admin.url()).pathname
  const endpoint = pathname.replace('/app/', '/')
  const plan = (await read(adminAccount, endpoint)).plan
  const onSite = new Date(plan.appointmentAt)
  const context = await browser.newContext({ baseURL, viewport: { width: 390, height: 850 } })
  try {
    await restrictBrowserApi(context, baseURL, api)
    await context.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), technician)
    const ktv = await context.newPage()
    const setTime = async value => {
      const at = new Date(value)
      await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(at.getTime()))
      await ktv.clock.setFixedTime(at)
    }
    await setTime(plan.earliestDepartureAt)
    await ktv.goto(pathname)
    const confirm = async (page, name, field) => {
      await page.getByRole('button', { name, exact: true }).click()
      const dialog = page.getByRole('dialog')
      if (field) await field(dialog)
      await dialog.getByRole('button', { name: 'Xác nhận', exact: true }).click()
      await expect(dialog).toHaveCount(0)
    }
    await confirm(ktv, 'Xuất phát')
    await setTime(onSite)
    await confirm(ktv, 'Đã đến nông trại', dialog => dialog.locator('input[type="file"]').setInputFiles({
      name: 'arrived.png', mimeType: image.contentType, buffer: Buffer.from(image.dataBase64, 'base64'),
    }))
    await confirm(ktv, 'Bắt đầu thu hồi')
    for (const item of serials) {
      const card = ktv.locator('.retrieval-device').filter({ hasText: item.serial })
      await card.getByRole('button', { name: 'Ghi nhận số sê-ri' }).click()
      const dialog = ktv.getByRole('dialog')
      await dialog.getByLabel('Tình trạng tại nông trại').selectOption('Removed')
      await dialog.getByRole('button', { name: 'Xác nhận', exact: true }).click()
      await expect(dialog).toHaveCount(0)
    }
    if (checkZoneId) {
      await verifyTechnicalFlight({ page: ktv, api, request, data, read, owner, technician, endpoint, checkZoneId,
        gateway, headers: gatewayHeaders, onSite, setTime, testInfo })
      await ktv.getByRole('tab', { name: /Serial/ }).click()
    }
    await setTime(plan.expectedCompletionAt)
    await confirm(ktv, 'Gửi báo cáo')
    await confirm(ktv, 'Rời nông trại về HQ')
    await setTime(plan.expectedReturnAt)
    await confirm(ktv, 'Xác nhận đã về HQ')
    await admin.reload()
    await confirm(admin, 'Duyệt báo cáo')
    for (const item of serials) {
      const card = admin.locator('.retrieval-device').filter({ hasText: item.serial })
      await card.getByRole('button', { name: 'Xác nhận HQ tiếp nhận' }).click()
      await admin.getByRole('dialog').getByRole('button', { name: 'Xác nhận', exact: true }).click()
      await expect(admin.getByRole('dialog')).toHaveCount(0)
      await card.getByRole('button', { name: 'Kiểm kê tình trạng' }).click()
      await admin.getByRole('dialog').getByLabel('Kết quả kiểm kê').selectOption('Available')
      await admin.getByRole('dialog').getByRole('button', { name: 'Xác nhận', exact: true }).click()
      await expect(card.getByText('Đã nhập kho')).toBeVisible()
    }
    await confirm(admin, 'Kết thúc chuyến')
    await expect.poll(async () => (await read(adminAccount, endpoint)).status).toBe('Completed')
    await ktv.reload()
    await expect(ktv.getByText('Đã hoàn tất', { exact: true })).toBeVisible()
    for (const width of [390, 768, 1440]) {
      await ktv.setViewportSize({ width, height: 900 })
      await expect(ktv.locator('.retrieval-device')).toHaveCount(serials.length)
      expect(await ktv.locator('.retrieval-page').evaluate(el => el.scrollWidth <= el.clientWidth + 1)).toBe(true)
      await ktv.screenshot({ path: testInfo.outputPath((checkZoneId ? 'zone-retrieval-shared-' : 'zone-retrieval-') + width + '.png') })
    }
  } finally {
    await context.close()
  }
}

async function verifyTechnicalFlight({ page, api, request, data, read, owner, technician, endpoint, checkZoneId,
  gateway, headers, onSite, setTime, testInfo }) {
  const work = await read(technician, endpoint)
  expect(work.requiredFlights.map(zone => zone.zoneId)).toEqual([checkZoneId])
  await page.getByRole('tab', { name: 'Bay kiểm tra' }).click()
  const equipment = await read(technician, endpoint + '/flight-equipment/' + checkZoneId)
  expect(equipment).toHaveLength(1)
  await page.getByRole('combobox', { name: 'UAV và bộ thu dữ liệu' }).selectOption(String(gateway.id))
  const occursAt = new Date(onSite.getTime() + 10 * 60000)
  await page.getByLabel('Bắt đầu bay (UTC+7)').fill(vietnamDate(occursAt))
  await page.getByLabel('Kết thúc dự kiến (UTC+7)').fill(vietnamDate(onSite.getTime() + 20 * 60000))
  for (const [index, target] of equipment[0].targets.entries()) {
    await page.locator('input[name="x-' + target.id + '"]').fill(String(index))
    await page.locator('input[name="y-' + target.id + '"]').fill('0')
    await page.locator('input[name="z-' + target.id + '"]').fill('1')
  }
  await page.getByRole('button', { name: 'Lập lịch bay kỹ thuật' }).click()
  await expect(page.locator('summary').filter({ hasText: 'Đã lên lịch' })).toBeVisible()
  const gatewayApi = api + '/api/device/gateways/' + gateway.id
  const plan = await data(await request.get(gatewayApi + '/missions/next', { headers }))
  const missionApi = gatewayApi + '/missions/' + plan.id
  const post = async (path, body = {}) => data(await request.post(path, { headers, data: body }))
  await post(missionApi + '/downloaded')
  await setTime(occursAt)
  const launch = { session: 'b'.repeat(32), planRevision: plan.planRevision }
  await post(missionApi + '/launch/ready', launch)
  await page.getByRole('checkbox', { name: 'Thiết bị đã sẵn sàng trên mặt đất' }).check()
  await page.getByRole('checkbox', { name: 'Khu vực bay an toàn' }).check()
  await page.getByRole('button', { name: 'Xác nhận an toàn cất cánh' }).click()
  await expect(page.getByText(/Bộ thu đã sẵn sàng/)).toBeVisible()
  expect((await post(missionApi + '/launch/consume', launch)).state).toBe('START_ACCEPTED')
  const allowed = await data(await request.get(gatewayApi + '/collection-targets', { headers }))
  expect([...new Set(allowed.map(target => target.zoneId))]).toEqual([checkZoneId])
  const currentZone = await read(owner, '/crop-conversions/zones/' + checkZoneId + '/eligibility')
  const installedChannels = new Set(currentZone.devices.flatMap(device => device.channelIds))
  const records = []
  const measuredAt = new Date(occursAt.getTime() + 60000).toISOString()
  const collectedAt = new Date(occursAt.getTime() + 61000).toISOString()
  for (const target of allowed) {
    if (!plan.targets.some(row => row.sensorNodeId === target.sensorNodeId)) continue
    const channels = await read(owner, '/sensor-nodes/' + target.sensorNodeId + '/channels')
    const channel = channels.find(row => installedChannels.has(row.id) && row.isActive && row.channelCode?.endsWith('air_temperature'))
    expect(channel).toBeTruthy()
    records.push({ sensorNodeCode: target.sensorNodeCode, channelCode: channel.channelCode,
      sourceRecordKey: 'b98-flight-' + plan.id + '-' + target.sensorNodeId, measuredAt, collectedAt, value: 24 })
  }
  expect(records).toHaveLength(plan.targets.length)
  await setTime(occursAt.getTime() + 120000)
  const synced = await post(gatewayApi + '/sync', { batchKey: 'b98-flight-' + plan.id, missionId: plan.id, records,
    collectionResults: plan.targets.map(target => ({ sensorNodeId: target.sensorNodeId, status: 'SUCCESS', attemptNo: 1, recordsReceived: 1 })) })
  expect(synced.accepted, JSON.stringify(synced.records)).toBe(records.length)
  await post(missionApi + '/complete')
  await expect(page.locator('summary').filter({ hasText: 'Đã có kết quả Mission' })).toBeVisible()
  const evidence = page.getByText(new RegExp(records.length + ' số đo hợp lệ'))
  await expect(evidence).toBeVisible()
  await evidence.scrollIntoViewIfNeeded()
  await page.screenshot({ path: testInfo.outputPath('zone-retrieval-flight.png') })
}
