import { expect, test } from '@playwright/test'
import { assertIncidentTestRun } from './incident-test-run.js'
import { assignKnownDevice, assignReportedDevice } from './incident-assignment.js'
import { verifyAssignedJob, verifyMaintenanceIntake } from './maintenance-intake.js'
import { verifyServiceAvailability } from './service-availability.js'
import { restrictBrowserApi } from './test-isolation.js'

const photo = {
  name: 'minh-chung.png', mimeType: 'image/png',
  buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jCfoAAAAASUVORK5CYII=', 'base64'),
}

async function signIn(context, email, origin, baseURL) {
  await restrictBrowserApi(context, baseURL, origin)
  const login = await context.request.post(origin + '/api/auth/login', {
    data: { email, password: process.env.SEED_ADMIN_PASSWORD },
  })
  expect(login.status()).toBe(200)
  const session = (await login.json()).data
  await context.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
  return session
}


const cases = [
  { source: 'paper contract', width: 1440, message: 'Thiết bị hợp đồng giấy mất kết nối',
    parent: f => '/app/rental-contracts?contractId=' + f.paperContractId, link: /^Báo sự cố thiết bị fixture-gateway$/,
    async select(page, f) {
      await expect(page.getByRole('combobox', { name: /^Hợp đồng thuê/ })).toHaveValue(String(f.paperContractId))
      await expect(page.getByLabel('Thiết bị được giao')).toHaveValue(String(f.assignmentId))
    },
    check: (row, f) => expect(row).toMatchObject({ rentalDeviceAssignmentId: f.assignmentId, installedDevice: null, missionId: null }),
  },
  { source: 'electronic contract', width: 768, message: 'Cảm biến theo số sê-ri ngừng gửi dữ liệu',
    parent: f => '/app/rental-contracts/electronic/' + f.electronicRentalId, link: /^Báo sự cố thiết bị thuê$/,
    async select(page, f) {
      await expect(page.getByRole('combobox', { name: /^Hợp đồng thuê/ })).toHaveValue(String(f.contractId))
      await page.getByLabel('Thiết bị được giao').selectOption(String(f.serialId))
    },
    check: (row, f) => expect(row).toMatchObject({ rentalDeviceAssignmentId: null, missionId: null,
      installedDevice: { stockSerialId: f.serialId, rentalContractId: f.contractId, electronicRentalId: f.electronicRentalId } }),
  },
  { source: 'failed mission', width: 390, message: 'Mất dữ liệu trong nhiệm vụ của vườn',
    parent: f => '/app/missions/' + f.missionId, link: /^Báo sự cố thiết bị$/,
    async select(page, f) {
      await page.getByLabel('Cách báo sự cố').selectOption('farm')
      const farm = page.getByRole('combobox', { name: /^Nông trại/ })
      await expect(farm).toBeDisabled()
      await expect(farm).toHaveValue(String(f.farmId))
    },
    check: (row, f) => expect(row).toMatchObject({ missionId: f.missionId, rentalDeviceAssignmentId: null, installedDevice: null }),
  },
]

for (const scenario of cases) {
  test('reopens the incident for both roles via the ' + scenario.source, async ({ browser, page, request, baseURL }, testInfo) => {
    test.skip(process.env.E2E_INCIDENT_FIXTURE !== '1', 'Requires the disposable incident fixture.')
    const origin = process.env.E2E_API_URL
    const query = await assertIncidentTestRun(request, baseURL, origin)
    const fixture = JSON.parse(process.env.E2E_INCIDENT_CONTEXT)
    page.setDefaultTimeout(10000)
    const viewport = { width: scenario.width, height: 900 }
    await page.setViewportSize(viewport)
    await signIn(page.context(), fixture.ownerEmail, origin, baseURL)
    await page.goto(scenario.parent(fixture))
    await page.getByRole('link', { name: scenario.link }).click()
    const entryQuery = new URL(page.url()).search
    await scenario.select(page, fixture)
    await page.getByRole('combobox', { name: /^Khu vực quan sát/ }).selectOption(String(fixture.zoneId))
    await page.getByLabel('Mô tả sự cố').fill(scenario.message)
    await page.getByLabel('Thêm ảnh minh chứng').setInputFiles(photo)
    await expect(page.getByAltText('Ảnh minh chứng 1')).toBeVisible()
    await page.screenshot({ path: testInfo.outputPath('owner-form-' + scenario.width + '.png'), animations: 'disabled' })
    const saved = page.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/api/device-incidents'))
    await page.getByRole('button', { name: 'Gửi báo cáo sự cố' }).click()
    const response = await saved
    expect(response.status()).toBe(201)
    const record = (await response.json()).data
    expect(record).toMatchObject({ farmId: fixture.farmId, reportedZoneId: fixture.zoneId, description: scenario.message, status: 'OPEN' })
    scenario.check(record, fixture)
    const detailPath = '/app/device-incidents/' + record.id
    await expect(page).toHaveURL(baseURL + detailPath + entryQuery)
    await expect(page.getByText('Đã gửi báo cáo sự cố #' + record.id + '.')).toBeVisible()

    const adminContext = await browser.newContext({ baseURL, viewport })
    try {
      await signIn(adminContext, process.env.SEED_ADMIN_EMAIL, origin, baseURL)
      const admin = await adminContext.newPage()
      await admin.goto('/app/device-incidents')
      await admin.getByRole('link', { name: 'Mở sự cố #' + record.id, exact: true }).click()
      for (const tab of [page, admin]) {
        await expect(tab).toHaveURL(baseURL + detailPath + (tab === page ? entryQuery : ''))
        await tab.reload()
        const detail = tab.getByRole('region', { name: 'Sự cố thiết bị #' + record.id, exact: true })
        await expect(detail.getByText(scenario.message, { exact: true })).toBeVisible()
        await expect(detail.locator('[data-status="OPEN"]')).toBeVisible()
        await expect(detail.getByText('Nông trại', { exact: true }).locator('+ dd')).toHaveText('#' + fixture.farmId)
        await expect(detail.getByText('Khu vực quan sát', { exact: true }).locator('+ dd')).toHaveText('#' + fixture.zoneId)
        const image = detail.getByAltText('Ảnh minh chứng 1')
        await expect(image).toHaveAttribute('src', 'data:image/png;base64,' + photo.buffer.toString('base64'))
        await expect(image).toBeVisible()
        await expect.poll(() => image.evaluate(el => el.naturalWidth)).toBeGreaterThan(0)
        if (record.missionId) await expect(detail.getByRole('link', { name: 'Nhiệm vụ liên kết #' + fixture.missionId })).toHaveAttribute('href', scenario.parent(fixture))
        if (record.deviceCode) await expect(detail.getByText(record.deviceCode, { exact: true })).toBeVisible()
        expect(await tab.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
        await detail.getByRole('heading').first().scrollIntoViewIfNeeded()
        await tab.screenshot({ path: testInfo.outputPath((tab === admin ? 'admin-' : 'owner-') + record.id + '-' + scenario.width + '.png'), animations: 'disabled' })
      }
      await expect(page.getByRole('button', { name: 'Giao việc cho kỹ thuật viên' })).toHaveCount(0)
      const job = record.missionId
        ? await assignReportedDevice(admin, record, fixture, query, testInfo)
        : await assignKnownDevice(admin, record)
      const techContext = await browser.newContext({ baseURL, viewport })
      try {
        const technician = await signIn(techContext, `incident-technician-${record.id}@example.test`, origin, baseURL)
        expect(technician.user.id).toBe(job.technicianId)
        const tech = await techContext.newPage()
        await verifyAssignedJob(tech, job, testInfo)
        const maintenance = JSON.parse(process.env.E2E_INCIDENT_MAINTENANCE)
        const denied = tech.waitForResponse(r => new URL(r.url()).pathname === '/api/service-jobs/' + maintenance.jobId)
        await tech.goto('/app/service-jobs/' + maintenance.jobId)
        expect((await denied).status()).toBe(403)
        await expect(tech.getByRole('alert').first()).toBeVisible()
        await expect(tech.getByRole('button', { name: 'Bắt đầu công việc dịch vụ' })).toHaveCount(0)
      } finally {
        await techContext.close()
      }
      const parentPath = scenario.parent(fixture)
      await page.getByRole('navigation', { name: 'Đường dẫn' }).locator(`a[href="${parentPath}"]`).click()
      await expect(page).toHaveURL(baseURL + parentPath)
      await expect(page.getByRole('link', { name: scenario.link })).toBeVisible()
      console.log(`Verified ${scenario.source} incident #${record.id} at ${scenario.width}px.`)
    } finally {
      await adminContext.close()
    }
  })
}

test('two administrators compete for the same service slot and recover the rejected assignment', async ({ browser, page, request, baseURL }, testInfo) => {
  test.skip(process.env.E2E_INCIDENT_FIXTURE !== '1', 'Requires the disposable incident fixture.')
  const origin = process.env.E2E_API_URL
  const query = await assertIncidentTestRun(request, baseURL, origin)
  await verifyServiceAvailability({ browser, page, request, baseURL, origin, query, signIn, testInfo })
})

test('a paper maintenance occurrence opens its assigned job and a zone reminder reaches the owner', async ({ browser, page, request, baseURL }, testInfo) => {
  test.skip(process.env.E2E_INCIDENT_FIXTURE !== '1', 'Requires the disposable incident fixture.')
  const origin = process.env.E2E_API_URL
  const query = await assertIncidentTestRun(request, baseURL, origin)
  await verifyMaintenanceIntake({ browser, page, baseURL, origin, query, signIn, testInfo })
})
