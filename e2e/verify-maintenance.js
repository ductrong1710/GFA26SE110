import { completeService } from './complete-service'
import { expect } from '@playwright/test'
import { vietnamDateTimeInput } from '../src/utils/display.js'

export async function verifyMaintenance(owner, admin, technician, contractId, uav, technicianId) {
  await admin.goto('/app/maintenance-schedules')
  await admin.getByRole('button', { name: 'Lịch mới' }).click()
  await admin.getByLabel('Phạm vi lịch').selectOption('DEVICE')
  await admin.getByLabel('Hợp đồng thuê').selectOption(String(contractId))
  await admin.getByRole('combobox', { name: /(?:Thiết bị thuê)/ }).selectOption({ label: uav.code + ' · ' + uav.name })
  await admin.getByLabel('Chính sách dịch vụ').fill('Inspect the orchard UAV dock every month.')
  await admin.getByRole('combobox', { name: /(?:Kỹ thuật viên)/ }).selectOption(String(technicianId))
  await admin.getByLabel('Lần bảo trì tiếp theo').fill(vietnamDateTimeInput(new Date(Date.now() + 80000)))
  await admin.getByRole('button', { name: 'Tạo lịch' }).click()
  const schedule = await admin.getByRole('heading', { name: /^Lịch #\d+$/ }).innerText()
  const openSchedule = 'Open schedule ' + schedule.match(/#\d+/)[0]
  const history = admin.getByRole('table', { name: 'Lịch sử công việc bảo trì' })
  await expect(async () => {
    await admin.reload()
    await admin.getByRole('button', { name: openSchedule }).click()
    await expect(history.getByText(uav.code, { exact: true })).toBeVisible({ timeout: 1000 })
  }).toPass({ timeout: 110000, intervals: [2000, 5000] })
  const jobId = await history.getByRole('link').innerText()
  await technician.goto('/app/service-jobs')
  await technician.getByRole('button', { name: 'Mở công việc dịch vụ #' + jobId, exact: true }).click()
  const job = technician.getByRole('region', { name: 'Công việc dịch vụ #' + jobId, exact: true })
  await expect(job.getByText('Bảo trì · ' + uav.code + ' · Nông trại #', { exact: false })).toBeVisible()
  await expect(job.getByRole('button', { name: 'Bắt đầu công việc dịch vụ' })).toBeVisible()
  await completeService(owner, admin, technician, jobId, 1, 'Scheduled dock inspection', 'Inspect dock terminals and verify connectivity')
  await admin.goto('/app/maintenance-schedules')
  await admin.getByRole('button', { name: openSchedule }).click()
  await expect(history.getByRole('row').filter({ hasText: uav.code }).getByRole('cell', { name: 'CLOSED', exact: true })).toBeVisible()
}
