import { expect } from '@playwright/test'
import { postFixtureAccount } from './account-mail.js'

const clockField = page => page.getByLabel(/Đến nông trại \(giờ Việt Nam\)/)
const endField = page => page.getByLabel(/Về trụ sở/)
const staffField = page => page.getByLabel('Kỹ thuật viên', { exact: true })
const submit = page => page.getByRole('button', { name: 'Tạo công việc dịch vụ' })
const availabilityPath = '/api/operations/available-technicians'

export async function verifyServiceAvailability({ browser, page, request, baseURL, origin, query, signIn, testInfo }) {
  const fixture = JSON.parse(process.env.E2E_INCIDENT_CONTEXT)
  const password = process.env.SEED_ADMIN_PASSWORD
  const owner = await request.post(origin + '/api/auth/login', { data: { email: fixture.ownerEmail, password } })
  expect(owner.status()).toBe(200)
  const ownerToken = (await owner.json()).data.accessToken
  const incidents = []
  for (const description of ['Kiểm tra cảm biến buổi sáng', 'Kiểm tra kết nối khu vực']) {
    const report = await request.post(origin + '/api/device-incidents', { headers: { Authorization: 'Bearer ' + ownerToken },
      data: { rentalContractId: fixture.contractId, stockSerialId: fixture.serialId, reportedZoneId: fixture.zoneId, description, images: [] } })
    expect(report.status()).toBe(201)
    incidents.push((await report.json()).data.id)
  }
  const admin = await signIn(page.context(), process.env.SEED_ADMIN_EMAIL, origin, baseURL)
  const created = await postFixtureAccount(request, origin + '/api/users', { headers: { Authorization: 'Bearer ' + admin.accessToken },
    data: { email: 'schedule-technician@example.test', password, fullName: 'Kỹ thuật viên trực ca', roles: ['Technician'] } })
  expect(created.status()).toBe(201)
  const technicianId = (await created.json()).data.id
  const rivalContext = await browser.newContext({ baseURL, viewport: { width: 390, height: 900 } })
  try {
    await signIn(rivalContext, fixture.secondAdminEmail, origin, baseURL)
    const rival = await rivalContext.newPage()
    const tabs = [page, rival]
    const date = new Date(Date.now() + 7 * 86400000).toISOString().slice(0, 10)
    const from = date + 'T10:00'
    const to = date + 'T13:30'
    await page.setViewportSize({ width: 1440, height: 900 })
    for (const [index, tab] of tabs.entries()) {
      await tab.goto('/app/device-incidents/' + incidents[index])
      await expect(staffField(tab)).toBeDisabled()
      await tab.getByLabel(/Rời trụ sở/).fill(date + 'T09:30')
      await endField(tab).fill(to)
      if (index === 0) {
        const delayed = Promise.withResolvers()
        await tab.route(url => url.pathname === availabilityPath, route => delayed.resolve(route), { times: 1 })
        await clockField(tab).fill(from)
        const intercepted = await delayed.promise
        await expect(tab.getByRole('status').filter({ hasText: 'Đang tải dữ liệu...' })).toBeVisible()
        await expect(staffField(tab)).toBeDisabled()
        await intercepted.fulfill({ status: 503, json: { success: false } })
        await expect(tab.getByText(/Không tải được lịch kỹ thuật viên/)).toBeVisible()
        await tab.route(url => url.pathname === availabilityPath, route => route.fulfill({ json: {
          success: true, data: { technicians: [], unavailableTechnicians: [] },
        } }), { times: 1 })
        await tab.getByRole('button', { name: 'Thử lại' }).click()
        await expect(tab.getByText(/Không có kỹ thuật viên rảnh/)).toBeVisible()
      } else await clockField(tab).fill(from)
      await endField(tab).fill(date + 'T09:00')
      await expect(tab.getByText(/Kiểm tra thứ tự giờ/)).toBeVisible()
      await expect(submit(tab)).toBeDisabled()
      const lookup = tab.waitForResponse(r => new URL(r.url()).pathname === availabilityPath &&
        new URL(r.url()).searchParams.get('to') === date + 'T06:30:00.000Z')
      await endField(tab).fill(to)
      expect((await lookup).status()).toBe(200)
      await staffField(tab).selectOption(String(technicianId))
      await tab.getByLabel('Ghi chú phân công').fill('Kiểm tra kết nối trong ca')
    }
    const results = await Promise.all(tabs.map(async (tab, index) => {
      const saved = tab.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/api/device-incidents/' + incidents[index] + '/jobs'))
      await submit(tab).click()
      return saved
    }))
    expect(results.map(r => r.status()).sort()).toEqual([201, 409])
    const won = results.findIndex(r => r.status() === 201)
    const loser = tabs[1 - won]
    const job = (await results[won].json()).data
    expect(Date.parse(job.scheduledEndAt)).toBe(Date.parse(to + '+07:00'))
    expect(query(`select count(*) from service_jobs where incident_id in (${incidents.join(',')})`)).toBe('1')
    await expect(staffField(loser).locator(`option[value="${technicianId}"]`)).toHaveCount(0)
    await expect(loser.getByText(/Kỹ thuật viên bận \(/)).toBeVisible()
    await loser.getByText(/Kỹ thuật viên bận \(/).click()
    await expect(loser.getByText(/Kỹ thuật viên trực ca ·/)).toBeVisible()
    await expect(clockField(loser)).toHaveValue(from)
    await expect(endField(loser)).toHaveValue(to)
    await expect(loser.getByLabel('Ghi chú phân công')).toHaveValue('Kiểm tra kết nối trong ca')
    await expect(submit(loser)).toBeDisabled()
    for (const width of [1440, 768, 390]) {
      await loser.setViewportSize({ width, height: 900 })
      await staffField(loser).scrollIntoViewIfNeeded()
      expect(await loser.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      await loser.screenshot({ path: testInfo.outputPath('service-conflict-' + width + '.png'), animations: 'disabled' })
    }
    const winner = tabs[won]
    const ownSlot = winner.waitForResponse(r => {
      const url = new URL(r.url())
      return url.pathname === availabilityPath && url.searchParams.get('excludeType') === 'SERVICE' && url.searchParams.get('excludeId') === String(job.id)
    })
    await winner.getByRole('link', { name: 'Xem công việc dịch vụ #' + job.id }).click()
    expect((await ownSlot).status()).toBe(200)
    await expect(endField(winner)).toHaveValue(to)
    await expect(staffField(winner)).toHaveValue(String(technicianId))
    await endField(winner).fill(date + 'T14:00')
    await winner.getByLabel('Ghi chú phân công').fill('Điều chỉnh giờ kết thúc')
    const changed = winner.waitForResponse(r => r.url().endsWith('/api/service-jobs/' + job.id + '/assignment'))
    await winner.getByRole('button', { name: 'Lưu phân công' }).click()
    expect((await changed).status()).toBe(200)
    await winner.reload()
    await expect(endField(winner)).toHaveValue(date + 'T14:00')
    await expect(winner.getByText('Điều chỉnh giờ kết thúc', { exact: true })).toBeVisible()
    await winner.goBack()
    await expect(winner.getByRole('link', { name: 'Xem công việc dịch vụ #' + job.id })).toBeVisible()
    await endField(loser).fill('')
    const nextDay = new Date(Date.parse(date) + 86400000).toISOString().slice(0, 10)
    await loser.getByLabel(/Rời trụ sở/).fill(nextDay + 'T09:30')
    await endField(loser).fill(nextDay + 'T13:30')
    await clockField(loser).fill(nextDay + 'T10:00')
    await staffField(loser).selectOption(String(technicianId))
    const retried = loser.waitForResponse(r => r.url().endsWith('/api/device-incidents/' + incidents[1 - won] + '/jobs'))
    await submit(loser).click()
    const response = await retried
    expect(response.status()).toBe(201)
    const recovered = (await response.json()).data
    expect(Date.parse(recovered.scheduledEndAt)).toBe(Date.parse(nextDay + 'T13:30+07:00'))
  } finally {
    await rivalContext.close()
  }
}
