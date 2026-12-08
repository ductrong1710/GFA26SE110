import { expect, test } from '@playwright/test'

test('service review shows saved charges, required evidence and decisions by report version', async ({ page }, testInfo) => {
  let role = 'Technician'
  const user = () => ({ id: 3, fullName: 'Tài khoản kiểm thử', roles: [role] })
  const job = { id: 8, technicianId: 3, farmId: 1, deviceCode: 'GW-08', type: 'REPAIR', status: 'IN_PROGRESS', revision: 4,
    installedDevice: { name: 'Bộ thu', sku: 'GW', serial: 'GW-08', farmName: 'Vườn An', rentalContractId: 4 }, history: [], replacements: [], images: [] }
  const plan = { id: 12, status: 'REJECTED', totalVnd: 100000, priceLinesJson: JSON.stringify([
    { Name: 'Cáp nguồn', Quantity: 2, UnitPriceVnd: 50000, Warranty: false, Reason: 'Thay cáp hỏng', TotalVnd: 100000 },
    { Name: 'Đầu nối', Quantity: 1, UnitPriceVnd: 80000, Warranty: true, Reason: 'Trong kỳ bảo hành', TotalVnd: 0 },
  ]) }
  const report = { id: 15, revision: 2, cause: 'Cáp nguồn hỏng', work: 'Thay cáp và đầu nối', components: 'Cáp nguồn, đầu nối',
    testResults: 'Đã nhận tín hiệu nhưng động cơ chưa chạy', notes: 'Cần kiểm tra lại động cơ', connectivityPassed: true, operationPassed: false, approved: null }
  const returned = { ...report, id: 14, revision: 1, approved: false, reviewedAt: '2026-12-07T04:00:00Z', reviewNote: 'Kiểm tra lại động cơ' }
  await page.addInitScript(initial => localStorage.setItem('smartfarm.api.session', JSON.stringify({
    user: JSON.parse(sessionStorage.getItem('review-user')) ?? initial, accessToken: 'fixture', refreshToken: 'fixture',
  })), user())
  await page.route(url => url.pathname.startsWith('/api/'), route => {
    const path = new URL(route.request().url()).pathname
    const responses = { '/api/auth/me': user(), '/api/service-jobs/8': job,
      '/api/public-components': [{ id: 1, title: 'Cáp nguồn', replacementPriceVnd: 90000 }],
      '/api/operations/service-jobs/8/plans': [plan], '/api/service-jobs/8/reports': [report, returned],
      '/api/service-jobs/8/reports/15': report, '/api/service-jobs/8/reports/14': returned }
    return route.fulfill({ json: { success: true, data: responses[path] ?? [],
      pagination: path.endsWith('/reports') ? { page: 1, pageSize: 20, totalPages: 1, totalItems: 2 } : undefined } })
  })
  await page.goto('/app/service-jobs/8')
  await expect(page.getByText('Tổng dự kiến: 0 VNĐ')).toBeVisible()
  await page.getByRole('button', { name: 'Thêm linh kiện có giá' }).click()
  await page.getByLabel('Giá niêm yết dự kiến').selectOption('1')
  await expect(page.getByText('Tổng dự kiến: 90.000 VNĐ')).toBeVisible()
  await page.getByLabel('Thuộc phạm vi bảo hành').check()
  await expect(page.getByText('Tổng dự kiến: 0 VNĐ')).toBeVisible()
  await expect(page.getByText('Tổng phương án đã lưu: 100.000 VNĐ')).toBeVisible()
  plan.status = 'APPROVED'
  await page.reload()
  const execute = page.getByRole('button', { name: 'Ghi nhận thực hiện phương án' })
  await expect(execute).toBeDisabled()
  await expect(page.getByText('Lý do: Trong kỳ bảo hành · Thành tiền 0 VNĐ')).toBeVisible()
  await expect(page.getByText('Tổng phương án đã lưu: 100.000 VNĐ')).toBeVisible()
  await page.getByRole('group', { name: 'Thỏa thuận dịch vụ đã ký' }).getByLabel('Thêm ảnh minh chứng')
    .setInputFiles({ name: 'signed.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') })
  await expect(execute).toBeEnabled()

  role = 'FarmAdministrator'
  job.status = 'REPORT_SUBMITTED'
  plan.status = 'EXECUTED'
  await page.evaluate(value => sessionStorage.setItem('review-user', JSON.stringify(value)), user())
  await page.reload()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 900 })
    await page.getByRole('button', { name: 'Xem phiên bản báo cáo 2' }).click()
    const detail = page.getByRole('region', { name: 'Chi tiết báo cáo dịch vụ' })
    await expect(detail.getByText('Kiểm tra vận hành chưa đạt.')).toBeVisible()
    await expect(detail.getByText('Thiếu biên bản bàn giao đã ký.')).toBeVisible()
    await expect(detail.getByText('Chờ chủ nông trại xác nhận phiên bản này.')).toBeVisible()
    await expect(detail.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })).toBeDisabled()
    await expect(detail.getByRole('button', { name: 'Yêu cầu làm lại dịch vụ' })).toBeEnabled()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await detail.screenshot({ path: testInfo.outputPath('report-review-' + width + '.png'), animations: 'disabled' })
    await page.getByRole('button', { name: 'Xem phiên bản báo cáo 1' }).click()
    await expect(detail.getByText('Bản lịch sử')).toBeVisible()
    await expect(detail.getByText(/Đã trả lại.*Kiểm tra lại động cơ/)).toBeVisible()
    await expect(detail.getByRole('button', { name: 'Yêu cầu làm lại dịch vụ' })).toHaveCount(0)
  }
})
