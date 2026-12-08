import { test, expect } from '@playwright/test'

test('administrators review offline readings at the serial removal boundary', async ({ page }, testInfo) => {
  page.setDefaultTimeout(12000)
  const user = { id: 3, fullName: 'Quản trị kiểm thử', roles: ['FarmAdministrator'] }
  const row = { readingId: 41, serial: 'CB-041', farmId: 7, zoneId: 12, channelCode: 'AM-1', sourceRecordKey: 'offline-041',
    value: 25, measuredAt: '2026-12-09T00:59:59.600000Z', originalCollectedAt: '2026-12-09T01:00:00Z',
    earliestCollectedAt: '2026-12-09T00:59:59.800000Z', latestCollectedAt: '2026-12-09T01:00:00.200000Z',
    removedAt: '2026-12-09T01:00:00Z', approved: null }
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), user)
  let fail = true
  await page.route(url => url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/sensor-readings/time-reviews') {
      if (fail) { fail = false; return route.fulfill({ status: 409, json: { message: 'Chưa tải được danh sách.' } }) }
      const data = row.approved === null ? [row] : []
      return route.fulfill({ json: { data, pagination: { page: 1, pageSize: 20, totalItems: data.length, totalPages: 1 } } })
    }
    if (path.endsWith('/41/decision')) {
      Object.assign(row, route.request().postDataJSON(), { reviewedById: user.id, reviewedAt: '2026-12-09T02:00:00Z' })
    }
    if (new URL(route.request().url()).searchParams.has('page'))
      return route.fulfill({ json: { success: true, data: [], pagination: { page: 1, pageSize: 20, totalItems: 0, totalPages: 0 } } })
    return route.fulfill({ json: { success: true, data: path === '/api/auth/me' ? user : path.includes('time-reviews/41') ? row : [] } })
  })
  const list = '/app/sensor-data/time-reviews'
  await page.goto(list)
  await page.getByRole('table').getByRole('button', { name: 'Thử lại', exact: true }).click()
  await page.getByRole('link', { name: row.serial }).click()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 900 })
    await page.reload()
    await page.getByRole('combobox', { name: 'Kết quả', exact: true }).selectOption('approve')
    await page.getByLabel('Bằng chứng MF02/KTV').fill('Đã đối chiếu nhật ký bộ thu.')
    const time = page.getByLabel('Thời điểm thu đã xác minh')
    await time.fill(row.removedAt)
    const save = page.getByRole('button', { name: 'Lưu quyết định' })
    await expect(save).toBeDisabled()
    await time.fill('2026-12-09T07:59:59.999999+07:00')
    await expect(save).toBeEnabled()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.screenshot({ path: testInfo.outputPath('serial-time-review-' + width + '.png'), fullPage: true })
    if (width === 390) {
      await page.getByRole('link', { name: 'Đối soát thời điểm thu' }).click()
      await page.getByRole('button', { name: 'Tiếp tục nhập' }).click()
      await expect(time).toHaveValue('2026-12-09T07:59:59.999999+07:00')
      await save.click()
    }
    else {
      await page.getByRole('combobox', { name: 'Kết quả', exact: true }).selectOption('')
      await page.getByLabel('Bằng chứng MF02/KTV').fill('')
    }
  }
  await expect(page.getByText('Đã duyệt trên sê-ri gốc')).toBeVisible()
  await page.getByRole('link', { name: 'Đối soát thời điểm thu' }).click()
  await expect(page.getByText('Chưa có mẫu chờ đối soát.')).toBeVisible()
  row.approved = null
  await page.goto(list + '/41')
  await page.getByRole('combobox', { name: 'Kết quả' }).selectOption('reject')
  await expect(page.getByRole('button', { name: 'Lưu quyết định' })).toBeDisabled()
  await page.getByLabel('Lý do loại mẫu').fill('Không xác minh được giờ thu.')
  await page.getByRole('button', { name: 'Lưu quyết định' }).click()
  await expect(page.getByText('Đã loại khỏi dữ liệu vận hành')).toBeVisible()
  expect(row.verifiedCollectedAt).toBeNull()
})
