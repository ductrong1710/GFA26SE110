import { expect } from '@playwright/test'
import { readFile, writeFile } from 'node:fs/promises'
import { restrictBrowserApi } from './test-isolation.js'
import { fillServiceVisit } from './incident-assignment.js'
import { openSidebarPage } from './sidebar.js'

export async function acceptServiceInvitation(technician) {
  await technician.getByRole('button', { name: 'Nhận công việc', exact: true }).click()
  await expect(technician.getByRole('button', { name: 'Bắt đầu công việc dịch vụ' })).toBeEnabled()
}

export async function completeService(owner, admin, technician, jobId, cycle, reason, work, replacement, electronicAcceptance = false) {
  async function openJob(page) {
    await openSidebarPage(page, page === owner ? 'Theo dõi dịch vụ' : 'Công việc dịch vụ')
    await page.getByRole('link', { name: 'Mở công việc dịch vụ #' + jobId, exact: true }).click()
  }
  await openJob(technician)
  await technician.getByRole('button', { name: 'Bắt đầu công việc dịch vụ' }).click()
  await technician.getByLabel('Ghi chú phương án dịch vụ', { exact: true }).fill(work)
  if (replacement) await technician.getByLabel('Thiết bị thay thế').selectOption(replacement.code)
  await technician.getByRole('button', { name: 'Gửi phương án dịch vụ' }).click()
  await expect(technician.getByRole('heading', { name: /Phương án #\d+ · Đã đề xuất/ })).toBeVisible()
  await openJob(admin)
  await admin.getByLabel('Ghi chú duyệt phương án', { exact: true }).fill('Service method checked')
  await admin.getByRole('button', { name: 'Duyệt phương án dịch vụ' }).click()
  await expect(admin.getByRole('heading', { name: /Phương án #\d+ · Đã duyệt/ })).toBeVisible()
  await openJob(technician)
  const evidence = electronicAcceptance ? [] : ['Biên bản thỏa thuận dịch vụ đã ký']
  if (replacement && !electronicAcceptance) evidence.push('Minh chứng số sê-ri thiết bị cũ', 'Minh chứng số sê-ri thiết bị mới')
  for (const label of evidence) {
    const group = technician.getByRole('group', { name: label })
    await group.getByLabel('Thêm ảnh minh chứng').setInputFiles({ name: 'evidence.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') })
    await expect(group.getByAltText('Ảnh minh chứng 1')).toBeVisible()
  }
  await technician.getByRole('button', { name: 'Ghi nhận thực hiện phương án' }).click()
  const report = technician.getByRole('region', { name: 'Báo cáo dịch vụ của kỹ thuật viên' })
  await report.getByLabel('Nguyên nhân', { exact: true }).fill(reason)
  await report.getByLabel('Công việc đã thực hiện').fill(work)
  await report.getByLabel('Linh kiện đã sử dụng').fill('None')
  await report.getByLabel('Kết quả kiểm tra').fill('Stable power and connection throughout test')
  await report.getByLabel('Ghi chú', { exact: true }).fill('Handed back to owner for operational check')
  for (const name of ['Kết nối', 'Vận hành']) await report.getByRole('combobox', { name }).selectOption('true')
  if (!electronicAcceptance) {
    const handover = report.getByRole('group', { name: 'Biên bản bàn giao dịch vụ đã ký' })
    await handover.getByLabel('Thêm ảnh minh chứng').setInputFiles({ name: 'signed.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') })
    await expect(handover.getByAltText('Ảnh minh chứng 1')).toBeVisible()
  }
  await report.getByRole('button', { name: 'Gửi báo cáo dịch vụ' }).click()
  const revision = 'Xem phiên bản báo cáo ' + cycle
  await expect(technician.getByRole('button', { name: revision })).toBeVisible()
  await openJob(owner)
  await owner.getByRole('button', { name: revision }).click()
  await owner.getByLabel('Ghi chú quyết định').fill('Dock is working again')
  await owner.getByRole('button', { name: 'Xác nhận nghiệm thu' }).click()
  await expect(owner.getByText('Đã ghi nhận quyết định dịch vụ.')).toBeVisible()
  await openJob(admin)
  await admin.getByRole('button', { name: revision }).click()
  await admin.getByLabel('Ghi chú quyết định').fill('Verified successful tests and owner confirmation')
  await admin.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' }).click()
  if (replacement) await expect(admin.getByText('Đã ghi nhận thay thế thiết bị.', { exact: true })).toBeVisible()
  await expect(admin.getByRole('region', { name: 'Công việc dịch vụ #' + jobId, exact: true }).locator('[data-status="CLOSED"]')).toHaveText('Đã đóng')
}

export async function verifyRepair({ browser, request, baseURL, origin, owner, session, electronicId, testInfo, technicianEmail, technicianPassword }) {
  async function body(response) {
    expect(response.ok(), await response.text()).toBe(true)
    return (await response.json()).data
  }
  async function staff(email, password) {
    const staffSession = await body(await request.post(origin + '/api/auth/login', { data: { email, password } }))
    const ctx = await browser.newContext({ baseURL, viewport: { width: 1440, height: 940 } })
    await restrictBrowserApi(ctx, baseURL, origin)
    const page = await ctx.newPage()
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), staffSession)
    const user = await body(await request.get(origin + '/api/auth/me', { headers: { Authorization: 'Bearer ' + staffSession.accessToken } }))
    return { ctx, page, user }
  }
  async function screenshot(page, stage, target) {
    for (const width of [1440, 390]) {
      await page.setViewportSize({ width, height: width === 390 ? 844 : 940 })
      await target.evaluate(element => element.scrollIntoView({ block: 'center' }))
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      await page.screenshot({ animations: 'disabled', path: testInfo.outputPath(`mf03-${stage}-${width}.png`) })
    }
    await page.setViewportSize({ width: 1440, height: 940 })
  }
  const headers = { Authorization: 'Bearer ' + session.accessToken }
  const reportable = origin + '/api/device-incidents/reportable-contracts'
  const contracts = await body(await request.get(reportable, { headers }))
  const contract = contracts.find(row => row.electronicRentalId === electronicId)
  expect(contract).toBeTruthy()
  const { devices } = await body(await request.get(`${reportable}/${contract.id}/devices`, { headers }))
  expect(devices.map(row => row.kind)).toEqual(expect.arrayContaining(['UAV', 'UAV_GATEWAY', 'SENSOR', 'SENSOR_GATEWAY']))
  const device = devices.find(row => row.kind === 'UAV')
  expect(device.status).toBe('OFFLINE')
  await owner.goto('/app/device-incidents/new')
  const contractPicker = owner.getByRole('combobox', { name: 'Hợp đồng thuê' })
  const fixed = owner.locator('.incident-contract')
  if (contracts.length === 1) await expect(fixed).toContainText(`Hợp đồng điện tử #${contract.id} ·`)
  else await contractPicker.selectOption(String(contract.id))
  await screenshot(owner, '01-contract', contracts.length === 1 ? fixed : contractPicker)
  const devicePicker = owner.getByRole('combobox', { name: 'Thiết bị được giao' })
  await expect(devicePicker.getByRole('option')).toHaveCount(devices.length + 1)
  await devicePicker.selectOption(String(device.id))
  await screenshot(owner, '02-device', devicePicker)
  await owner.getByLabel('Mô tả sự cố').fill('Mất kết nối UAV tại điểm kiểm tra nguồn điện.')
  await owner.getByRole('button', { name: 'Gửi báo cáo sự cố' }).click()
  const submitted = owner.getByRole('heading', { name: /Sự cố thiết bị #\d+/ })
  const incidentId = Number((await submitted.innerText()).match(/#(\d+)/)[1])
  await screenshot(owner, '03-submitted', submitted)
  const admin = await staff(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  const technician = await staff(technicianEmail, technicianPassword)
  try {
    await admin.page.goto('/app/device-incidents')
    await admin.page.getByRole('link', { name: 'Mở sự cố #' + incidentId, exact: true }).click()
    const detail = admin.page.getByRole('region', { name: 'Sự cố thiết bị #' + incidentId, exact: true })
    await expect(detail.getByText(/Hợp đồng #/)).toContainText(device.serial)
    await screenshot(admin.page, '04-admin', detail.getByRole('heading'))
    const clock = Number(await readFile(process.env.E2E_PAID_CLOCK_FILE, 'utf8'))
    const appointment = new Date(clock + 86400000)
    await fillServiceVisit(admin.page, technician.user.id, appointment)
    await admin.page.getByLabel('Ghi chú phân công').fill('Kiểm tra nguồn UAV tại Farm và sửa đầu nối.')
    await admin.page.getByRole('button', { name: 'Tạo công việc dịch vụ' }).click()
    const receipt = admin.page.getByText(/Công việc dịch vụ #\d+ đã tạo\./)
    const jobId = Number((await receipt.innerText()).match(/#(\d+)/)[1])
    await technician.page.goto('/app/service-jobs/' + jobId)
    await acceptServiceInvitation(technician.page)
    const assigned = technician.page.getByRole('region', { name: 'Công việc dịch vụ #' + jobId, exact: true })
    await expect(assigned.getByText(/Hợp đồng #/)).toContainText(device.serial)
    await screenshot(technician.page, '05-technician', assigned.getByRole('heading', { name: 'Công việc dịch vụ #' + jobId }))
    await owner.goto('/app/dashboard')
    await admin.page.goto('/app/dashboard')
    await technician.page.goto('/app/dashboard')
    await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(appointment.getTime()))
    await completeService(owner, admin.page, technician.page, jobId, 1, 'Loose power connector', 'Reseat and check the power connector', undefined, true)
    await owner.goto('/app/device-incidents')
    await owner.getByRole('link', { name: 'Mở sự cố #' + incidentId, exact: true }).click()
    await expect(owner.getByRole('region', { name: 'Sự cố thiết bị #' + incidentId, exact: true }).locator('[data-status="RESOLVED"]')).toHaveText('Đã xử lý')
  } finally {
    await Promise.all([admin.ctx.close(), technician.ctx.close()])
  }
}
