import { verifyMaintenance } from './verify-maintenance'
import { runMission } from './run-mission'
import { repairDevice } from './repair-device'
import { vietnamDateTimeInput } from '../src/shared/utils/display.js'
import { expect } from '@playwright/test'

export async function installAndActivate(browser, admin, seed, requestId, owner, password, farm) {
  const tech = await seed('/api/users', { email: 'installation-tech@example.com', fullName: 'Installation Tech', password, roles: ['Technician'] })
  const uav = await seed('/api/uavs', { code: 'ORCHARD-UAV', name: 'Orchard UAV', status: 'ONLINE' })
  const gateway = await seed('/api/gateways', { code: 'ORCHARD-GW', name: 'Orchard gateway', gatewayType: 'UAV_GATEWAY', status: 'ONLINE' })
  const zone = await seed(`/api/farms/${farm.id}/zones`, { name: 'South orchard' })
  const sensor = await seed('/api/sensor-nodes', { zoneId: zone.id, name: 'Orchard moisture', deviceCode: 'ORCHARD-SOIL', latitude: 10.501, longitude: 105.701, status: 'ONLINE' })
  await admin.getByRole('link', { name: 'Yêu cầu lắp đặt', exact: true }).click()
  await admin.getByRole('button', { name: 'Mở yêu cầu #' + requestId, exact: true }).click()
  await admin.getByRole('combobox', { name: 'Kỹ thuật viên' }).selectOption(String(tech.id))
  const date = new Date(Date.now() + 2 * 86400000).toISOString().slice(0, 10)
  await admin.getByLabel('Lịch hẹn').fill(date + 'T12:00')
  await admin.getByLabel('Ghi chú phân công').fill('Install at the agreed orchard site')
  await admin.getByRole('button', { name: 'Tạo công việc lắp đặt' }).click()
  const receipt = await admin.getByText(/Công việc lắp đặt #\d+ created/).innerText()
  const jobId = Number(receipt.match(/#(\d+)/)[1])
  async function openJob(page) {
    await page.goto('/app/installation-jobs')
    await page.getByRole('button', { name: 'Mở công việc #' + jobId, exact: true }).click()
  }
  await openJob(admin)
  await admin.getByRole('combobox', { name: 'Device 1 for Monitoring UAV' }).selectOption('uav:' + uav.id)
  await admin.getByRole('combobox', { name: 'Device 1 for Mobile gateway' }).selectOption('gateway:' + gateway.id)
  await admin.getByLabel('Ghi chú cấp thiết bị').fill('Asset serial verified')
  const allocation = admin.waitForResponse(r => r.request().method() === 'PUT' && r.url().endsWith('/devices'))
  await admin.getByRole('button', { name: 'Lưu thiết bị được cấp' }).click()
  expect((await allocation).ok()).toBeTruthy()
  const employee = await browser.newContext({ baseURL: 'http://127.0.0.1:5179' })
  const customer = await browser.newContext({ baseURL: 'http://127.0.0.1:5179' })
  async function login(context, email) {
    const page = await context.newPage()
    await page.goto('/dang-nhap')
    await page.getByLabel('Email', { exact: true }).fill(email)
    await page.locator('input[name=password]').fill(password)
    await page.locator('button[type=submit]').click()
    await expect(page).toHaveURL(/\/app/)
    await openJob(page)
    return page
  }
  try {
    const work = await login(employee, tech.email)
    const ownerPage = await login(customer, owner.email)
    await work.getByRole('button', { name: 'Bắt đầu lắp đặt' }).click()
    for (const revision of [1, 2]) {
      await work.getByRole('button', { name: 'Lập báo cáo lắp đặt' }).click()
      for (const device of [uav, gateway]) {
        await work.getByLabel('Vị trí lắp đặt cho ' + device.code).fill('Orchard dock')
        for (const label of ['Phụ kiện', 'Kết nối', 'Vận hành'])
          await work.getByRole('combobox', { name: label + ' for ' + device.code }).selectOption('true')
        await work.getByLabel('Bằng chứng kiểm tra cho ' + device.code).fill('Connectivity and operating checks passed at the dock')
      }
      await work.getByLabel('Ghi chú lắp đặt và bàn giao').fill(revision === 1 ? 'Delivered and demonstrated to owner' : 'Repeated connectivity checks after administrator review')
      const image = { name: 'signed.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') }
      for (const label of ['Hợp đồng đã ký', 'Biên bản bàn giao lắp đặt đã ký']) {
        const group = work.getByRole('region', { name: 'Báo cáo lắp đặt của kỹ thuật viên', exact: true }).getByRole('group', { name: label, exact: true })
        await group.getByLabel('Thêm ảnh minh chứng').setInputFiles(image)
        await expect(group.getByAltText('Ảnh minh chứng 1')).toBeVisible()
      }
      await work.getByRole('button', { name: 'Gửi báo cáo lắp đặt' }).click()
      await expect(work.getByRole('button', { name: 'Xem phiên bản báo cáo ' + revision, exact: true })).toBeVisible()
      await openJob(admin)
      await admin.getByRole('button', { name: 'Xem phiên bản báo cáo ' + revision, exact: true }).click()
      await expect(admin.getByRole('button', { name: 'Phê duyệt lắp đặt', exact: true })).toHaveCount(0)
      await openJob(ownerPage)
      await ownerPage.getByRole('button', { name: 'Xem phiên bản báo cáo ' + revision, exact: true }).click()
      await ownerPage.getByLabel('Ghi chú quyết định').fill('Received the installed equipment')
      await ownerPage.getByRole('button', { name: 'Xác nhận bàn giao' }).click()
      await expect(ownerPage.getByText('Đã ghi nhận quyết định lắp đặt.')).toBeVisible()
      await openJob(admin)
      await admin.getByRole('button', { name: 'Xem phiên bản báo cáo ' + revision, exact: true }).click()
      if (revision === 1) {
        await admin.getByLabel('Ghi chú quyết định').fill('Repeat connectivity checks at the final installation location')
        await admin.getByRole('button', { name: 'Yêu cầu lắp đặt lại', exact: true }).click()
        await expect(admin.getByText('Đã ghi nhận quyết định lắp đặt.', { exact: true })).toBeVisible()
        await openJob(work)
        await work.getByRole('button', { name: 'Xem phiên bản báo cáo 1', exact: true }).click()
        await expect(work.getByText(/Đã trả .*Repeat connectivity checks at the final installation location/)).toBeVisible()
      }
    }
    await admin.getByRole('button', { name: 'Xem phiên bản báo cáo 1', exact: true }).click()
    await expect(admin.getByText('Delivered and demonstrated to owner', { exact: true })).toBeVisible()
    await expect(admin.getByRole('button', { name: 'Phê duyệt lắp đặt', exact: true })).toHaveCount(0)
    await admin.getByRole('button', { name: 'Xem phiên bản báo cáo 2', exact: true }).click()
    await expect(admin.getByText('Repeated connectivity checks after administrator review', { exact: true })).toBeVisible()
    await admin.getByLabel('Ghi chú quyết định').fill('Verified signed handover and report')
    await admin.getByRole('button', { name: 'Phê duyệt lắp đặt' }).click()
    await admin.getByRole('link', { name: 'Mở hợp đồng thuê' }).click()
    const contractButton = admin.getByRole('button', { name: /(?:Mở hợp đồng #)/ }).first()
    const contractId = Number((await contractButton.innerText()).match(/#(\d+)/)[1])
    const button = 'Mở hợp đồng #' + contractId
    await admin.getByRole('button', { name: button, exact: true }).click()
    await admin.getByLabel('Ghi chú quyết định').fill('Agreed rental period has started')
    const region = admin.getByRole('region', { name: 'Hợp đồng thuê #' + contractId, exact: true })
    await expect(region.getByText('Công việc lắp đặt', { exact: true }).locator('xpath=following-sibling::dd[1]')).toHaveText('#' + jobId)
    const tomorrow = new Date(Date.now() + 7 * 3600000 + 86400000).toISOString().slice(0, 10)
    const expectedStart = new Date(tomorrow + 'T00:00:00+07:00')
    const displayedStart = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }).format(expectedStart)
    await expect(region.getByText('Bắt đầu thuê', { exact: true }).locator('xpath=following-sibling::dd[1]')).toHaveText(displayedStart)
    await admin.getByRole('button', { name: 'Lưu thao tác hợp đồng' }).click()
    await expect(admin.getByRole('alert').filter({ hasText: /Activation requires/ }).first()).toBeVisible()
    await admin.getByLabel('Thao tác hợp đồng').selectOption('confirm-start')
    await admin.getByLabel('Ngày bắt đầu thuê đã thống nhất').fill(vietnamDateTimeInput(new Date()))
    await admin.getByLabel('Ghi chú quyết định').fill('Customer agreed to begin at handover today')
    await admin.getByRole('button', { name: 'Lưu thao tác hợp đồng' }).click()
    await expect(admin.getByText('Đã cập nhật hợp đồng thuê.')).toBeVisible()
    const contract = ownerPage.getByRole('region', { name: 'Hợp đồng thuê #' + contractId, exact: true })
    await expect(async () => {
      await ownerPage.goto('/app/rental-contracts')
      await ownerPage.getByRole('button', { name: button, exact: true }).click()
      await expect(contract.getByText(/(?:Đang hoạt động)/i)).toBeVisible({ timeout: 1000 })
    }).toPass({ timeout: 20000 })
    await expect(contract.getByText(uav.code + ' · ' + uav.name)).toBeVisible()
    const credential = await seed('/api/gateways/' + gateway.id + '/credential')
    await runMission(ownerPage, farm, uav, gateway, sensor, true, credential.apiKey)
    await runMission(ownerPage, farm, uav, gateway, sensor)
    const spare = await seed('/api/uavs', { code: 'ORCHARD-SPARE', name: 'Replacement orchard UAV', status: 'ONLINE' })
    await repairDevice(ownerPage, admin, work, contractId, uav, tech.id, spare)
    await ownerPage.goto('/app/rental-contracts')
    await ownerPage.getByRole('button', { name: button, exact: true }).click()
    await expect(contract.getByText(spare.code + ' · ' + spare.name)).toBeVisible()
    await verifyMaintenance(ownerPage, admin, work, contractId, spare, tech.id)
  } finally { await employee.close(); await customer.close() }
}
