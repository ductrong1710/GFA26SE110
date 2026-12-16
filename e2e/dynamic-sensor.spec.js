import { expect, test } from '@playwright/test'

for (const width of [1440, 768, 390]) {
  test('technician saves desired firmware configuration and administrator reads history at ' + width, async ({ page }, info) => {
    test.setTimeout(60000)
    await page.setViewportSize({ width, height: 900 })
    const errors = []; page.on('pageerror', error => errors.push(error.message))
    const user = { id: 8, fullName: 'KTV kiểm thử', roles: ['Technician'] }
    const timestamp = '2026-12-06T01:00:00Z'
    const trip = { id: 1, number: 1, departedAt: timestamp, arrivedAt: timestamp, installationStartedAt: timestamp,
      plan: { appointmentAt: timestamp, expectedReturnAt: timestamp, outboundMeters: 100, returnMeters: 100 } }
    const zones = [{ id: 10, name: 'khu vực A' }]
    const job = { id: 41, status: 'IN_PROGRESS', technicianId: 8, history: [], lines: [], trip, farmName: 'Nông trại A', acceptanceDeadlineAt: timestamp, scheduledAt: timestamp, scheduledEndAt: timestamp }
    const view = { revision: 8, status: 'IN_PROGRESS', canWork: true, serverTime: timestamp, trips: [trip], zones, faults: [], reports: [], requirements: [], devices: [] }
    const gateway = { serialId: 5, kind: 'SENSOR_GATEWAY', name: 'Sensor Gateway A', serial: 'SG-102', zoneId: 10, measurements: [] }
    const definition = { requiredPins: ['data'], pinConstraints: { data: [4, 5] }, measurements: [{ measurementCode: 'TEMPERATURE', defaultChannelCode: 'temperature' }],
      configurationSchema: { type: 'object', properties: { pin: { type: 'integer', enum: [4, 5], default: 4 }, enabled: { type: 'boolean', default: true } }, required: ['pin', 'enabled'] } }
    const config = { canEdit: true, jobRevision: 8, sensorNodeCode: 'NODE-A', boardType: 'ESP8266', firmwareVersion: '1.1.0', history: [],
      sensors: [{ serialId: 6, serial: 'S-106', name: 'DHT11', driverCode: 'DHT11', driverVersion: '1.0.0', available: true, definition }] }
    let fails = true; let load = 'error'; let submitted
    await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await page.route(/^https:\/\/(?:services\.arcgisonline\.com|tile\.openstreetmap\.org)\//, route => route.abort())
    await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
      const path = new URL(route.request().url()).pathname
      const ok = data => route.fulfill({ json: { success: true, data } })
      if (path.endsWith('/sensor-configurations/5')) {
        if (route.request().method() === 'PUT') {
          submitted = route.request().postDataJSON()
          if (fails) return route.fulfill({ status: 503, json: { success: false, message: 'Service unavailable' } })
          const saved = { id: 1, version: 1, status: 'SAVED', savedAt: timestamp, savedByUserId: 8, payloadHash: 'a'.repeat(64),
            configuration: { sensors: submitted.sensors.map(sensor => ({ ...sensor, serial: 'S-106', driverCode: 'DHT11', driverVersion: '1.0.0' })) } }
          config.history = [saved]; config.jobRevision++; view.revision++; return ok(saved)
        }
        if (load === 'error') return route.fulfill({ status: 503, json: { success: false, message: 'Capability unavailable' } })
        if (load === 'empty') return ok({ ...config, sensors: [] })
        if (load === 'blocked') return ok({ ...config, canEdit: false, blockedReason: 'Chưa có capability hợp lệ.' })
        return ok(config)
      }
      if (path === '/api/auth/me') return ok(user)
      if (path.endsWith('/field-work/connections')) return ok({ revision: view.revision, canEdit: true, assets: [gateway], configurations: [] })
      if (path.endsWith('/field-work')) return ok(view)
      if (path === '/api/installation-jobs/41') return ok(job)
      if (path === '/api/installation-jobs/41/reports') return ok({ items: [], pagination: { page: 1, totalPages: 0, totalCount: 0 } })
      return ok([])
    })
    await page.goto('/app/installation-jobs/41?work=devices')
    const open = async () => {
      const gatewayCard = page.getByRole('region', { name: 'Sensor Gateway A · Số sê-ri SG-102' })
      const advanced = gatewayCard.getByText('Thông tin và cấu hình nâng cao', { exact: true })
      await expect(advanced).toBeVisible()
      if (!await advanced.evaluate(summary => summary.parentElement.open)) await advanced.click()
      await gatewayCard.getByRole('button', { name: 'Cấu hình firmware cảm biến', exact: true }).click()
    }
    await expect(page.getByText('Công việc lắp đặt #41', { exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Nông trại A', level: 1, exact: true })).toBeVisible()
    await open()
    const dialog = page.getByRole('dialog', { name: 'Cấu hình phần mềm nhúng cảm biến', exact: true })
    await expect(dialog.getByRole('alert')).toContainText('Không thể hoàn tất yêu cầu. Vui lòng thử lại.')
    load = 'empty'; await dialog.getByRole('button', { name: 'Thử lại' }).click()
    await expect(dialog.getByText('Chưa có số sê-ri cảm biến trong khu vực này.')).toBeVisible()
    await dialog.getByRole('button', { name: 'Đóng' }).first().click()
    load = 'blocked'; await open()
    await expect(dialog.getByText('Chưa có capability hợp lệ.')).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Lưu cấu hình phần mềm nhúng', exact: true })).toBeDisabled()
    await dialog.getByRole('button', { name: 'Đóng' }).first().click()
    load = 'ready'; await open()
    await expect(dialog.getByText('Nông trại A · khu vực A · Công việc #41')).toBeVisible()
    await dialog.getByLabel('Chọn S-106').check()
    await dialog.getByLabel('GPIO / chân data').selectOption('5')
    await expect(dialog.getByLabel('pin', { exact: true })).toHaveCount(0)
    await dialog.getByLabel('Chu kỳ lấy mẫu (ms)').fill('1')
    await dialog.getByRole('button', { name: 'Lưu cấu hình phần mềm nhúng', exact: true }).click()
    expect(submitted).toBeUndefined()
    await dialog.getByLabel('Chu kỳ lấy mẫu (ms)').fill('7000')
    await dialog.getByRole('button', { name: 'Lưu cấu hình phần mềm nhúng', exact: true }).click()
    await expect(dialog.getByRole('alert')).toContainText('Không thể hoàn tất yêu cầu. Vui lòng thử lại.')
    await expect(dialog.getByLabel('Chu kỳ lấy mẫu (ms)')).toHaveValue('7000')
    await dialog.screenshot({ path: info.outputPath('draft-retry-' + width + '.png') })
    fails = false
    await dialog.getByRole('button', { name: 'Lưu cấu hình phần mềm nhúng', exact: true }).click()
    await expect(dialog.getByText(/Đã lưu phiên bản 1/)).toBeVisible()
    expect(submitted.expectedRevision).toBe(8); expect(submitted.expectedConfigurationVersion).toBe(0)
    expect(submitted.sensors[0].pins.data).toBe('5'); expect(submitted.sensors[0].configuration.pin).toBe(5)
    await dialog.getByText('Lịch sử cấu hình (1)', { exact: true }).click()
    await expect(dialog.getByRole('heading', { name: 'Phiên bản 1 · Đã lưu', exact: true })).toBeVisible()
    await dialog.screenshot({ path: info.outputPath('saved-history-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Đóng' }).first().click()
    user.roles = ['FarmAdministrator']; config.canEdit = false
    await page.evaluate(user => localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await page.reload(); await open()
    await expect(dialog.getByRole('button', { name: 'Lưu cấu hình phần mềm nhúng', exact: true })).toBeDisabled()
    await dialog.getByText('Lịch sử cấu hình (1)', { exact: true }).click()
    await expect(dialog.getByRole('heading', { name: 'Phiên bản 1 · Đã lưu', exact: true })).toBeVisible()
    await dialog.screenshot({ path: info.outputPath('admin-history-' + width + '.png') })
    expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
    await dialog.getByRole('button', { name: 'Đóng' }).first().click()
    config.history = Array.from({ length: 20 }, (_, index) => ({ ...config.history[0], id: index + 1, version: 20 - index }))
    await open()
    await dialog.getByText('Lịch sử cấu hình (20)', { exact: true }).click()
    await dialog.getByRole('heading', { name: 'Phiên bản 1 · Đã lưu', exact: true }).scrollIntoViewIfNeeded()
    await expect(dialog.getByRole('heading', { name: 'Phiên bản 1 · Đã lưu', exact: true })).toBeInViewport()
    await dialog.screenshot({ path: info.outputPath('long-history-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Đóng' }).first().click()
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
    expect(errors).toEqual([])
  })
}
