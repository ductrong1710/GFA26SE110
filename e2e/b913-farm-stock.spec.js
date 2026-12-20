import { expect, test } from '@playwright/test'

for (const width of [390, 768, 1440]) {
  test('technician requests quantity before entering serials at ' + width, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 8, fullName: 'KTV thử nghiệm', roles: ['Technician'] }
    const job = { id: 41, status: 'ACCEPTED', technicianId: user.id, history: [], lines: [],
      acceptanceDeadlineAt: '2031-01-01T08:00:00Z', scheduledAt: '2031-01-01T10:00:00Z', scheduledEndAt: '2031-01-01T12:00:00Z' }
    const view = { jobId: job.id, jobStatus: job.status, jobRevision: 2, history: [], requiresQuantityApproval: true, canRequestQuantities: true, canUseConfirmedHold: true,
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
          spares: [{ typeId: 5, quantity: 1, reason: 'Thiết bị dự phòng' }] })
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
    await page.getByLabel('Lý do dự phòng · UAV Gateway').fill('Thiết bị dự phòng')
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
        expect(route.request().postDataJSON()).toMatchObject({ expectedVersion: 1, expectedJobRevision: 7, approve: true })
        approved = true
        return route.fulfill({ status: 204 })
      }
      const serialStage = url.pathname.endsWith('/12')
      const report = { id: serialStage ? 12 : 11, version: 1, status: serialStage ? 'Pending' : approved ? 'QuantityApproved' : 'QuantityPending',
        entries: serialStage ? [{ proposalLineId: 1, typeId: 5, serials: ['GW-01-001'] }] : [],
        spareQuantities: [{ typeId: 5, quantity: 1, reason: 'Dự phòng vận chuyển' }], submittedAt: '2026-12-04T08:00:00Z' }
      const data = url.pathname === '/api/auth/me' ? user : url.pathname.includes('/stock-requests/')
        ? { jobId: 41, jobRevision: 7, farmName: 'Vườn Thanh Bình', technicianName: 'KTV thử nghiệm', requirements,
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
    await issue.click()
    await expect(page.getByRole('dialog')).toContainText('KTV thử nghiệm')
    await page.getByRole('dialog').getByRole('button', { name: 'Đóng', exact: true }).click()
    await page.screenshot({ path: testInfo.outputPath('farm-stock-' + width + '.png') })
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}

for (const width of [390, 768, 1440]) {
  test('scan, validate and review handover at ' + width, async ({ page }, info) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 8, fullName: 'KTV thử nghiệm', roles: ['Technician'] }
    const job = { id: 41, status: 'ACCEPTED', technicianId: 8, history: [], lines: [],
      acceptanceDeadlineAt: '2031-01-01T08:00:00Z', scheduledAt: '2031-01-01T10:00:00Z', scheduledEndAt: '2031-01-01T12:00:00Z' }
    let view = { jobId: 41, farmName: 'Vườn Bắc', jobStatus: 'ACCEPTED', jobRevision: 8,
      history: [], requiresQuantityApproval: true, canRequestQuantities: true, canUseConfirmedHold: true,
      requirements: [{ lineId: 9, typeId: 5, quantity: 2, zoneName: 'Zone A', zoneId: 6, name: 'Cảm biến' }],
      types: [{ id: 5, name: 'Cảm biến', sku: 'S-01', available: 0 }] }
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    let submission
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const req = route.request()
      const path = new URL(req.url()).pathname
      let data = path === '/api/auth/me' ? user : path.endsWith('/stock-preparation') ? view
        : path === '/api/installation-jobs/41' ? job : []
      if (path.endsWith('/quantities')) {
        expect(req.postDataJSON()).toEqual({ expectedRevision: 8, spares: [], useConfirmedHold: true })
        view = { ...view, jobRevision: 9, canRequestQuantities: false, canUseConfirmedHold: false,
          authorizedHoldId: 16, canReceiveEquipment: true,
          report: { id: 4, status: 'QuantityApproved', entries: [], spareQuantities: [] } }
        data = view
      }
      if (path.endsWith('/check-serial')) {
        const body = req.postDataJSON()
        expect(body).toMatchObject({ typeId: 5, proposalLineId: 9 })
        data = { valid: ['S1', 'S2'].includes(body.serial), message: 'Sai thiết bị' }
      }
      if (path.endsWith('/submit')) {
        submission = req.postDataJSON()
        data = { ...view, jobStatus: 'STOCK_REVIEW', report: { ...view.report, status: 'Pending', entries: submission.entries } }
      }
      await route.fulfill({ json: { success: true, data } })
    })
    await page.goto('/app/installation-jobs/41')
    await page.getByRole('tab', { name: 'Tổng hợp yêu cầu' }).click()
    await page.getByRole('button', { name: 'Nhận thiết bị theo phương án' }).click()
    await expect(page.getByText(/Tự cấp theo lượt giữ #16/)).toBeVisible()
    await page.getByRole('button', { name: 'Chọn thiết bị', exact: true }).click()
    const scan = page.getByLabel('Quét mã thiết bị')
    async function enter(code) { await scan.fill(code); await scan.press('Enter') }
    await enter('BAD')
    await expect(page.getByText('Sai thiết bị')).toBeVisible()
    await enter('S1')
    await expect(scan).toHaveValue('')
    await enter('S1')
    await expect(page.getByText('Serial đã được chọn.')).toBeVisible()
    await enter('S2')
    await expect(scan).toHaveValue('')
    await page.getByRole('button', { name: 'Xác nhận lựa chọn' }).click()
    await expect(page.getByText('S1 · Zone A')).toBeVisible()
    await page.screenshot({ path: info.outputPath('pickup-' + width + '.png'), fullPage: true })
    await page.getByRole('button', { name: 'Gửi báo cáo nhận thiết bị cho Admin' }).click()
    await expect(page.getByRole('dialog')).toContainText('S1, S2')
    await page.getByRole('button', { name: 'Xác nhận gửi' }).click()
    await expect.poll(() => submission).toMatchObject({ expectedRevision: 9,
      entries: [{ typeId: 5, proposalLineId: 9, serials: ['S1', 'S2'] }] })
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}

for (const width of [390, 768, 1440]) {
  test('warehouse opens only the selected source at ' + width, async ({ page }, info) => {
    await page.setViewportSize({ width, height: 900 })
    const user = { id: 1, fullName: 'Admin thử nghiệm', roles: ['FarmAdministrator'] }
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    const calls = []
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const path = new URL(route.request().url()).pathname
      calls.push(path)
      const data = path === '/api/auth/me' ? user
        : path === '/api/service-jobs' ? [{ id: 22, deviceCode: 'MF03-DHT', status: 'IN_PROGRESS' }]
        : path === '/api/rental-supplements' ? [{ id: 23, customer: 'Test', zone: { farm: 'Vườn A', zone: 'Zone B' }, status: 'Submitted' }]
        : path === '/api/rental-retrievals' ? { trips: [{ id: 24, farm: 'Vườn B', status: 'Incomplete' }] } : []
      await route.fulfill({ json: { success: true, data,
        pagination: Array.isArray(data) ? { page: 1, totalPages: 1, totalItems: data.length, pageSize: 10 } : undefined } })
    })
    await page.goto('/app/inventory/stock-requests?source=service-jobs')
    await expect(page.getByRole('link', { name: 'Phiếu vật tư', exact: true })).toHaveAttribute('href', '/app/service-jobs/22?materials=list')
    expect(calls).not.toContain('/api/admin/inventory/stock-requests')
    const sources = page.getByRole('navigation', { name: 'Đối soát kho theo nghiệp vụ' })
    await sources.getByText('Thuê bổ sung').click()
    await expect(page.getByRole('table')).toContainText('Vườn A · Zone B')
    await sources.getByText('Thu hồi và hoàn trả').click()
    await expect(page.getByRole('table')).toContainText('Còn số sê-ri cần xử lý')
    await expect(page.getByRole('link', { name: 'Xem chi tiết', exact: true })).toHaveAttribute('href', '/app/rental-retrievals/24')
    await page.screenshot({ path: info.outputPath('sources-' + width + '.png'), fullPage: true })
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}


for (const width of [390, 1440]) {
  test('admin confirms a returned gateway once after inspection at ' + width, async ({ page }, testInfo) => {
    await page.setViewportSize({ width, height: 920 })
    const user = { id: 1, fullName: 'Admin thử nghiệm', roles: ['FarmAdministrator'] }
    const at = '2026-12-17T08:00:00Z'
    let approved = false
    let attempts = 0
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const request = route.request()
      const url = new URL(request.url())
      if (url.pathname === '/api/rental-retrievals/41/items/92/approve-redeployment') {
        expect(request.method()).toBe('POST')
        expect(request.postDataJSON()).toEqual({ revision: 9, note: null })
        if (++attempts === 1) return route.fulfill({ status: 409, json: { success: false, message: 'Cần đối soát thiết bị.' } })
        approved = true
        return route.fulfill({ status: 204 })
      }
      const data = url.pathname === '/api/auth/me' ? user : url.pathname === '/api/rental-retrievals/41'
        ? { id: 41, rentalId: 17, farm: 'Vườn A', status: 'Completed', revision: approved ? 10 : 9,
            plan: { officeName: 'HQ', earliestDepartureAt: at, appointmentAt: at, expectedCompletionAt: at, expectedReturnAt: at },
            actions: [], retained: [], requiredFlights: [], flights: [], zones: [], history: [],
            items: [{ id: 92, device: { serial: 'PI-42', name: 'Raspberry Pi' }, outcome: 'Removed', images: [],
              inspection: 'Available', receivedAt: at, inspectedAt: at, removedAt: at,
              canApproveRedeployment: !approved, redeploymentApprovedAt: approved ? at : null },
            { id: 93, device: { serial: 'ESP-3', name: 'ESP8266' }, outcome: 'Damaged', images: [], inspection: 'WaitingRepair' }] }
        : []
      return route.fulfill({ json: { success: true, data, pagination: url.searchParams.has('page')
        ? { page: 1, totalPages: 1, totalItems: 0, pageSize: 20 } : undefined } })
    })
    await page.goto('/app/rental-retrievals/41')
    const approve = page.getByRole('button', { name: 'Xác nhận sẵn sàng tái cấp phát' })
    await expect(approve).toHaveCount(1)
    await approve.click()
    const dialog = page.getByRole('dialog')
    await expect(dialog).toContainText('PI-42')
    await page.screenshot({ path: testInfo.outputPath('redeployment.png') })
    const submit = dialog.getByRole('button', { name: 'Xác nhận', exact: true })
    await submit.click()
    await expect(dialog.getByRole('alert')).toBeVisible()
    await submit.click()
    await expect(page.getByText('Đã duyệt tái cấp phát')).toBeVisible()
    await expect(approve).toHaveCount(0)
    expect(attempts).toBe(2)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}
