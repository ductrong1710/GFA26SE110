import { expect } from '@playwright/test'

export async function verifyAssignedJob(page, job, testInfo) {
  await page.goto('/app/dashboard')
  await page.getByRole('link', { name: 'Công việc dịch vụ', exact: true }).click()
  const link = page.getByRole('link', { name: 'Mở công việc dịch vụ #' + job.id, exact: true })
  await link.click()
  expect(new URL(page.url()).pathname).toBe('/app/service-jobs/' + job.id)
  await page.reload()
  const detail = page.getByRole('region', { name: 'Công việc dịch vụ #' + job.id, exact: true })
  await expect(detail.getByText(job.description, { exact: true })).toBeVisible()
  await expect(detail.getByText('Thiết bị hiện tại: ' + job.deviceCode, { exact: true })).toBeVisible()
  await expect(detail.getByText(new RegExp('Nông trại #' + job.farmId + '$'))).toBeVisible()
  if (job.installedDevice) await expect(detail.getByText(job.installedDevice.serial, { exact: false }).filter({ hasText: 'Hợp đồng #' })).toBeVisible()
  const accept = detail.getByRole('button', { name: 'Nhận công việc', exact: true })
  if (job.status === 'PENDING_ACCEPTANCE') await accept.click()
  else {
    expect(job.status).toBe('ASSIGNED')
    await expect(accept).toHaveCount(0)
  }
  await expect(detail.getByRole('button', { name: 'Bắt đầu công việc dịch vụ' })).toBeEnabled()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: testInfo.outputPath('technician-job-' + job.id + '-' + page.viewportSize().width + '.png') })
  await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Danh sách công việc dịch vụ' }).click()
  await expect(link).toBeVisible()
  console.log(`Verified technician #${job.technicianId} opened job #${job.id} for farm #${job.farmId} at ${page.viewportSize().width}px.`)
}

export async function verifyMaintenanceIntake({ browser, page, baseURL, origin, query, signIn, testInfo }) {
  const fixture = JSON.parse(process.env.E2E_INCIDENT_CONTEXT)
  const maintenance = JSON.parse(process.env.E2E_INCIDENT_MAINTENANCE)
  const { paperId, zoneId, jobId, technicianEmail, technicianId } = maintenance
  await signIn(page.context(), process.env.SEED_ADMIN_EMAIL, origin, baseURL)
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/app/maintenance-schedules')
  await page.getByRole('button', { name: 'Mở lịch #' + paperId, exact: true }).click()
  const history = page.getByRole('table', { name: 'Lịch sử công việc bảo trì' })
  const entry = history.getByRole('link', { name: String(jobId), exact: true })
  await expect(page.getByText('Khi đến hạn, lịch thiết bị thuê tạo công việc cho kỹ thuật viên đã chọn. Lịch khu vực của hợp đồng điện tử gửi thông báo cho quản trị viên và chủ hợp đồng trước hạn 7 ngày.', { exact: true })).toBeVisible()
  await expect(history.getByText('fixture-gateway', { exact: true })).toBeVisible()
  await expect(history.getByText('Đã phân công', { exact: true })).toBeVisible()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 900 })
    await expect(entry).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.screenshot({ path: testInfo.outputPath('maintenance-history-' + width + '.png'), animations: 'disabled' })
  }
  await entry.click()
  await page.reload()
  await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Lịch bảo trì #' + paperId }).click()
  await expect(entry).toBeVisible()
  expect(query(`select count(*) from maintenance_occurrences where schedule_id = ${paperId} and job_id = ${jobId}`)).toBe('1')
  expect(query(`select count(*) from maintenance_occurrences where schedule_id = ${zoneId} and job_id is null`)).toBe('1')
  const owner = await browser.newContext({ baseURL, viewport: { width: 390, height: 900 } })
  const technician = await browser.newContext({ baseURL, viewport: { width: 768, height: 900 } })
  try {
    const session = await signIn(owner, fixture.ownerEmail, origin, baseURL)
    await signIn(technician, technicianEmail, origin, baseURL)
    const tech = await technician.newPage()
    await verifyAssignedJob(tech, { id: jobId, status: 'ASSIGNED', technicianId, farmId: fixture.farmId, deviceCode: 'fixture-gateway', description: 'Bảo trì định kỳ' }, testInfo)
    const paperNotices = query(`select user_id, channel from notifications where subject = 'Đến hạn bảo trì' and message like '%Công việc #${jobId}:%' order by user_id, channel`)
    const expectedUsers = [session.user.id, technicianId].sort((a, b) => a - b)
    expect(paperNotices.split(/\r?\n/)).toEqual(expectedUsers.flatMap(id => [id + '|EMAIL', id + '|WEB']))
    const notice = 'Nhắc lịch bảo dưỡng thiết bị'
    const ownerTab = await owner.newPage()
    for (const tab of [page, ownerTab]) {
      await tab.goto('/app/notifications')
      await tab.getByLabel('Tìm kiếm thông báo').fill(notice)
      await expect(tab.getByText(/Khu vực Zone B dự kiến bảo dưỡng ngày/)).toBeVisible()
    }
    const recipients = query(`select user_id, channel from notifications where subject = '${notice}' order by user_id`)
    expect(recipients.split(/\r?\n/)).toEqual([fixture.adminId, fixture.secondAdminId, session.user.id].sort((a, b) => a - b).map(id => id + '|WEB'))
    await ownerTab.screenshot({ path: testInfo.outputPath('owner-zone-reminder-390.png') })
    console.log(`Verified paper schedule #${paperId}, job #${jobId}, and Zone reminder schedule #${zoneId}.`)
  } finally {
    await Promise.all([owner.close(), technician.close()])
  }
}
