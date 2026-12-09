import { expect } from '@playwright/test'
import { vietnamDateTimeInput } from '../src/shared/utils/display.js'
import { postFixtureAccount } from './account-mail.js'

async function createTechnician(admin, incidentId) {
  const session = await admin.evaluate(() => JSON.parse(localStorage.getItem('smartfarm.api.session')))
  const technician = await postFixtureAccount(admin.request, process.env.E2E_API_URL + '/api/users', {
    headers: { Authorization: 'Bearer ' + session.accessToken },
    data: { email: `incident-technician-${incidentId}@example.test`, password: process.env.SEED_ADMIN_PASSWORD, fullName: 'Kỹ thuật viên vườn', roles: ['Technician'] },
  })
  expect(technician.status()).toBe(201)
  return (await technician.json()).data.id
}

export async function fillServiceVisit(admin, technicianId, arrival) {
  const hour = 3600000
  await admin.getByLabel('Rời trụ sở (giờ Việt Nam)').fill(vietnamDateTimeInput(new Date(arrival.getTime() - hour)))
  await admin.getByLabel('Đến nông trại (giờ Việt Nam)').fill(vietnamDateTimeInput(arrival))
  await admin.getByLabel('Về trụ sở (giờ Việt Nam)').fill(vietnamDateTimeInput(new Date(arrival.getTime() + 2 * hour)))
  await admin.getByLabel('Kỹ thuật viên').selectOption(String(technicianId))
}

async function fillSchedule(admin, technicianId) {
  const appointment = new Date(Date.now() + 3 * 86400000).toISOString().slice(0, 10) + 'T10:00'
  await fillServiceVisit(admin, technicianId, new Date(appointment + ':00+07:00'))
  await admin.getByLabel('Ghi chú phân công').fill('Kiểm tra kết nối tại vườn')
  return appointment
}

export async function assignKnownDevice(admin, record) {
  const technicianId = await createTechnician(admin, record.id)
  await admin.reload()
  await fillSchedule(admin, technicianId)
  await expect(admin.getByLabel('Thiết bị gặp sự cố')).toHaveCount(0)
  const saved = admin.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith(`/api/device-incidents/${record.id}/jobs`))
  await admin.getByRole('button', { name: 'Tạo công việc dịch vụ' }).click()
  const response = await saved
  expect(response.status()).toBe(201)
  expect(response.request().postDataJSON()).not.toHaveProperty('rentalDeviceAssignmentId')
  const job = (await response.json()).data
  expect(job).toMatchObject({ incidentId: record.id, deviceCode: record.deviceCode, installedDevice: record.installedDevice, technicianId, status: 'PENDING_ACCEPTANCE' })
  await expect(admin.getByRole('link', { name: 'Xem công việc dịch vụ #' + job.id })).toBeVisible()
  return job
}

export async function assignReportedDevice(admin, record, fixture, query, testInfo) {
  const path = '/api/device-incidents/' + record.id
  const open = admin.getByRole('button', { name: 'Giao việc cho kỹ thuật viên' })
  const select = admin.getByLabel('Thiết bị gặp sự cố')
  const submit = admin.getByRole('button', { name: 'Tạo công việc dịch vụ' })
  const note = admin.getByLabel('Ghi chú phân công')
  const technicianId = await createTechnician(admin, record.id)
  const delayed = Promise.withResolvers()
  await admin.route(url => url.pathname === path + '/eligible-assignments', route => delayed.resolve(route), { times: 1 })
  await open.click()
  const intercepted = await delayed.promise
  await expect(submit).toBeDisabled()
  await expect(select).toBeDisabled()
  await intercepted.fulfill({ status: 503, json: { success: false } })
  await expect(admin.getByText(/Không tải được danh sách thiết bị/)).toBeVisible()
  await admin.getByRole('button', { name: 'Thử lại' }).click()
  await select.selectOption(String(fixture.assignmentId))
  await expect(submit).toBeDisabled()
  await expect(admin.getByLabel('Kỹ thuật viên')).toBeDisabled()
  const appointment = await fillSchedule(admin, technicianId)
  const list = admin.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Sự cố thiết bị' })
  await list.click()
  await admin.getByRole('button', { name: 'Tiếp tục nhập' }).click()
  for (const width of [1440, 768, 390]) {
    await admin.setViewportSize({ width, height: 900 })
    await submit.scrollIntoViewIfNeeded()
    expect(await admin.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await admin.screenshot({ path: testInfo.outputPath('assignment-' + width + '.png'), animations: 'disabled' })
  }

  // The isolated fixture records a return between reading the options and saving the job.
  expect(query(`update rental_device_assignments set returned_at = now() where id = ${fixture.assignmentId} and returned_at is null returning id`)).toContain(String(fixture.assignmentId))
  const result = () => admin.waitForResponse(r => r.url().endsWith(path + '/jobs') && r.request().method() === 'POST')
  const rejected = result()
  await submit.click()
  expect((await rejected).status()).toBe(422)
  await expect(admin.getByText('Thiết bị vừa chọn không còn đủ điều kiện. Vui lòng chọn lại.')).toBeVisible()
  expect(query(`select count(*) from service_jobs where incident_id = ${record.id}`)).toBe('0')
  await expect(select).toHaveValue('')
  await expect(submit).toBeDisabled()
  await expect(note).toHaveValue('Kiểm tra kết nối tại vườn')
  await expect(admin.getByLabel('Đến nông trại (giờ Việt Nam)', { exact: true })).toHaveValue(appointment)
  await expect(admin.getByLabel('Kỹ thuật viên')).toHaveValue(String(technicianId))
  await expect(select.locator('option[value="' + fixture.assignmentId + '"]')).toHaveCount(0)
  const remaining = select.getByRole('option', { name: /fixture-uav/ })
  const remainingId = Number(await remaining.getAttribute('value'))
  await select.scrollIntoViewIfNeeded()
  await admin.screenshot({ path: testInfo.outputPath('assignment-reselect-390.png'), animations: 'disabled' })
  await select.selectOption(String(remainingId))
  const accepted = result()
  await submit.click()
  const response = await accepted
  expect(response.status()).toBe(201)
  expect(response.request().postDataJSON().rentalDeviceAssignmentId).toBe(remainingId)
  const job = (await response.json()).data
  expect(job).toMatchObject({ incidentId: record.id, farmId: fixture.farmId, deviceCode: 'fixture-uav', technicianId, status: 'PENDING_ACCEPTANCE' })
  expect(query(`select rental_device_assignment_id from service_jobs where incident_id = ${record.id}`)).toBe(String(remainingId))
  const link = admin.getByRole('link', { name: 'Xem công việc dịch vụ #' + job.id })
  await link.click()
  const detail = admin.getByRole('region', { name: 'Công việc dịch vụ #' + job.id, exact: true })
  await expect(detail.getByRole('heading', { name: 'Lịch sử công việc' })).toBeVisible()
  await expect(detail.getByText('Kiểm tra kết nối tại vườn', { exact: true })).toBeVisible()
  await admin.goBack()
  await expect(link).toBeVisible()
  await expect(open).toHaveCount(0)
  await expect(admin.getByText('Chưa xác định thiết bị', { exact: true })).toBeVisible()
  return job
}
