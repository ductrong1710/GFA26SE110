import { expect } from '@playwright/test'
import { readFile, writeFile } from 'node:fs/promises'
import { restrictBrowserApi } from './test-isolation.js'
import { vietnamDateTimeInput } from '../src/utils/display.js'

export async function completeService(owner, admin, technician, jobId, cycle, reason, work, replacement) {
  async function openJob(page) {
    await page.getByRole('link', { name: 'Service jobs', exact: true }).click()
    await page.getByRole('button', { name: 'Open service job #' + jobId, exact: true }).click()
  }
  await openJob(technician)
  await technician.getByRole('button', { name: 'Start service work' }).click()
  await technician.getByLabel('Service plan note').fill(work)
  if (replacement) await technician.getByLabel('Replacement device').selectOption(replacement.code)
  await technician.getByRole('button', { name: 'Submit service plan' }).click()
  await expect(technician.getByRole('heading', { name: /Plan #\d+ · PROPOSED/ })).toBeVisible()
  await openJob(admin)
  await admin.getByLabel('Service plan review note').fill('Service method checked')
  await admin.getByRole('button', { name: 'Approve service plan' }).click()
  await expect(admin.getByRole('heading', { name: /Plan #\d+ · APPROVED/ })).toBeVisible()
  await openJob(technician)
  const evidence = ['Signed service agreement']
  if (replacement) evidence.push('Old device serial evidence', 'New device serial evidence')
  for (const label of evidence) {
    const group = technician.getByRole('group', { name: label })
    await group.getByLabel('Add evidence images').setInputFiles({ name: 'evidence.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') })
    await expect(group.getByAltText('Evidence image 1')).toBeVisible()
  }
  await technician.getByRole('button', { name: 'Record service plan execution' }).click()
  const report = technician.getByRole('region', { name: 'Technician service report' })
  await report.getByLabel('Cause', { exact: true }).fill(reason)
  await report.getByLabel('Work performed').fill(work)
  await report.getByLabel('Components used').fill('None')
  await report.getByLabel('Test results').fill('Stable power and connection throughout test')
  await report.getByLabel('Notes', { exact: true }).fill('Handed back to owner for operational check')
  for (const name of ['Connectivity', 'Operation']) await report.getByRole('combobox', { name }).selectOption('true')
  const handover = report.getByRole('group', { name: 'Signed service handover' })
  await handover.getByLabel('Add evidence images').setInputFiles({ name: 'signed.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') })
  await expect(handover.getByAltText('Evidence image 1')).toBeVisible()
  await report.getByRole('button', { name: 'Submit service report' }).click()
  const revision = 'View report revision ' + cycle
  await expect(technician.getByRole('button', { name: revision })).toBeVisible()
  await openJob(owner)
  await owner.getByRole('button', { name: revision }).click()
  await owner.getByLabel('Decision note').fill('Dock is working again')
  await owner.getByRole('button', { name: 'Confirm operation' }).click()
  await expect(owner.getByText('Service decision recorded.')).toBeVisible()
  await openJob(admin)
  await admin.getByRole('button', { name: revision }).click()
  await admin.getByLabel('Decision note').fill('Verified successful tests and owner confirmation')
  await admin.getByRole('button', { name: 'Approve service result' }).click()
  if (replacement) await expect(admin.getByText('Device replacement recorded successfully.', { exact: true })).toBeVisible()
  await expect(admin.getByRole('region', { name: 'Service job #' + jobId, exact: true }).getByText('Closed', { exact: true })).toBeVisible()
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
  await owner.goto('/app/device-incidents')
  const contractPicker = owner.getByRole('combobox', { name: 'Rental contract' })
  await contractPicker.selectOption(String(contract.id))
  await screenshot(owner, '01-contract', contractPicker)
  const devicePicker = owner.getByRole('combobox', { name: 'Assigned device' })
  await expect(devicePicker.getByRole('option')).toHaveCount(devices.length + 1)
  await devicePicker.selectOption(String(device.id))
  await screenshot(owner, '02-device', devicePicker)
  await owner.getByLabel('Incident description').fill('Mất kết nối UAV tại điểm kiểm tra nguồn điện.')
  await owner.getByRole('button', { name: 'Report incident' }).click()
  const submitted = owner.getByRole('heading', { name: /Device incident #\d+/ })
  const incidentId = Number((await submitted.innerText()).match(/#(\d+)/)[1])
  await screenshot(owner, '03-submitted', submitted)
  const admin = await staff(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  const technician = await staff(technicianEmail, technicianPassword)
  try {
    await admin.page.goto('/app/device-incidents')
    await admin.page.getByRole('button', { name: 'Open incident #' + incidentId, exact: true }).click()
    const detail = admin.page.getByRole('region', { name: 'Device incident #' + incidentId, exact: true })
    await expect(detail.getByText(/Hợp đồng #/)).toContainText(device.serial)
    await screenshot(admin.page, '04-admin', detail.getByRole('heading'))
    await admin.page.getByLabel('Technician').selectOption(String(technician.user.id))
    const clock = Number(await readFile(process.env.E2E_PAID_CLOCK_FILE, 'utf8'))
    const appointment = new Date(clock + 86400000)
    await admin.page.getByLabel('Appointment').fill(vietnamDateTimeInput(appointment.toISOString()))
    await admin.page.getByLabel('Assignment note').fill('Kiểm tra nguồn UAV tại Farm và sửa đầu nối.')
    await admin.page.getByRole('button', { name: 'Create service job' }).click()
    const receipt = admin.page.getByText(/Service job #\d+ created/)
    const jobId = Number((await receipt.innerText()).match(/#(\d+)/)[1])
    await technician.page.goto('/app/service-jobs?jobId=' + jobId)
    const assigned = technician.page.getByRole('region', { name: 'Service job #' + jobId, exact: true })
    await expect(assigned.getByText(/Hợp đồng #/)).toContainText(device.serial)
    await screenshot(technician.page, '05-technician', assigned.getByRole('heading', { name: 'Service job #' + jobId }))
    await owner.goto('/app/dashboard')
    await admin.page.goto('/app/dashboard')
    await technician.page.goto('/app/dashboard')
    await writeFile(process.env.E2E_PAID_CLOCK_FILE, String(appointment.getTime()))
    await completeService(owner, admin.page, technician.page, jobId, 1, 'Loose power connector', 'Reseat and check the power connector')
    await owner.goto('/app/device-incidents')
    await owner.getByRole('button', { name: 'Open incident #' + incidentId, exact: true }).click()
    await expect(owner.getByRole('region', { name: 'Device incident #' + incidentId, exact: true }).getByText('Resolved', { exact: true })).toBeVisible()
  } finally {
    await Promise.all([admin.ctx.close(), technician.ctx.close()])
  }
}
