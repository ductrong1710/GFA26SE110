import { expect, test } from '@playwright/test'

for (const width of [390, 1440]) {
  test('technician requests quantity before entering serials at ' + width, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 8, fullName: 'KTV thử nghiệm', roles: ['Technician'] }
    const job = { id: 41, status: 'ACCEPTED', technicianId: user.id, history: [], lines: [],
      acceptanceDeadlineAt: '2031-01-01T08:00:00Z', scheduledAt: '2031-01-01T10:00:00Z', scheduledEndAt: '2031-01-01T12:00:00Z' }
    const view = { jobId: job.id, jobStatus: job.status, jobRevision: 2, history: [], requiresQuantityApproval: true, canRequestQuantities: true,
      requirements: [{ lineId: 1, zoneId: null, zoneName: 'Dùng chung cấp nông trại', name: 'UAV Gateway', sku: 'GW-01',
        quantity: 1, typeId: 5, equipmentScope: 'FARM' }], types: [{ id: 5, name: 'UAV Gateway', sku: 'GW-01', available: 1 }] }
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const url = new URL(route.request().url())
      let data = url.pathname === '/api/auth/me' ? user : url.pathname.endsWith('/stock-preparation') ? view
        : url.pathname === '/api/installation-jobs/41' ? job : []
      if (url.pathname.endsWith('/quantities')) {
        expect(route.request().postDataJSON()).toEqual({ expectedRevision: 2,
          spares: [{ typeId: 5, quantity: 1 }] })
        data = { ...view, jobRevision: 3, report: { id: 11, status: 'QuantityPending', entries: [],
          spareQuantities: [{ typeId: 5, quantity: 1, reason: 'Thiết bị dự phòng' }] } }
      }
      return route.fulfill({ json: { success: true, data, pagination: url.searchParams.has('page')
        ? { page: 1, totalPages: 1, totalItems: 0, pageSize: 20 } : undefined } })
    })
    await page.goto('/app/installation-jobs/41')
    await expect(page.getByRole('heading', { name: 'Dùng chung toàn Farm' })).toBeVisible()
    await expect(page.getByText('UAV Gateway', { exact: true })).toBeVisible()
    await expect(page.getByRole('combobox', { name: 'Số sê-ri 1 · UAV Gateway', exact: true })).toHaveCount(0)
    await page.getByRole('tab', { name: 'Thiết bị dự phòng' }).click()
    await page.getByRole('button', { name: 'Tăng số lượng UAV Gateway' }).click()
    await page.getByRole('tab', { name: 'Tổng hợp yêu cầu' }).click()
    await page.getByRole('button', { name: 'Gửi yêu cầu Admin duyệt' }).click()
    await expect(page.getByText('Chờ Admin phê duyệt', { exact: true })).toBeVisible()
  })

  test('shows separate quantity and serial approval for shared equipment at ' + width, async ({ page }, testInfo) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 1, fullName: 'Admin thử nghiệm', roles: ['FarmAdministrator'] }
    const requirements = [
      { lineId: 1, zoneId: null, zoneName: 'Dùng chung cấp nông trại', name: 'UAV Gateway', sku: 'GW-01', quantity: 1, typeId: 5, equipmentScope: 'FARM' },
      { lineId: 2, zoneId: 10, zoneName: 'Khu vực Bắc', name: 'Cảm biến', sku: 'S-01', quantity: 1, typeId: 6, equipmentScope: 'ZONE' },
    ]
    let approved = false
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const url = new URL(route.request().url())
      if (url.pathname.endsWith('/review')) {
        expect(route.request().postDataJSON()).toMatchObject({ expectedVersion: 1, approve: true })
        approved = true
        return route.fulfill({ status: 204 })
      }
      const serialStage = url.pathname.endsWith('/12')
      const report = { id: serialStage ? 12 : 11, version: 1, status: serialStage ? 'Pending' : approved ? 'QuantityApproved' : 'QuantityPending',
        entries: serialStage ? [{ proposalLineId: 1, typeId: 5, serials: ['GW-01-001'] }] : [],
        spareQuantities: [{ typeId: 5, quantity: 1, reason: 'Dự phòng vận chuyển' }], submittedAt: '2026-12-04T08:00:00Z' }
      const data = url.pathname === '/api/auth/me' ? user : url.pathname.includes('/stock-requests/')
        ? { jobId: 41, farmName: 'Vườn Thanh Bình', technicianName: 'KTV thử nghiệm', requirements,
          types: [{ id: 5, name: 'UAV Gateway', sku: 'GW-01', available: 2 }], report, history: [report] } : []
      return route.fulfill({ json: { success: true, data, pagination: url.searchParams.has('page')
        ? { page: 1, totalPages: 1, totalItems: 0, pageSize: 20 } : undefined } })
    })
    await page.goto('/app/inventory/stock-requests/11')
    await expect(page.getByRole('heading', { name: 'Duyệt yêu cầu cấp phát thiết bị' })).toBeVisible()
    await expect(page.getByRole('row').filter({ hasText: 'UAV Gateway' })).toContainText('1')
    await page.getByRole('button', { name: 'Duyệt số lượng', exact: true }).click()
    await page.getByRole('button', { name: 'Xác nhận duyệt' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã duyệt số lượng' })).toBeVisible()
    await page.goto('/app/inventory/stock-requests/12')
    await expect(page.getByText('GW-01-001', { exact: true })).toBeVisible()
    const issue = page.getByRole('button', { name: 'Duyệt xuất kho', exact: true })
    await expect(issue).toBeVisible()
    await issue.scrollIntoViewIfNeeded()
    await page.screenshot({ path: testInfo.outputPath('farm-stock-' + width + '.png') })
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}
