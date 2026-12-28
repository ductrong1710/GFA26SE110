import { expect, test } from '@playwright/test'

test.use({ ignoreHTTPSErrors: true })

for (const priceChanged of [false, true]) test(priceChanged ? 'Engineer confirms a new quote after the tariff changes' :
  'Engineer confirms a destination, adjusts and restores a survey route', async ({ page }, testInfo) => {
  await page.clock.setFixedTime(new Date('2026-11-26T08:30:00+07:00'))
  const user = { id: 4, fullName: 'Kỹ sư kiểm thử', roles: ['FarmEngineer'] }
  const origin = { latitude: 10.78, longitude: 106.7 }
  const destination = { latitude: 10.9, longitude: 106.8 }
  const tariff = { version: 'ROAD-40-65-100-v3', freeBelowKm: 40, firstTierThroughKm: 65,
    baseThroughKm: 100, firstTierVnd: 100000, baseVnd: 200000, extraVndPerKm: 3000 }
  const quoteRequests = []
  const proposalRequests = []
  let reverseRequests = 0
  let mapReverseRequests = 0
  let linkReverseRequests = 0
  let releaseFirstPin
  const firstPinResponse = new Promise(resolve => { releaseFirstPin = resolve })
  let submittedReport
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user, accessToken: 'test-access', refreshToken: 'test-refresh' })), user)
  await page.route(url => ['tile.openstreetmap.org', 'services.arcgisonline.com'].includes(url.hostname), route => route.abort())
  await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
    const path = new URL(route.request().url()).pathname
    let data = []
    if (path === '/api/auth/me') data = user
    if (path === '/api/consultations/42') data = { id: 42, status: 'IN_PROGRESS', engineerId: 4,
      customerName: 'Khách kiểm thử', farmLocation: 'Vườn kiểm thử', channel: 'ON_SITE', history: [] }
    if (path.endsWith('/proposals')) {
      proposalRequests.push(route.request().postDataJSON())
      if (proposalRequests.length === 1) return route.fulfill({ status: 409, json: { success: false,
        message: priceChanged ? 'Biểu phí đã thay đổi. Hãy xem lại báo giá mới trước khi gửi.' :
          'Kết quả tuyến đường đã thay đổi hoặc hết hạn. Hãy tính lại.' } })
      submittedReport = { revision: 1, channel: 'ON_SITE', reviewStatus: 'PENDING', paymentStatus: 'UNPAID',
        gardenAddress: proposalRequests.at(-1).gardenAddress,
        amountVnd: 100000, paymentDeadlineAt: '2026-11-26T10:40:00+07:00' }
    }
    if (path.endsWith('/site-visit')) data = { channel: 'ON_SITE', processingChannel: 'ON_SITE',
      revision: submittedReport?.revision ?? 0, current: submittedReport,
      tariff,
      offices: [{ code: 'A', label: 'Trụ sở kiểm thử', coordinates: origin },
        { code: 'B', label: 'Trụ sở thứ hai', coordinates: { latitude: 10.7, longitude: 106.6 } },
        { code: 'C', label: 'Trụ sở thiếu tọa độ' }] }
    if (path.endsWith('/google-maps')) {
      const [latitude, longitude] = new URL(route.request().postDataJSON().link).searchParams.get('q').split(',').map(Number)
      data = { latitude, longitude }
    }
    if (path.endsWith('/reverse')) {
      reverseRequests++
      const point = route.request().postDataJSON()
      if (point.latitude === destination.latitude && point.longitude === destination.longitude) {
        data = { address: ++linkReverseRequests === 1 ? null : 'Đường thử, xã Tân Phú, Đồng Nai' }
      } else if (point.latitude === 10.92 && point.longitude === 106.85) {
        data = { address: null }
      } else if (++mapReverseRequests === 1) {
        await firstPinResponse
        await route.fulfill({ json: { success: true, data: { address: 'Địa chỉ điểm B cũ' } } }).catch(() => {})
        return
      } else {
        data = { address: 'Đường thử, xã Tân Phú, Đồng Nai' }
      }
    }
    if (path.endsWith('/fee-preview')) {
      const request = route.request().postDataJSON()
      quoteRequests.push(request)
      const appliedTariff = priceChanged && proposalRequests.length ? { ...tariff, version: 'TRAVEL-2', freeBelowKm: 39 } : tariff
      data = { status: 'CALCULATED', quoteId: 'quote-' + quoteRequests.length, pricingVersion: appliedTariff.version, tariff: appliedTariff,
        amountVnd: request.adjustment ? 395384 : appliedTariff.version === 'TRAVEL-2' ? 100000 : 0,
        breakdown: request.adjustment ? { distanceMeters: 165128, baseFeeVnd: 200000, excessMeters: 65128, roundedExcessKm: 65.128, extraFeeVnd: 195384, totalVnd: 395384 } : null,
        route: {
          origin, destination: request.destination, returnDurationSeconds: 3000, appliedDistanceMeters: request.adjustment ? 165128 : 39999,
          appliedDurationSeconds: request.adjustment ? 7680 : 3000,
          systemAmountVnd: 0, adjustment: request.adjustment,
          systemRoute: { distanceMeters: 39999, durationSeconds: 3000, geometry: [[106.7, 10.78], [106.8, 10.9]] },
        } }
    }
    await route.fulfill({ json: { success: true, data,
      ...(['/api/notifications', '/api/farms'].includes(path) ? { pagination: { totalPages: 1 } } : {}) } })
  })
  await page.route('**/__e2e__/geocoder?*', route => route.fulfill({
    json: { features: [{ properties: { name: 'Vườn thử', street: 'Đường thử', city: 'Cần Thơ', country: 'Việt Nam' },
      geometry: { coordinates: [106.85, 10.92] } }] },
  }))

  await page.goto('/app/consultations/42?section=survey')
  const map = page.getByRole('region', { name: 'Bản đồ tuyến đường khảo sát' })
  await expect(map).toBeVisible()
  await expect(map.getByLabel('Nền bản đồ')).toHaveValue('street')
  await page.getByLabel('Trụ sở xuất phát').selectOption('A')
  await expect(map.locator('.visit-route-pin--a')).toHaveCount(1)
  await page.getByLabel('Trụ sở xuất phát').selectOption('C')
  await expect(map.locator('.visit-route-pin--a')).toHaveCount(0)
  await page.getByLabel('Trụ sở xuất phát').selectOption('A')
  const search = map.getByRole('combobox', { name: 'Tìm địa chỉ hoặc liên kết Google Maps' })
  await search.fill('https://www.google.com/maps?q=10.9,106.8')
  expect(quoteRequests).toHaveLength(0)
  await search.press('Enter')
  await expect(map.locator('.visit-route-map__route-label')).toContainText('40 km')
  await expect(map.locator('.leaflet-overlay-pane path')).toHaveCount(1)
  await expect(page.getByLabel('Điểm đến (B)')).toHaveValue('https://www.google.com/maps?q=10.9,106.8')
  expect(quoteRequests[0]).toEqual({ officeCode: 'A', destination })
  const feeSummary = page.locator('.visit-proposal-fee')
  const feeAmount = feeSummary.locator('.visit-route-fee__total')
  await expect(feeAmount).toHaveText('0 đ')
  await map.getByLabel('Nền bản đồ').selectOption('satellite')
  expect(quoteRequests).toHaveLength(1)

  await page.getByRole('button', { name: 'Điều chỉnh khoảng cách và thời gian' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Khoảng cách tham khảo (km)').fill('165.128')
  await dialog.getByLabel('Nguồn tham khảo').selectOption('CUSTOMER')
  await dialog.getByLabel('Lý do điều chỉnh').fill('Đường xe vào vườn')
  await dialog.getByRole('button', { name: 'Áp dụng' }).click()
  await expect(feeAmount).toHaveText('395.384 đ')
  const preparation = page.getByRole('group', { name: 'Thời gian chuẩn bị và dự phòng', exact: true })
  const hours = preparation.getByRole('textbox', { name: 'Thời gian chuẩn bị và dự phòng', exact: true })
  await expect(hours).toHaveValue('')
  const appointmentDate = page.getByRole('textbox', { name: 'Ngày tư vấn tại vườn dự kiến', exact: true })
  const appointmentTime = page.getByRole('textbox', { name: 'Giờ khảo sát', exact: true })
  async function setAppointment(value) {
    const [date, time] = value.split('T')
    const formattedDate = date.split('-').reverse().join('/')
    if (await appointmentDate.inputValue() !== formattedDate) {
      await appointmentDate.fill(formattedDate)
      await appointmentDate.press('Tab')
      await expect(appointmentDate).toHaveValue(formattedDate)
    }
    await appointmentTime.fill(time)
  }
  await setAppointment('2026-11-26T14:00')
  await hours.fill('02:30')
  await page.getByRole('textbox', { name: 'Thời lượng khảo sát dự kiến', exact: true }).fill('01:00')
  const submit = page.getByRole('button', { name: 'Gửi báo cáo' })
  await expect(page.getByLabel('Lý do thời gian chuẩn bị')).toHaveCount(0)
  await expect(page.getByText(/10:40:00.*26\/11\/2026/)).toBeVisible()
  await preparation.screenshot({ path: testInfo.outputPath('ae-preparation.png') })
  await expect(submit).toBeEnabled()
  await setAppointment('2026-11-26T10:00')
  await expect(submit).toBeDisabled()
  await setAppointment('2026-11-26T14:00')
  const height = await appointmentDate.evaluate(node => node.offsetHeight)
  const mapCanvas = await map.locator('.visit-route-map__canvas').elementHandle()
  await page.getByRole('button', { name: 'Xem cách tính phí' }).click()
  const fee = page.getByRole('dialog', { name: 'Chi tiết cách tính phí tư vấn' })
  await expect(fee.getByText('65,128 km', { exact: true })).toHaveCount(2)
  await expect(fee.getByText('65,128 × 3.000 đ = 195.384 đ')).toBeVisible()
  await expect(fee.locator('tr[aria-current=true]')).toContainText('Trên 100 km')
  await fee.getByRole('button', { name: 'Đóng', exact: true }).click()
  await page.getByRole('button', { name: 'Xem cách tính thời gian chuẩn bị' }).click()
  const policy = page.getByRole('dialog', { name: 'Cách tính thời gian chuẩn bị' })
  await expect(policy.getByText(/Hạn thanh toán = Giờ hẹn tư vấn/)).toBeVisible()
  expect(await appointmentDate.evaluate(node => node.offsetHeight)).toBe(height)
  await policy.getByRole('button', { name: 'Đóng', exact: true }).click()
  expect(await map.locator('.visit-route-map__canvas').evaluate((node, before) => node === before, mapCanvas)).toBe(true)
  await expect(map.locator('.leaflet-overlay-pane path')).toHaveCount(1)
  expect(proposalRequests).toHaveLength(0)
  expect(quoteRequests).toHaveLength(2)
  await setAppointment('2026-11-29T14:00')
  await hours.fill('05:30')
  await expect(submit).toBeEnabled()
  await hours.fill('02:30')
  await setAppointment('2026-11-26T14:00')
  expect(quoteRequests).toHaveLength(2)
  expect(quoteRequests[1]).toMatchObject({ baseQuoteId: 'quote-1', adjustment: { distanceKm: 165.128 } })
  await page.getByRole('button', { name: 'Khôi phục kết quả OSRM' }).click()
  await expect(feeAmount).toHaveText('0 đ')
  expect(quoteRequests[2]).toMatchObject({ baseQuoteId: 'quote-1', adjustment: null })
  await expect(hours).toHaveValue('02:30')
  await expect(submit).toBeEnabled()

  await page.getByLabel('Trụ sở xuất phát').selectOption('B')
  await expect.poll(() => quoteRequests.length).toBe(4)
  expect(quoteRequests[3]).toEqual({ officeCode: 'B', destination })
  await page.getByLabel('Trụ sở xuất phát').selectOption('C')
  await expect(map.locator('.visit-route-pin--a, .leaflet-overlay-pane path')).toHaveCount(0)
  await expect(map.locator('.visit-route-pin--b')).toHaveCount(1)
  await expect(feeAmount).toHaveText('—')
  await expect(feeSummary.getByRole('alert')).toContainText('Trụ sở chưa có tọa độ.')
  await expect(submit).toBeDisabled()
  await page.getByLabel('Trụ sở xuất phát').selectOption('A')
  await search.fill('Vườn thử')
  const suggestion = map.getByRole('option', { name: /Vườn thử.*Cần Thơ/ })
  await expect(suggestion).toBeVisible()
  await search.press('ArrowDown')
  await expect(suggestion).toHaveAttribute('aria-selected', 'true')
  await search.press('Enter')
  await expect(suggestion).toHaveCount(0)
  await expect(page.getByLabel('Điểm đến (B)')).toHaveValue(/Vườn thử.*Cần Thơ/)
  await expect.poll(() => quoteRequests.at(-1)?.destination).toEqual({ latitude: 10.92, longitude: 106.85 })
  const address = page.getByLabel('Điểm đến (B)')
  await address.fill('đồng nai')
  async function chooseDestination(latitude, pending = false) {
    const previousCount = quoteRequests.length
    const previousReverseCount = reverseRequests
    const link = 'https://www.google.com/maps?q=' + latitude + ',106.8'
    await search.fill(link)
    await search.press('Enter')
    await expect.poll(() => quoteRequests.length).toBe(previousCount + 1)
    await expect.poll(() => reverseRequests).toBe(previousReverseCount + 1)
    const point = quoteRequests.at(-1).destination
    expect(point).toEqual({ latitude, longitude: 106.8 })
    const label = 'Đường thử, xã Tân Phú, Đồng Nai'
    if (pending) {
      await expect(address).toHaveAttribute('placeholder', 'Đang xác định địa chỉ...')
      await expect(submit).toBeDisabled()
    } else await expect(address).toHaveValue(label)
    return { point, label }
  }
  const firstMapPoint = await chooseDestination(10.93, true)
  const secondMapPoint = await chooseDestination(10.94)
  releaseFirstPin()
  await expect(address).toHaveValue(secondMapPoint.label)
  expect(secondMapPoint.point).not.toEqual(firstMapPoint.point)
  await expect(search).toHaveValue('https://www.google.com/maps?q=10.94,106.8')
  await search.fill('Vườn thử')
  await suggestion.click()
  await expect(address).toHaveValue(/Vườn thử.*Cần Thơ/)
  await search.fill('https://www.google.com/maps?q=10.9,106.8')
  await search.press('Enter')
  await expect(address).toHaveValue('Đường thử, xã Tân Phú, Đồng Nai')
  const { point: latestDestination, label: latestAddress } = await chooseDestination(10.93)
  await page.setViewportSize({ width: 390, height: 844 })
  expect(await map.evaluate(node => node.scrollWidth <= node.clientWidth)).toBe(true)
  await page.getByRole('button', { name: 'Xem cách tính thời gian chuẩn bị' }).click()
  await expect(policy).toBeVisible()
  expect(await policy.evaluate(node => node.scrollWidth <= node.clientWidth)).toBe(true)
  await policy.getByRole('button', { name: 'Đóng', exact: true }).click()
  await expect(page.getByRole('timer')).toHaveCount(0)
  const previewsBeforeSubmit = quoteRequests.length
  expect(proposalRequests).toHaveLength(0)
  await submit.click()
  await expect(page.getByText(/Hệ thống đang lấy báo giá mới/)).toBeVisible()
  await expect.poll(() => quoteRequests.length).toBe(previewsBeforeSubmit + 1)
  await expect(submit).toBeEnabled()
  await expect(hours).toHaveValue('02:30')
  await expect(appointmentDate).toHaveValue('26/11/2026')
  await expect(appointmentTime).toHaveValue('14:00')
  expect(proposalRequests).toHaveLength(1)
  if (priceChanged) {
    await expect(page.getByText(/Biểu phí đã thay đổi\. Hệ thống đang lấy báo giá mới/)).toBeVisible()
    await expect(feeAmount).toHaveText('100.000 đ')
  }
  await submit.click()
  await expect(page.getByRole('timer', { name: 'Còn lại đến hạn thanh toán' })).toHaveText('02:10:00')
  expect(proposalRequests[1].quoteId).not.toBe(proposalRequests[0].quoteId)
  if (priceChanged) expect(proposalRequests[1].pricingVersion).toBe('TRAVEL-2')
  expect(proposalRequests[1]).toMatchObject({ destination: latestDestination, gardenAddress: latestAddress,
    surveyDurationMinutes: 60, preparationHours: 2.5, preparationDuration: '02.30', surveyDuration: '01.00',
    proposedAt: '2026-11-26T07:00:00.000Z' })
  await page.getByRole('timer').locator('..').locator('..').screenshot({ path: testInfo.outputPath('ae-countdown.png') })
})

test('Administrator reads applied route results and historical fees', async ({ page }, testInfo) => {
  await page.clock.install({ time: new Date('2026-11-30T03:55:00+07:00') })
  const user = { id: 1, fullName: 'Quản trị viên kiểm thử', roles: ['FarmAdministrator'] }
  const origin = { latitude: 10.78, longitude: 106.7 }
  const destination = { latitude: 10.9, longitude: 106.8 }
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user, accessToken: 'test-access', refreshToken: 'test-refresh' })), user)
  await page.route(url => ['tile.openstreetmap.org', 'services.arcgisonline.com'].includes(url.hostname), route => route.abort())
  await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
    const path = new URL(route.request().url()).pathname
    let data = []
    if (path === '/api/auth/me') data = user
    if (path === '/api/consultations/42') data = { id: 42, status: 'IN_PROGRESS', engineerId: 4,
      customerName: 'Khách kiểm thử', farmLocation: 'Vườn kiểm thử', channel: 'ON_SITE', history: [] }
    if (path.endsWith('/site-visit')) data = { channel: 'ON_SITE', revision: 2,
      current: { revision: 2, channel: 'ON_SITE', reviewStatus: 'PENDING', amountVnd: 100000, distanceKm: 40,
        gardenAddress: '10.9, 106.8', mapsUrl: 'https://www.google.com/maps?q=10.9,106.8',
        drivingDurationSeconds: 10800, preparationDurationSeconds: 18000, preparationReason: 'Chuẩn bị thiết bị cho vườn',
        proposedAt: '2026-11-30T14:00:00+07:00', paymentDeadlineAt: '2026-11-30T06:00:00+07:00',
        route: { origin, destination, appliedDistanceMeters: 40000, appliedDurationSeconds: 3000, systemAmountVnd: 0,
          adjustment: { source: 'CUSTOMER', reason: 'Đường xe vào vườn' },
          systemRoute: { distanceMeters: 39999, durationSeconds: 3000, geometry: [[106.7, 10.78], [106.8, 10.9]] } } },
      history: [{ revision: 1, channel: 'ON_SITE', reviewStatus: 'RETURNED', amountVnd: 400000,
        distanceKm: 105, pricingVersion: 'legacy-quote' }] }
    await route.fulfill({ json: { success: true, data,
      ...(['/api/notifications', '/api/farms'].includes(path) ? { pagination: { totalPages: 1 } } : {}) } })
  })
  await page.goto('/app/consultations/42?section=visit')
  const countdown = page.getByRole('timer', { name: 'Còn lại đến hạn thanh toán' })
  await expect(countdown).toBeVisible({ timeout: 15000 })
  await page.clock.pauseAt(new Date('2026-11-30T04:00:01+07:00'))
  await expect(countdown).toHaveText('01:59:59')
  await page.clock.runFor(1000)
  await expect(countdown).toHaveText('01:59:58')
  await page.getByRole('button', { name: 'Xem chi tiết báo cáo' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('region', { name: 'Bản đồ tuyến đường khảo sát' })).toBeVisible()
  await expect(dialog.getByRole('searchbox')).toHaveCount(0)
  const garden = dialog.locator('dl > div').filter({ has: page.getByText('Địa chỉ nông trại', { exact: true }) })
  await expect(garden.locator('dd')).toContainText('10.9, 106.8')
  await expect(garden.getByRole('link', { name: 'Xem trên Google Maps', exact: true })).toHaveAttribute('href', 'https://www.google.com/maps?q=10.9,106.8')
  await expect(dialog.getByRole('table')).toContainText('100.000 đ')
  await expect(dialog.getByRole('table')).toContainText('40 km')
  await expect(dialog.getByText('Chuẩn bị thiết bị cho vườn')).toBeVisible()
  await expect(dialog.getByText('8 giờ', { exact: true })).toBeVisible()
  await expect(dialog.getByText(/06:00:00.*30\/11\/2026/)).toBeVisible()
  await expect(dialog.locator('input')).toHaveCount(0)
  await dialog.screenshot({ path: testInfo.outputPath('admin-preparation.png') })
  await dialog.getByLabel('Phiên bản báo cáo').selectOption('1')
  await expect(dialog.getByText('400.000 đ')).toBeVisible()
  await expect(dialog.getByText('legacy-quote')).toBeVisible()
  await expect(dialog.getByRole('region', { name: 'Bản đồ tuyến đường khảo sát' })).toHaveCount(0)
})
