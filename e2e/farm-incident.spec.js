import { test, expect } from '@playwright/test'
import { assertIncidentTestRun } from './incident-test-run.js'
import { postFixtureAccount } from './account-mail.js'
import { restrictBrowserApi } from './test-isolation.js'

test('an owner without a rental reports a farm incident and an administrator reads the open record', async ({ browser, page, request, baseURL }, testInfo) => {
  const origin = process.env.E2E_API_URL
  const query = await assertIncidentTestRun(request, baseURL, origin)

  await restrictBrowserApi(page.context(), baseURL, origin)
  page.setDefaultTimeout(10000)
  const password = process.env.SEED_ADMIN_PASSWORD
  async function signIn(email) {
    const response = await request.post(origin + '/api/auth/login', { data: { email, password } })
    expect(response.ok(), 'Sign in to the isolated API').toBe(true)
    return (await response.json()).data
  }
  const admin = await signIn(process.env.SEED_ADMIN_EMAIL)
  const headers = { Authorization: 'Bearer ' + admin.accessToken }
  const email = 'farm-incident-owner@example.test'
  const created = await postFixtureAccount(request, origin + '/api/users', { headers, data: { email, password, fullName: 'Incident Owner', roles: ['FarmOwner'] } })
  expect(created.status()).toBe(201)
  const owner = await signIn(email)
  const route = '/app/device-incidents'
  async function openAs(tab, session) {
    await tab.goto('/dang-nhap')
    await tab.evaluate(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
    await tab.goto(route)
  }
  async function capture(tab, name) {
    expect(await tab.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await tab.screenshot({ path: testInfo.outputPath(name + '.png'), animations: 'disabled' })
  }
  const source = page.getByRole('group', { name: 'Cách báo sự cố' })
  const farmField = page.getByRole('combobox', { name: /^Nông trại/ })
  const submit = page.getByRole('button', { name: 'Gửi báo cáo sự cố', exact: true })
  await openAs(page, owner)
  const listCrumb = tab => tab.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Sự cố thiết bị' })
  const createLink = page.getByRole('link', { name: 'Báo sự cố', exact: true })
  await createLink.click()
  await expect(page.getByText('Không có hợp đồng đủ điều kiện báo sự cố.')).toBeVisible()
  const farmRequest = Promise.withResolvers()
  await page.route(url => url.origin === baseURL && url.pathname === '/api/farms', route => farmRequest.resolve(route), { times: 1 })
  await source.getByRole('button', { name: 'Theo nông trại' }).click()
  const intercepted = await farmRequest.promise
  await expect(page.getByText('Đang tải dữ liệu...', { exact: true })).toBeVisible()
  await expect(submit).toBeDisabled()
  await intercepted.fulfill({ status: 503, json: { success: false } })
  await expect(page.getByText('Không tải được danh sách nông trại.')).toBeVisible()
  await page.getByRole('button', { name: 'Thử lại' }).click()
  await expect(page.getByText('Bạn chưa có nông trại đang hoạt động để báo sự cố.')).toBeVisible()
  await expect(submit).toBeDisabled()

  const farmResponse = await request.post(origin + '/api/farms', { headers, data: { name: 'Vườn kiểm thử' } })
  expect(farmResponse.status()).toBe(201)
  const farm = (await farmResponse.json()).data
  const userId = (await created.json()).data.id
  const membersUrl = origin + '/api/farms/' + farm.id + '/members'
  const member = await request.post(membersUrl, { headers, data: { userId } })
  expect(member.ok()).toBe(true)
  const adminContext = await browser.newContext({ baseURL })
  try {
    await restrictBrowserApi(adminContext, baseURL, origin)
    const adminPage = await adminContext.newPage()
    adminPage.setDefaultTimeout(10000)
    let zoneId
    let firstIncidentId
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 900 })
      await adminPage.setViewportSize({ width, height: 900 })
      if (width === 768) {
        await page.goto('/app/farms')
        await page.getByRole('link', { name: 'Báo sự cố tại khu vực' }).click()
        await expect(farmField).toHaveValue(String(farm.id))
      } else if (width !== 1440) {
        await listCrumb(page).click()
        await createLink.click()
        await expect(page.getByLabel('Mô tả sự cố')).toHaveValue('')
      }
      if (width !== 768) {
        await source.getByRole('button', { name: 'Theo thiết bị' }).click()
        await source.getByRole('button', { name: 'Theo nông trại' }).click()
        await farmField.selectOption(String(farm.id))
      }
      const zone = page.getByRole('combobox', { name: /^Khu vực quan sát/ })
      if (width === 1440) {
        await expect(zone.locator('option:checked')).toHaveText('Nông trại chưa có khu vực')
        const added = await request.post(origin + '/api/farms/' + farm.id + '/zones', { headers, data: { name: 'Khu tưới số 1' } })
        expect(added.status()).toBe(201)
        zoneId = (await added.json()).data.id
        await farmField.selectOption('')
        await farmField.selectOption(String(farm.id))
      }
      if (width === 768) await expect(zone).toHaveValue(String(zoneId))
      else if (width === 1440) await zone.selectOption(String(zoneId))
      const description = page.getByLabel('Mô tả sự cố')
      await description.fill('   ')
      await submit.click()
      await expect(page.getByText('Hãy nhập mô tả sự cố.')).toBeVisible()
      const message = 'Vườn mất dữ liệu cảm biến ' + width
      await description.fill(message)
      await page.getByText(/^Triệu chứng và tác động/).click()
      const detection = page.getByLabel('Thời điểm phát hiện (giờ Việt Nam)')
      await detection.fill('2099-01-10T13:15')
      await submit.click()
      await expect(page.getByText('Hãy nhập thời điểm phát hiện hợp lệ, không ở tương lai.')).toBeVisible()
      await detection.fill('2025-01-10T13:15')
      await page.getByLabel('Loại triệu chứng').selectOption('DATA_LOSS')
      await page.getByLabel('Tác động ghi nhận').fill('Chậm tưới ' + width)
      if (width === 1440) {
        const photo = {
          name: 'sensor.png', mimeType: 'image/png',
          buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jCfoAAAAASUVORK5CYII=', 'base64'),
        }
        await page.getByLabel('Thêm ảnh minh chứng').setInputFiles(photo)
        await expect(page.getByRole('form', { name: 'Báo sự cố thiết bị' }).getByAltText('Ảnh minh chứng 1')).toBeVisible()
        await listCrumb(page).click()
        await expect(page.getByRole('dialog')).toBeVisible()
        await capture(page, 'owner-draft-guard')
        await page.getByRole('button', { name: 'Tiếp tục nhập' }).click()
        await expect(description).toHaveValue(message)
        await listCrumb(page).click()
        await page.getByRole('button', { name: 'Rời hồ sơ' }).click()
        await expect(page).toHaveURL(new RegExp(route + '$'))
        await page.goBack()
        await expect(page).toHaveURL(new RegExp(route + '/new$'))
        await expect(description).toHaveValue(message)
        await expect(page.getByAltText('Ảnh minh chứng 1')).toBeVisible()
        await page.reload()
        await expect(description).toHaveValue(message)
        await expect(submit).toBeDisabled()
        await expect(page.getByText(/Chọn lại 1 ảnh/)).toBeVisible()
        await page.getByLabel('Thêm ảnh minh chứng').setInputFiles(photo)
        await expect(page.getByAltText('Ảnh minh chứng 1')).toBeVisible()
      }
      await zone.scrollIntoViewIfNeeded()
      await capture(page, 'owner-farm-' + width)
      let committed
      if (width === 390) {
        // Commit on the real API, then drop only the response delivered to the browser.
        await page.route('**/api/device-incidents', async intercepted => {
          const response = await intercepted.fetch()
          expect(response.status()).toBe(201)
          committed = (await response.json()).data
          await intercepted.abort('failed')
        }, { times: 1 })
        await submit.click()
        await expect(page.getByText('Chưa xác nhận được kết quả gửi. Hãy thử lại với cùng nội dung.')).toBeVisible()
        await expect(zone).toHaveValue('')
        await expect(description).toHaveValue(message)
        await page.reload()
        await expect(description).toHaveValue(message)
      }
      const saved = page.waitForResponse(response => response.request().method() === 'POST' && response.url().endsWith('/api/device-incidents'))
      await submit.click()
      const response = await saved
      expect(response.status()).toBe(width === 390 ? 200 : 201)
      const record = (await response.json()).data
      const { id } = record
      if (width === 390) expect(id).toBe(committed.id)
      if (width === 1440) firstIncidentId = id
      expect(record.reportedZoneId).toBe(width === 390 ? null : zoneId)
      console.log(`Created farm incident #${id} at ${width}px.`)
      expect(Date.parse(record.detectedAt)).toBe(Date.parse('2025-01-10T06:15:00Z'))
      expect(record.symptomCode).toBe('DATA_LOSS')
      const receipt = page.getByText('Đã gửi báo cáo sự cố #' + id + '.')
      await expect(receipt).toBeVisible()
      const contextQuery = width === 768 ? `?farmId=${farm.id}&zoneId=${zoneId}` : ''
      await expect(page).toHaveURL(baseURL + route + '/' + id + contextQuery)
      if (width === 390) {
        await receipt.scrollIntoViewIfNeeded()
        await capture(page, 'owner-receipt-390')
      }

      await page.reload()
      await expect(page.getByRole('heading', { name: 'Sự cố thiết bị #' + id, exact: true })).toBeVisible()
      await expect(page.getByText(message, { exact: true })).toBeVisible()
      if (width === 1440) await openAs(adminPage, admin)
      else await listCrumb(adminPage).click()
      await expect(adminPage.getByLabel('Cách báo sự cố')).toHaveCount(0)
      await adminPage.getByRole('link', { name: 'Mở sự cố #' + id, exact: true }).click()
      await adminPage.reload()
      const heading = adminPage.getByRole('heading', { name: 'Sự cố thiết bị #' + id, exact: true })
      await expect(heading).toBeVisible()
      const detail = adminPage.getByRole('region', { name: 'Sự cố thiết bị #' + id, exact: true })
      await expect(detail.locator('[data-status="OPEN"]')).toBeVisible()
      await expect(detail.getByText('Chưa xác định thiết bị', { exact: true })).toBeVisible()
      await expect(detail.getByText(message, { exact: true })).toBeVisible()
      await expect(detail.getByText('Mất dữ liệu', { exact: true })).toBeVisible()
      await expect(detail.getByText('Chậm tưới ' + width, { exact: true })).toBeVisible()
      if (width === 1440) await expect(detail.getByAltText('Ảnh minh chứng 1')).toBeVisible()
      await heading.scrollIntoViewIfNeeded()
      await capture(adminPage, 'admin-open-' + width)
      await detail.getByRole('button', { name: 'Giao việc cho kỹ thuật viên' }).click()
      await expect(detail.getByText('Không có thiết bị hợp đồng giấy đủ điều kiện cho hồ sơ này.')).toBeVisible()
      await expect(detail.getByLabel('Thiết bị gặp sự cố')).toBeDisabled()
      for (const label of ['Rời trụ sở', 'Đến nông trại', 'Về trụ sở']) {
        await expect(detail.getByLabel(label + ' (giờ Việt Nam)', { exact: true })).toHaveCount(0)
      }
      await expect(detail.getByRole('button', { name: 'Tạo công việc dịch vụ' })).toBeDisabled()
      await detail.getByRole('button', { name: 'Tạo công việc dịch vụ' }).scrollIntoViewIfNeeded()
      await capture(adminPage, 'assignment-empty-' + width)
    }
    await page.goto('/app/farms')
    await page.getByRole('link', { name: 'Báo sự cố tại khu vực' }).click()
    await expect(farmField).toHaveValue(String(farm.id))
    const linkedZone = page.getByRole('combobox', { name: /^Khu vực quan sát/ })
    await expect(linkedZone).toHaveValue(String(zoneId))
    await linkedZone.locator('option:checked').waitFor({ state: 'attached' })
    await expect(linkedZone).toBeEnabled()
    await page.getByRole('link', { name: 'Khu vực #' + zoneId, exact: true }).click()
    await expect(page).toHaveURL(url => url.pathname === '/app/farms' &&
      url.searchParams.get('farmId') === String(farm.id) && url.searchParams.get('zoneId') === String(zoneId))
    const zoneTab = page.getByRole('tablist', { name: 'Chọn Zone để xem dữ liệu' })
      .getByRole('tab', { name: /^Khu tưới số 1(?:\s|$)/ })
    await expect(zoneTab).toHaveAttribute('aria-selected', 'true')
    await expect(zoneTab).toHaveAttribute('aria-controls', 'farm-zone-panel-' + zoneId)
    const zonePanel = page.getByRole('tabpanel').and(page.locator('#farm-zone-panel-' + zoneId))
    await expect(zonePanel).toBeVisible()
    await expect(zonePanel.getByRole('heading', { name: /^Khu tưới số 1 · \d+ thiết bị$/ })).toBeVisible()
    await page.getByRole('link', { name: 'Báo sự cố tại nông trại' }).click()
    await expect(submit).toBeEnabled()
    const remove = await request.delete(membersUrl + '/' + userId, { headers })
    expect(remove.ok()).toBe(true)
    await page.getByLabel('Mô tả sự cố').fill('Chưa gửi do mất quyền')
    await submit.click()
    await expect(page.getByText('Bạn không có quyền báo sự cố tại nông trại này.')).toBeVisible()
    await expect(page.getByText('Bạn chưa có nông trại đang hoạt động để báo sự cố.')).toBeVisible()
    await expect(submit).toBeDisabled()
    await expect(page.getByLabel('Mô tả sự cố')).toHaveValue('Chưa gửi do mất quyền')
    await listCrumb(page).click()
    await page.getByRole('button', { name: 'Rời hồ sơ' }).click()
    await expect(page).toHaveURL(new RegExp(route + '$'))
    await page.goto(route + '/' + firstIncidentId)
    await expect(page.getByText('Bạn không có quyền xem hồ sơ sự cố này.')).toBeVisible()
    await expect(page.getByText('Chậm tưới 1440')).toHaveCount(0)
    await adminPage.goto(route + '/2147483647')
    await expect(adminPage.getByText('Không tìm thấy hồ sơ sự cố.')).toBeVisible()
    await listCrumb(adminPage).click()
    await expect(adminPage.getByRole('link', { name: /Mở sự cố #/ })).toHaveCount(3)
    // Sign out on the same tab that holds the first owner's unsent farm draft.
    await page.getByRole('button', { name: /^Tài khoản / }).click()
    await page.getByRole('button', { name: 'Đăng xuất' }).click()
    await expect(page).toHaveURL(/\/dang-nhap$/)
    expect(await page.evaluate(() => Object.keys(sessionStorage).filter(key => key.startsWith('smartfarm.incident-draft:')))).toHaveLength(0)
    const otherEmail = 'second-incident-owner@example.test'
    const other = await postFixtureAccount(request, origin + '/api/users', { headers, data: { email: otherEmail, password, fullName: 'Second Owner', roles: ['FarmOwner'] } })
    expect(other.status()).toBe(201)
    await page.getByLabel('Email', { exact: true }).fill(otherEmail)
    await page.locator('input[name=password]').fill(password)
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    await expect(page).toHaveURL(/\/app\/dashboard$/)
    await page.goto(route + '/' + firstIncidentId)
    await expect(page.getByText('Bạn không có quyền xem hồ sơ sự cố này.')).toBeVisible()
    await page.goto(route + '/new?farmId=' + farm.id)
    await expect(page.getByLabel('Mô tả sự cố')).toHaveValue('')
    await expect(page.getByAltText('Ảnh minh chứng 1')).toHaveCount(0)
    await expect(submit).toBeDisabled()
    expect(query('select count(*) from device_incidents')).toBe('3')
    expect(query(`select count(*) from notifications where subject = 'Đã báo sự cố dữ liệu thiết bị'`)).toBe('6')
  } finally {
    await adminContext.close()
  }
})
