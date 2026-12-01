import { expect } from '@playwright/test'

export async function completeService(owner, admin, technician, jobId, cycle, reason, work, replacement) {
  async function openJob(page) {
    await page.getByRole('link', { name: "Bảo trì và sửa chữa", exact: true }).click()
    await page.getByRole('button', { name: "Mở công việc dịch vụ #" + jobId, exact: true }).click()
  }
  await openJob(technician)
  await technician.getByRole('button', { name: "Bắt đầu công việc dịch vụ" }).click()
  await technician.getByLabel("Ghi chú phương án dịch vụ").fill(work)
  if (replacement) await technician.getByLabel("Thiết bị thay thế").selectOption(replacement.code)
  await technician.getByRole('button', { name: "Gửi phương án dịch vụ" }).click()
  await expect(technician.getByRole('heading', { name: /Phương án #\d+ · Phiên bản \d+ · Đã đề xuất/ })).toBeVisible()
  await openJob(admin)
  await admin.getByLabel("Ghi chú duyệt phương án").fill('Service method checked')
  await admin.getByRole('button', { name: "Duyệt phương án dịch vụ" }).click()
  await expect(admin.getByRole('heading', { name: /Phương án #\d+ · Phiên bản \d+ · Đã duyệt/ })).toBeVisible()
  await openJob(technician)
  const evidence = ["Thỏa thuận dịch vụ đã ký"]
  if (replacement) evidence.push("Ảnh số sê-ri thiết bị cũ", "Ảnh số sê-ri thiết bị mới")
  for (const label of evidence) {
    const group = technician.getByRole('group', { name: label })
    await group.getByLabel("Thêm ảnh bằng chứng").setInputFiles({ name: 'evidence.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') })
    await expect(group.getByAltText("Ảnh bằng chứng 1")).toBeVisible()
  }
  await technician.getByRole('button', { name: "Ghi nhận thực hiện phương án" }).click()
  const report = technician.getByRole('region', { name: "Báo cáo dịch vụ của kỹ thuật viên" })
  await report.getByLabel("Nguyên nhân", { exact: true }).fill(reason)
  await report.getByLabel("Công việc đã thực hiện").fill(work)
  await report.getByLabel("Linh kiện đã sử dụng").fill('None')
  await report.getByLabel("Kết quả kiểm tra").fill('Stable power and connection throughout test')
  await report.getByLabel("Ghi chú", { exact: true }).fill('Handed back to owner for operational check')
  for (const name of ["Kết nối", "Vận hành"]) await report.getByRole('combobox', { name }).selectOption('true')
  const handover = report.getByRole('group', { name: "Biên bản bàn giao dịch vụ đã ký" })
  await handover.getByLabel("Thêm ảnh bằng chứng").setInputFiles({ name: 'signed.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') })
  await expect(handover.getByAltText("Ảnh bằng chứng 1")).toBeVisible()
  await report.getByRole('button', { name: "Gửi báo cáo dịch vụ" }).click()
  const revision = "Xem phiên bản báo cáo " + cycle
  await expect(technician.getByRole('button', { name: revision })).toBeVisible()
  await openJob(owner)
  await owner.getByRole('button', { name: revision }).click()
  await owner.getByLabel("Ghi chú quyết định").fill('Dock is working again')
  await owner.getByRole('button', { name: "Xác nhận nghiệm thu" }).click()
  await expect(owner.getByText("Đã ghi nhận quyết định dịch vụ.")).toBeVisible()
  await openJob(admin)
  await admin.getByRole('button', { name: revision }).click()
  await admin.getByLabel("Ghi chú quyết định").fill('Verified successful tests and owner confirmation')
  await admin.getByRole('button', { name: "Phê duyệt kết quả dịch vụ" }).click()
  if (replacement) await expect(admin.getByText('Device replacement recorded successfully.', { exact: true })).toBeVisible()
  await expect(admin.getByRole('region', { name: "Công việc dịch vụ #" + jobId, exact: true }).getByText("Đã đóng", { exact: true })).toBeVisible()
}
