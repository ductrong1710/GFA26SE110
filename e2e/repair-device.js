import { completeService } from './complete-service'
import { expect } from '@playwright/test'

export async function repairDevice(owner, admin, technician, contractId, uav, technicianId, spare) {
  await owner.getByRole('combobox', { name: "Hợp đồng thuê" }).selectOption(String(contractId))
  await owner.getByRole('combobox', { name: "Thiết bị được giao" }).selectOption({ label: uav.code + ' · ' + uav.name + ' · Orchard dock' })
  await owner.getByLabel("Mô tả sự cố").fill('Dock connector intermittently loses power.')
  await owner.getByRole('button', { name: "Gửi báo cáo sự cố" }).click()
  const heading = await owner.getByRole('heading', { name: /Sự cố thiết bị #\d+/ }).innerText()
  const incidentId = Number(heading.match(/#(\d+)/)[1])
  const incidentButton = "Mở sự cố #" + incidentId
  await admin.getByRole('link', { name: "Sự cố thiết bị", exact: true }).click()
  await admin.getByRole('button', { name: incidentButton, exact: true }).click()
  await admin.getByRole('combobox', { name: "Loại dịch vụ" }).selectOption('REPAIR')
  await admin.getByRole('combobox', { name: "Kỹ thuật viên" }).selectOption(String(technicianId))
  const day = new Date(Date.now() + 2 * 86400000).toISOString().slice(0, 10)
  await admin.getByLabel("Lịch hẹn").fill(day + 'T10:00')
  await admin.getByLabel("Ghi chú phân công").fill('Inspect dock power connector.')
  await admin.getByRole('button', { name: "Tạo công việc dịch vụ" }).click()
  const receipt = await admin.getByText(/Công việc dịch vụ #\d+ created/).innerText()
  const jobId = Number(receipt.match(/#(\d+)/)[1])
  await admin.getByRole('button', { name: incidentButton, exact: true }).click()
  await expect(admin.getByRole('link', { name: "Xem công việc dịch vụ #" + jobId })).toBeVisible()
  await expect(admin.getByRole('button', { name: "Tạo công việc dịch vụ" })).toHaveCount(0)
  for (const cycle of [1, 2]) {
    if (cycle === 2) {
      await admin.getByLabel("Lịch hẹn").fill(day + 'T14:00')
      await admin.getByLabel("Ghi chú phân công").fill('Owner reported the connector fault again')
      await admin.getByRole('button', { name: "Mở lại công việc dịch vụ", exact: true }).click()
      await expect(admin.getByRole('region', { name: "Công việc dịch vụ #" + jobId, exact: true }).getByText("Đã mở lại", { exact: true })).toBeVisible()
      await owner.reload()
      await owner.getByRole('button', { name: incidentButton, exact: true }).click()
      await expect(owner.getByRole('region', { name: heading, exact: true }).getByText("Đang mở", { exact: true })).toBeVisible()
    }
    const replacement = cycle === 2 ? spare : null
    const work = replacement ? 'Replace the UAV after a recurring dock fault' : 'Reseat the dock terminal and secure the cable'
    await completeService(owner, admin, technician, jobId, cycle, 'Loose terminal at dock', work, replacement)
    if (replacement) await expect(admin.getByRole('region', { name: "Lịch sử thay thiết bị" }).getByText(uav.code + ' → ' + spare.code)).toBeVisible()
    await owner.getByRole('link', { name: "Sự cố thiết bị", exact: true }).click()
    await owner.getByRole('button', { name: incidentButton, exact: true }).click()
    await expect(owner.getByRole('region', { name: heading, exact: true }).getByText('Resolved', { exact: true })).toBeVisible()
  }
  await admin.goto('/app/dashboard')
  for (const [group, label] of [["Kết quả nhiệm vụ", "Không đạt"], ["Kết quả nhiệm vụ", "Hoàn tất"], ["Tiến độ công việc", 'Repair closed'], ["Lịch sử cảnh báo", "Đã mở"]]) {
    await expect(admin.getByRole('region', { name: group }).getByRole('meter', { name: new RegExp(' · ' + label + '$') }).last()).toBeVisible()
  }
}
