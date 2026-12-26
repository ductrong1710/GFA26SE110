import { expect, test } from '@playwright/test'

const detail = '/app/consultations/943'
const edit = detail + '/survey/edit'
const surveySection = detail + '?section=survey'
const farmRing = [[106.70, 10.72], [106.72, 10.72], [106.72, 10.74], [106.70, 10.72]]
const zoneKey = '698616eb-51ac-4ebb-954a-cf34103e2b51'
const farmProducts = [
  { id: 91, title: 'UAV kiểm thử', sku: 'UAV-TEST', deploymentRole: 'UAV', revision: 1,
    estimatedMonthlyRentVnd: 100000, availableQuantity: 2 },
  { id: 92, title: 'Bộ thu trên thiết bị bay kiểm thử', sku: 'UAV-GATEWAY-TEST', deploymentRole: 'UAV_GATEWAY', revision: 1,
    estimatedMonthlyRentVnd: 50000, availableQuantity: 2 },
]
const farmDevices = { devices: farmProducts.map(product => ({ publicContentId: product.id, productName: product.title,
  sku: product.sku, deploymentRole: product.deploymentRole, quantity: 1,
  priceRevision: product.revision, monthlyRentVnd: product.estimatedMonthlyRentVnd })), landingPoints: [], gatewayMounts: [] }
const content = {
  farmName: 'Vườn kiểm thử', address: 'Cần Thơ', declaredArea: 3, areaUnit: 'ha', verification: 'CUSTOMER',
  crop: 'Cà phê', description: 'Vườn đang hoạt động', monitoringNeeds: 'Theo dõi độ ẩm',
  requestedInstallationAt: new Date(Date.now() + 7 * 86400000).toISOString(),
  boundary: { type: 'Polygon', coordinates: [farmRing] }, latitude: 10.73, longitude: 106.71,
  notes: '', images: [], draftStep: 2, rentalPlanVersion: 1, farmDevices,
  zones: [{ key: zoneKey, name: 'Khu cà phê', declaredAreaHa: 1, power: 'UNKNOWN', verification: 'UNVERIFIED',
    crop: 'Cà phê', growth: 'Trưởng thành', description: 'Khu gần lối vào', cropCondition: 'Đang sinh trưởng',
    monitoring: ['air_temperature'], notes: 'Theo dõi nhiệt độ', toVerify: 'Kiểm tra nguồn điện', rentalMonths: 3,
    deviceRecommendations: [{ publicContentId: 9, quantity: 2, monthlyRentVnd: 25000, productName: 'DHT11' }] }],
}
const engineer = { id: 4, fullName: 'Kỹ sư An', roles: ['FarmEngineer'] }
const admin = { id: 1, fullName: 'Quản trị viên', roles: ['FarmAdministrator'] }
const sensor = { id: 9, publicContentId: 9, title: 'DHT11', sku: 'SENSOR-DHT11',
  measurementsJson: '["air_temperature","air_humidity"]', estimatedMonthlyRentVnd: 25000, availableQuantity: 30 }
const soilSensor = { id: 10, publicContentId: 10, title: 'Cảm biến đất', sku: 'SENSOR-SOIL',
  measurementsJson: '["soil_moisture"]', estimatedMonthlyRentVnd: 18000, availableQuantity: 3 }

test.use({ ignoreHTTPSErrors: true, actionTimeout: 10000 })

async function scenario(page, baseURL, { channel = 'ONLINE', reports = [], actor = engineer } = {}) {
  const state = { reports, actor, saves: 0, failSave: false, workStatus: 'SURVEYING' }
  const origin = new URL(baseURL).origin
  await page.addInitScript(account => {
    if (sessionStorage.getItem('survey-route-test-started')) return
    sessionStorage.setItem('survey-route-test-started', 'true')
    localStorage.setItem('smartfarm.api.session', JSON.stringify({ user: account, accessToken: 'route-test', refreshToken: 'route-test' }))
  }, actor)
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    const request = route.request()
    const method = request.method()
    const latest = state.reports[0]
    const row = { id: 943, customerName: 'Khách kiểm thử', engineerId: engineer.id, engineerName: engineer.fullName,
      status: 'IN_PROGRESS', farmLocation: 'Cần Thơ', cropType: 'Cà phê', channel, history: [],
      onlineReportStatus: latest?.status }
    const isAdmin = actor.id === admin.id
    const forbidden = actor.id !== engineer.id && !isAdmin
    const respond = (data, status = 200) => route.fulfill({ status, json: { success: status === 200, data,
      message: status === 200 ? null : 'Yêu cầu không hợp lệ',
      pagination: ['/api/consultations', '/api/notifications', '/api/farms'].includes(path) ? { totalItems: 0, totalPages: 1 } : undefined } })
    if (path === '/api/auth/me') return respond(actor)
    if (path === '/api/auth/login') return respond({ user: actor, accessToken: 'route-test', refreshToken: 'route-test' })
    if (path === '/api/consultations/943') return forbidden ? respond(null, 403) : respond(row)
    if (path === '/api/consultations/944') return respond(null, 404)
    if (path.endsWith('/site-visit')) return respond({ processingChannel: channel, processingVersion: 2, revision: 1,
      current: channel === 'ON_SITE' ? { channel, workStatus: state.workStatus, reviewStatus: 'APPROVED',
        amountVnd: 0, scheduledAt: '2026-11-28T01:00:00Z', proposedAt: '2026-11-28T01:00:00Z',
        arrivedAt: '2026-11-28T01:00:00Z', surveyStartedAt: '2026-11-28T01:01:00Z',
        arrivalImages: [{ contentType: 'image/png', dataBase64: 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=' }] } : null })
    if (path === '/api/admin/rental-deposit-policies/current') return respond({ id: 1, rateBps: 3000 })
    if (path.endsWith('/rental-catalog')) return respond([sensor, ...farmProducts])
    if (path.endsWith('/inventory/products')) return respond([sensor])
    if (path.endsWith('/online-report')) return respond(isAdmin ? state.reports.filter(item => item.status !== 'Draft') : state.reports)
    if (method === 'PUT' && path.endsWith('/online-report/draft')) {
      state.saves++
      if (state.failSave) return respond(null, 503)
      const payload = request.postDataJSON()
      expect(payload.expectedProcessingVersion).toBe(2)
      expect(payload.expectedVersion).toBe(latest?.version ?? 0)
      const next = { id: latest?.status === 'Draft' ? latest.id : (latest?.id ?? 70) + 1,
        revision: latest?.status === 'Draft' ? latest.revision : (latest?.revision ?? 0) + 1,
        version: (latest?.version ?? 0) + 1, status: 'Draft', engineerName: engineer.fullName,
        content: { ...payload.content, surveyChannel: channel, rentalPlanVersion: 1, draftSavedAt: '2026-11-28T01:01:00Z' } }
      for (const point of next.content.draftEditor?.fieldBoundary?.points ?? []) delete point.id
      state.reports = [next, ...state.reports.filter(item => item.id !== next.id)]
      return respond(next)
    }
    if (path.endsWith('/online-report/submit')) {
      expect(request.postDataJSON().expectedVersion).toBe(latest.version)
      latest.version++
      latest.status = 'Pending'
      latest.submittedAt = '2026-11-28T01:10:00Z'
      if (channel === 'ON_SITE') state.workStatus = 'WAITING_RETURN'
      return respond(latest)
    }
    if (path.endsWith('/online-report/review')) {
      const { approve, note, expectedVersion } = request.postDataJSON()
      expect(expectedVersion).toBe(latest.version)
      state.reviewRequest = { approve, note, expectedVersion }
      latest.version++
      latest.status = approve ? 'Approved' : 'Returned'
      latest.reviewNote = note
      latest.reviewedAt = '2026-11-28T01:20:00Z'
      return respond(latest)
    }
    return respond([])
  })
  return state
}

for (const width of [390, 768, 1440]) {
  test('Installation date and time survive clicking away and reopening the draft at ' + width, async ({ page, baseURL }) => {
    await page.setViewportSize({ width, height: 844 })
    const state = await scenario(page, baseURL)
    await page.goto(edit)
    const input = page.getByLabel('Thời gian lắp đặt mong muốn')
    await page.getByLabel('Nhu cầu giám sát').fill('tư vấn cho tôi')
    await input.evaluate(element => element.scrollIntoView({ block: 'end' }))
    const calendar = page.locator('.online-installation-host .ant-picker-dropdown:visible')
    await input.focus()
    await expect(calendar).toBeInViewport()
    await input.press('Escape')
    await expect(calendar).toBeHidden()
    const picker = page.locator('.online-report-installation-picker')
    await picker.click({ position: { x: (await picker.boundingBox()).width - 18, y: 20 } })
    await expect(calendar).toBeInViewport()
    await calendar.locator('.ant-picker-header-next-btn').click()
    const day = calendar.locator('.ant-picker-cell-in-view[title$="-15"]')
    const date = (await day.getAttribute('title')).split('-').reverse().join('/')
    await day.click()
    const columns = calendar.locator('.ant-picker-time-panel-column')
    await columns.first().getByText('09', { exact: true }).click()
    await columns.last().getByText('30', { exact: true }).click()
    await page.getByLabel('Tên trang trại').click()
    await expect(input).toHaveValue(date + ' 09:30')
    await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
    await expect.poll(() => state.saves).toBe(1)
    await page.reload()
    await expect(input).toHaveValue(date + ' 09:30')
  })
}

for (const channel of ['ONLINE', 'ON_SITE']) {
  test(`tìm địa chỉ trên bản đồ khảo sát ${channel}`, async ({ page, baseURL }) => {
    const zoneBoundary = { type: 'Polygon', coordinates: [[[106.704, 10.722], [106.712, 10.722],
      [106.712, 10.727], [106.704, 10.722]]] }
    const draftContent = { ...content, zones: [{ ...content.zones[0], boundary: zoneBoundary }] }
    const state = await scenario(page, baseURL, { channel, reports: [{
      id: 70, status: 'Draft', revision: 1, version: 1, content: draftContent,
    }] })
    const requests = []
    let releaseStale
    const stale = new Promise(resolve => { releaseStale = resolve })
    const matches = {
      'Ba Đình Hà Nội': { name: 'Ba Đình', address: 'Ba Đình, Hà Nội, Việt Nam',
        latitude: 21.0395, longitude: 105.8364, extent: [105.8265, 21.0506, 105.8501, 21.0282] },
      'ba dinh ha noi': { name: 'Ba Đình', address: 'Ba Đình, Hà Nội, Việt Nam',
        latitude: 21.0395, longitude: 105.8364 },
      'Cần Thơ': { name: 'Cần Thơ', address: 'Cần Thơ, Việt Nam', latitude: 10.03, longitude: 105.78 },
      'Đà Lạt': { name: 'Đà Lạt', address: 'Đà Lạt, Lâm Đồng, Việt Nam', latitude: 11.94, longitude: 108.44 },
    }
    await page.route('**/api/consultation-location/search?*', async route => {
      const query = new URL(route.request().url()).searchParams.get('q')
      requests.push(query)
      if (query === 'Cần Thơ' && requests.filter(value => value === query).length === 2) await stale
      if (query === 'Chưa cấu hình') return route.fulfill({ status: 503, json: { success: false, message: 'Unavailable' } })
      if (query === 'Mất kết nối') return route.abort('internetdisconnected')
      await route.fulfill({ json: { success: true, data: matches[query] ? [matches[query]] : [] } })
    })
    await page.route('**/api/consultation-location/google-maps', route => route.fulfill({
      json: { success: true, data: { latitude: 13, longitude: 106.75 } },
    }))

    await page.setViewportSize({ width: 1440, height: 940 })
    await page.goto(edit)
    await page.getByRole('button', { name: /^2\. Bản đồ và khu vực canh tác/ }).click()
    const map = page.getByRole('region', { name: 'Bản đồ trang trại' }).first()
    const input = map.getByRole('searchbox', { name: 'Tìm địa chỉ' })
    const suggestions = map.getByRole('list', { name: 'Địa chỉ gợi ý' })
    const leaflet = map.locator('.online-report-leaflet')
    await expect(input).toBeVisible()
    await page.context().grantPermissions(['geolocation'], { origin: new URL(baseURL).origin })
    await page.context().setGeolocation({ latitude: 10.731, longitude: 106.711, accuracy: 7 })
    await map.getByRole('button', { name: 'Xác định vị trí hiện tại' }).click()
    await expect(map.getByText(/Vị trí của bạn: 10.731000, 106.711000/)).toBeVisible()
    await expect(leaflet.locator('.online-map-location-marker')).toBeVisible()
    expect(state.saves).toBe(0)
    const initialMap = await leaflet.boundingBox()

    await input.fill('Ba')
    await input.fill('Ba Đình Hà Nội')
    await expect(suggestions.getByRole('button', { name: /Ba Đình/ })).toBeVisible()
    expect(requests).toEqual(['Ba Đình Hà Nội'])
    expect((await leaflet.boundingBox()).height).toBe(initialMap.height)
    await input.press('Escape')
    await expect(suggestions).toHaveCount(0)
    await expect(input).toHaveValue('Ba Đình Hà Nội')

    await input.fill('ba dinh ha noi')
    await input.press('Enter')
    await expect(suggestions.getByRole('button', { name: /Ba Đình/ })).toBeVisible()
    await map.getByRole('button', { name: 'Phóng to', exact: true }).click()
    await expect(suggestions).toHaveCount(0)

    await input.fill('Cần Thơ')
    await expect(suggestions.getByRole('button', { name: /Cần Thơ/ })).toBeVisible()
    await input.press('Enter')
    await expect.poll(() => requests.filter(value => value === 'Cần Thơ').length).toBe(2)
    await expect(map.getByText('Đang tìm địa chỉ…')).toBeVisible()
    await input.fill('Đà Lạt')
    await map.getByRole('button', { name: 'Tìm kiếm', exact: true }).click()
    await expect(suggestions.getByRole('button', { name: /Đà Lạt/ })).toBeVisible()
    releaseStale()
    await expect(suggestions.getByRole('button', { name: /Cần Thơ/ })).toHaveCount(0)

    await input.fill('Ba Đình Hà Nội')
    await suggestions.getByRole('button', { name: /Ba Đình/ }).click()
    await expect(input).toHaveValue(matches['Ba Đình Hà Nội'].address)
    await expect(suggestions).toHaveCount(0)
    const marker = leaflet.locator('.online-map-location-marker')
    await expect(marker).toBeVisible()
    const mapBox = await leaflet.boundingBox()
    const pin = await marker.boundingBox()
    expect(Math.abs(pin.x + pin.width / 2 - mapBox.x - mapBox.width / 2)).toBeLessThan(90)
    expect(Math.abs(pin.y + pin.height / 2 - mapBox.y - mapBox.height / 2)).toBeLessThan(90)
    expect(state.saves).toBe(0)

    await input.fill('zzqxkhongtontai')
    await expect(map.getByText(/Không tìm thấy địa chỉ phù hợp/)).toBeVisible()
    await input.fill('Chưa cấu hình')
    await expect(map.getByText(/Dịch vụ tìm địa chỉ chưa được cấu hình/)).toBeVisible()
    await input.fill('Mất kết nối')
    await expect(map.getByText(/Không thể kết nối đến dịch vụ tìm kiếm/)).toBeVisible()
    await input.fill('https://maps.google.com/?q=13,106.75')
    await input.press('Enter')
    await expect(page.getByText('Đã xác định vị trí từ liên kết Google Maps')).toBeVisible()
    await input.fill('10.25,106.75')
    await input.press('Enter')
    await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
    await expect.poll(() => state.reports[0].content.latitude).toBe(10.25)
    expect(state.reports[0].content.boundary).toEqual(content.boundary)
    expect(state.reports[0].content.verification).toBe(content.verification)
    expect(state.reports[0].content.zones[0].boundary).toEqual(zoneBoundary)
    expect(state.reports[0].content.zones[0].verification).toBe(content.zones[0].verification)
    expect(state.reports[0].content.zones[0].deviceRecommendations[0].quantity).toBe(2)
  })
}

test('tìm địa chỉ giữ nguyên polygon đang vẽ của khảo sát trực tuyến', async ({ page, baseURL }) => {
  const state = await scenario(page, baseURL)
  await page.route('**/api/consultation-location/search?*', route => route.fulfill({
    json: { success: true, data: [{ name: 'Đà Lạt', address: 'Đà Lạt, Việt Nam', latitude: 11.94, longitude: 108.44 }] },
  }))
  await page.setViewportSize({ width: 1440, height: 940 })
  await page.goto(edit)
  await page.getByLabel('Tên trang trại').fill('Vườn bản đồ')
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  const map = page.locator('.online-report-grid .online-report-leaflet').first()
  await expect(page.getByRole('button', { name: 'Định vị trang trại', exact: true })).toBeDisabled()
  await page.context().grantPermissions(['geolocation'], { origin: new URL(baseURL).origin })
  await page.context().setGeolocation({ latitude: 10.72, longitude: 106.7, accuracy: 5 })
  await page.getByRole('button', { name: 'Xác định vị trí hiện tại', exact: true }).click()
  await expect(page.getByText(/Vị trí của bạn: 10.720000, 106.700000/)).toBeVisible()
  await expect(map.locator('.online-map-location-marker')).toBeVisible()
  expect(state.saves).toBe(0)
  await expect(page.getByText('Chế độ trực tuyến không dùng GPS của AE để xác định trang trại.')).toBeVisible()
  await page.getByRole('button', { name: 'Vẽ ranh giới trang trại', exact: true }).click()
  await map.click({ position: { x: 170, y: 155 } })
  await map.click({ position: { x: 250, y: 170 } })
  const save = page.getByRole('button', { name: 'Lưu nháp', exact: true })
  await save.click()
  await expect.poll(() => state.reports[0]?.content.draftEditor?.map?.points.length).toBe(2)
  const originalPoints = state.reports[0].content.draftEditor.map.points
  await page.getByRole('searchbox', { name: 'Tìm địa chỉ' }).fill('Đà Lạt')
  await page.getByRole('list', { name: 'Địa chỉ gợi ý' }).getByRole('button', { name: /Đà Lạt/ }).click()
  await expect(page.getByText('2 điểm', { exact: true })).toBeVisible()
  await save.click()
  await expect.poll(() => state.saves).toBe(2)
  expect(state.reports[0].content.draftEditor.map.points).toEqual(originalPoints)
  await page.reload()
  await expect(page.getByText('2 điểm', { exact: true })).toBeVisible()
})

test('định vị toàn bộ Farm và Zone trên bản đồ chỉnh sửa và xem trước', async ({ page, baseURL }) => {
  const zoneBoundary = { type: 'Polygon', coordinates: [[[106.74, 10.75], [106.75, 10.75],
    [106.75, 10.76], [106.74, 10.75]]] }
  const state = await scenario(page, baseURL, { reports: [{
    id: 70, status: 'Draft', revision: 1, version: 1,
    content: { ...content, zones: [{ ...content.zones[0], boundary: zoneBoundary }] },
  }] })
  await page.setViewportSize({ width: 1440, height: 940 })
  await page.goto(edit)

  const section = page.getByRole('region', { name: 'Bản đồ trang trại' }).first()
  const map = section.locator('.online-report-leaflet')
  const focus = section.getByRole('button', { name: 'Định vị trang trại', exact: true })
  const zoomOut = section.getByRole('button', { name: 'Thu nhỏ', exact: true })
  const fullscreen = section.getByRole('button', { name: 'Mở rộng bản đồ', exact: true })
  const frame = () => map.evaluate(element => {
    const mapBox = element.getBoundingClientRect()
    return [...element.querySelectorAll('[data-report-boundary]')].map(path => {
      const box = path.getBoundingClientRect()
      return {
        left: Math.round(box.left - mapBox.left), top: Math.round(box.top - mapBox.top),
        right: Math.round(mapBox.right - box.right), bottom: Math.round(mapBox.bottom - box.bottom),
        width: Math.round(box.width), height: Math.round(box.height),
      }
    })
  })
  const frameDifference = async fitted => {
    const current = await frame()
    if (current.length !== fitted.length) return Infinity
    return Math.max(...current.flatMap((box, index) =>
      Object.entries(box).map(([edge, position]) => Math.abs(position - fitted[index][edge]))))
  }

  for (const editing of [false, true]) {
    if (editing) await page.getByRole('button', { name: /^2\. Bản đồ và khu vực canh tác/ }).click()
    else await page.getByRole('button', { name: 'Xem bản đồ trang trại', exact: true }).click()
    await expect(section.getByRole('searchbox', { name: 'Tìm địa chỉ' })).toHaveCount(editing ? 1 : 0)
    await expect(focus).toBeEnabled()
    await expect(focus).toHaveAttribute('title', 'Định vị trang trại')
    expect((await zoomOut.boundingBox()).y).toBeLessThan((await focus.boundingBox()).y)
    expect((await focus.boundingBox()).y).toBeLessThan((await fullscreen.boundingBox()).y)
    await focus.focus()
    await focus.press('Enter')
    const fitted = await frame()
    expect(fitted).toHaveLength(2)
    for (const { left, top, right, bottom, width, height } of fitted) {
      expect(Math.min(left, top, right, bottom)).toBeGreaterThanOrEqual(22)
      expect(Math.min(width, height)).toBeGreaterThan(0)
    }

    const zoomTransition = map.locator('.leaflet-zoom-anim')
    await zoomOut.click()
    await expect(zoomTransition).toHaveCount(1)
    await focus.click()
    await expect(zoomTransition).toHaveCount(0)
    await expect.poll(() => frameDifference(fitted)).toBeLessThanOrEqual(2)

    await zoomOut.click()
    await expect.poll(async () => (await frame())[0].width).toBeLessThan(fitted[0].width)
    await expect(zoomTransition).toHaveCount(0)
    await map.scrollIntoViewIfNeeded()
    const beforePan = await frame()
    const box = await map.boundingBox()
    await page.mouse.move(box.x + 90, box.y + 150)
    await page.mouse.down()
    await page.mouse.move(box.x + 235, box.y + 165, { steps: 10 })
    await page.mouse.up()
    await expect.poll(async () => (await frame())[0].left).not.toBe(beforePan[0].left)

    await focus.click()
    await expect.poll(() => frameDifference(fitted)).toBeLessThanOrEqual(2)
    if (!editing) await page.getByRole('dialog', { name: 'Bản đồ trang trại', exact: true })
      .getByRole('button', { name: 'Đóng hộp thoại', exact: true }).click()
  }

  expect(state.saves).toBe(0)
})

test('AE mở route từ card, lưu tại chỗ, khôi phục khi reload và rời trang an toàn', async ({ page, baseURL }) => {
  const state = await scenario(page, baseURL)
  await page.goto(detail)
  await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
  await page.getByRole('link', { name: 'Tạo báo cáo khảo sát' }).click()
  await expect(page).toHaveURL(edit)
  const name = page.getByLabel('Tên trang trại')
  await expect(name).toHaveValue('')
  expect(state.saves).toBe(0)
  await name.fill('Vườn đã lưu')
  await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
  await expect.poll(() => state.saves).toBe(1)
  await expect(page.getByRole('button', { name: 'Lưu nháp', exact: true })).toBeEnabled()
  await expect(page).toHaveURL(edit)
  await page.reload()
  await expect(name).toHaveValue('Vườn đã lưu')
  await name.fill('Vườn mới')
  expect(await page.evaluate(() => window.dispatchEvent(new Event('beforeunload', { cancelable: true })))).toBe(false)
  await page.evaluate(() => history.back())
  const exit = page.getByRole('dialog', { name: 'Bạn có thay đổi chưa được lưu' })
  await expect(exit).toBeVisible()
  await exit.getByRole('button', { name: 'Tiếp tục chỉnh sửa' }).click()
  await expect(name).toHaveValue('Vườn mới')
  await page.getByRole('link', { name: 'Quay lại chi tiết yêu cầu' }).click()
  state.failSave = true
  await exit.getByRole('button', { name: 'Lưu nháp và thoát' }).click()
  await expect(exit.getByRole('alert')).toBeVisible()
  state.failSave = false
  await exit.getByRole('button', { name: 'Lưu nháp và thoát' }).click()
  await expect(page).toHaveURL(surveySection)
  await expect(page.getByText('Bước 1/3')).toBeVisible()
  await page.getByRole('link', { name: 'Tiếp tục lập báo cáo' }).click()
  await expect(name).toHaveValue('Vườn mới')
  await name.fill('Bỏ thay đổi này')
  await page.locator('.app-sidebar').getByRole('link', { name: 'Tư vấn', exact: true }).click()
  await exit.getByRole('button', { name: 'Rời đi không lưu' }).click()
  await expect(page).toHaveURL('/app/consultations')
  await page.evaluate(() => history.back())
  await expect(name).toHaveValue('Vườn mới')
  await page.evaluate(() => history.forward())
  await expect(page).toHaveURL('/app/consultations')
  await page.goto(edit)
  await page.getByRole('button', { name: 'Tài khoản Kỹ sư An, Kỹ sư nông nghiệp', exact: true }).click()
  await page.getByRole('button', { name: 'Đăng xuất' }).click()
  await expect(page).toHaveURL('/dang-nhap')
  await page.goto(edit)
  await expect(page).toHaveURL('/dang-nhap')
  await page.getByLabel('Email').fill('route-test@example.test')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('Test-route-password')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL('/app/dashboard')
  await page.goto(edit)
  await expect(name).toHaveValue('Vườn mới')
})

test('wizard lưu và mở lại polygon đang vẽ và popup Zone trên route riêng', async ({ page, baseURL }, testInfo) => {
  const state = await scenario(page, baseURL)
  await page.route('**/api/consultations/rental-catalog', route =>
    route.fulfill({ json: { success: true, data: [sensor, soilSensor] } }))
  await page.route(url => url.hostname === 'services.arcgisonline.com' && url.pathname.includes('/tile/'), route => route.fulfill({
    contentType: 'image/svg+xml',
    body: '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256"><rect width="256" height="256" fill="#dce7dc"/><path d="M0 0H256V256" fill="none" stroke="#8ca48e"/></svg>',
  }))
  await page.goto(edit)
  await page.getByLabel('Tên trang trại').fill('Vườn bản đồ')
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  const map = page.locator('.online-report-grid .online-report-leaflet').first()
  await expect(map).toBeVisible()
  await expect(map.locator('canvas.leaflet-tile-loaded').first()).toBeVisible()
  for (const width of [1440, 820, 390]) {
    await page.setViewportSize({ width, height: 940 })
    await expect.poll(async () => (await map.boundingBox()).width).toBeGreaterThan(230)
    await expect.poll(() => page.locator('#app-main').evaluate(main => main.scrollWidth - main.clientWidth)).toBeLessThan(2)
    await page.locator('#app-main').evaluate(main => main.scrollTo(0, 0))
    await page.screenshot({ path: testInfo.outputPath('map-' + width + '.png'), animations: 'disabled' })
  }
  await page.setViewportSize({ width: 1440, height: 940 })
  await page.getByRole('button', { name: 'Mở rộng bản đồ' }).click()
  await expect(page.getByRole('button', { name: 'Thu gọn bản đồ' })).toBeVisible()
  await page.getByRole('button', { name: 'Thu gọn bản đồ' }).click()
  await page.getByRole('button', { name: 'Vẽ ranh giới trang trại', exact: true }).click()
  await map.click({ position: { x: 170, y: 155 } })
  await map.click({ position: { x: 250, y: 170 } })
  await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
  await expect.poll(() => state.reports[0]?.content.draftEditor?.map?.points.length).toBe(2)
  await expect(page.getByRole('button', { name: 'Lưu nháp', exact: true })).toBeEnabled()
  await page.reload()
  await expect(page.getByText('2 điểm', { exact: true })).toBeVisible()
  await expect(map.locator('canvas.leaflet-tile-loaded').first()).toBeVisible()
  await map.click({ position: { x: 250, y: 285 } })
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await page.getByRole('button', { name: 'Thêm khu vực', exact: true }).click()
  await page.getByRole('button', { name: 'Tạo khu vực thủ công Áp dụng khi chưa xác định được ranh giới GPS.', exact: true }).click()
  const zone = page.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  await zone.getByRole('textbox', { name: 'Tên khu vực', exact: true }).fill('Zone đang nhập')
  const filter = zone.getByRole('button', { name: 'Lọc thiết bị phù hợp' })
  const measurements = zone.getByRole('group', { name: 'Chức năng đo' })
  const quantity = zone.getByLabel('Số lượng DHT11')
  const duration = zone.getByLabel('Thời hạn thuê dự kiến (tháng)')
  await expect(zone.getByLabel('Số lượng Cảm biến đất')).toBeVisible()
  await filter.click()
  await measurements.getByRole('button', { name: 'Nhiệt độ không khí', exact: true }).click()
  await expect(quantity).toHaveCount(1)
  await expect(quantity).toHaveAttribute('max', '30')
  await expect(zone.getByLabel('Số lượng Cảm biến đất')).toHaveCount(0)
  await quantity.fill('2')
  await duration.fill('6')
  await quantity.fill('31')
  await expect(quantity).toHaveValue('2')
  await filter.click()
  await measurements.getByRole('button', { name: 'Độ ẩm đất', exact: true }).click()
  await expect(quantity).toHaveCount(0)
  await expect(zone.getByLabel('Số lượng Cảm biến đất')).toBeVisible()
  await expect(duration).toHaveValue('6')
  await zone.getByRole('button', { name: 'Bỏ lọc' }).click()
  await expect(quantity).toHaveValue('2')
  await expect(duration).toHaveValue('6')
  await zone.getByRole('button', { name: 'Lưu nháp', exact: true }).click()
  await expect.poll(() => state.reports[0].content.draftEditor?.zone?.name).toBe('Zone đang nhập')
  await expect(zone.getByRole('button', { name: 'Lưu nháp', exact: true })).toBeEnabled()
  await page.reload()
  await expect(zone.getByRole('textbox', { name: 'Tên khu vực', exact: true })).toHaveValue('Zone đang nhập')
  await expect(quantity).toHaveValue('2')
  await expect(duration).toHaveValue('6')
})

test('AE lưu và khôi phục cả điểm GPS chờ và điểm đã xác nhận', async ({ page, context, baseURL }) => {
  await context.grantPermissions(['geolocation'], { origin: new URL(baseURL).origin })
  await context.setGeolocation({ latitude: 10.72, longitude: 106.70, accuracy: 5 })
  const state = await scenario(page, baseURL, { channel: 'ON_SITE' })
  await page.goto(edit)
  await page.getByLabel('Tên trang trại').fill('Vườn GPS')
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Thu thập ranh giới khu vực', exact: true })).toBeDisabled()
  await page.getByRole('button', { name: 'Thu thập ranh giới trang trại', exact: true }).click()
  const choice = page.getByRole('dialog', { name: 'Thu thập ranh giới trang trại' })
  await expect(choice.getByRole('radio', { name: 'Nhập tọa độ thủ công' })).toBeEnabled()
  await choice.getByRole('radio', { name: 'GPS', exact: true }).check()
  await choice.getByRole('button', { name: 'Bắt đầu thu thập' }).click()
  await page.getByRole('button', { name: 'Thu thập tọa độ điểm P1' }).click()
  await page.getByRole('button', { name: 'Xác nhận điểm P1' }).click()
  await context.setGeolocation({ latitude: 10.73, longitude: 106.71, accuracy: 18 })
  await page.getByRole('button', { name: 'Thu thập tọa độ điểm P2' }).click()
  await expect(page.getByText(/Sai số GPS ±18 m/)).toBeVisible()
  const marker = page.locator('.field-pending-marker')
  await marker.scrollIntoViewIfNeeded()
  const box = await marker.boundingBox()
  const x = box.x + box.width / 2
  const y = box.y + box.height / 2
  await page.mouse.move(x, y)
  await page.mouse.down()
  await page.mouse.move(x + 25, y + 12, { steps: 5 })
  await page.mouse.up()
  const save = page.getByRole('button', { name: 'Lưu nháp', exact: true })
  await save.click()
  await expect.poll(() => state.reports[0]?.content.draftEditor?.fieldBoundary?.points.length).toBe(1)
  expect(state.reports[0].content.draftEditor.fieldBoundary.pendingPoint.adjusted).toBe(true)
  await expect(save).toBeEnabled()
  await expect(page.getByText(/Máy chủ chưa lưu đủ/)).toHaveCount(0)
  await page.reload()
  await expect(page.locator('.field-confirmed-marker')).toHaveCount(1)
  await expect(page.getByRole('button', { name: 'Xác nhận điểm P2' })).toBeVisible()
})

for (const channel of ['ONLINE', 'ON_SITE']) {
  test('AE gửi báo cáo và bị khóa chỉnh sửa sau khi gửi · ' + channel, async ({ page, baseURL }) => {
    const state = await scenario(page, baseURL, { channel, reports: [{ id: 71, revision: 1, version: 5, status: 'Draft',
      engineerName: engineer.fullName, content: { ...content, surveyChannel: channel } }] })
    await page.goto(edit)
    await expect(page.locator('p.report-review-total').filter({ hasText: 'Tổng chi phí thuê dự kiến' })).toContainText('600.000')
    await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt', exact: true }).click()
    await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
    await expect(page).toHaveURL(surveySection)
    await expect(page.getByText('Chờ quản trị viên phê duyệt', { exact: true })).toBeVisible()
    if (channel === 'ON_SITE') {
      expect(state.workStatus).toBe('WAITING_RETURN')
      await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
      await expect(page.getByRole('button', { name: 'Bắt đầu quay về' })).toBeVisible()
      await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
    }
    await page.getByRole('link', { name: 'Xem báo cáo', exact: true }).click()
    await expect(page).toHaveURL(detail + '/survey/71')
    await expect(page.getByRole('button', { name: 'Vẽ lại ranh giới trang trại' })).toHaveCount(0)
    await page.goto(edit)
    await expect(page.getByRole('alert')).toContainText('không cho phép chỉnh sửa')
  })
}

test('Admin dùng route xem đúng revision, xử lý legacy hash và trả báo cáo', async ({ page, baseURL, browser }) => {
  const state = await scenario(page, baseURL, { actor: admin, reports: [
    { id: 73, revision: 2, version: 6, status: 'Pending', engineerName: engineer.fullName,
      content: { ...content, surveyChannel: 'ONLINE' },
      surveyChecks: [{ id: 'zone-power', scope: 'Khu cà phê', title: 'Kiểm tra nguồn điện', required: true }] },
    { id: 72, revision: 1, version: 3, status: 'Returned', reviewNote: 'Lý do cũ', engineerName: engineer.fullName,
      content: { ...content, farmName: 'Vườn phiên bản trước', surveyChannel: 'ONLINE' } },
  ] })
  await page.goto(detail + '#report-verify-' + zoneKey)
  await expect(page).toHaveURL(detail + '#report-verify-' + zoneKey)
  await expect(page.locator('#report-verify-' + zoneKey)).toBeInViewport()
  await page.getByRole('button', { name: 'Lịch sử báo cáo', exact: true }).click()
  await page.getByRole('link', { name: 'Phiên bản 1' }).click()
  await expect(page).toHaveURL(detail + '?section=survey&reportId=72')
  await expect(page.getByText('Vườn phiên bản trước', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Phê duyệt báo cáo' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Lịch sử báo cáo', exact: true }).click()
  await page.getByRole('link', { name: 'Phiên bản 2' }).click()
  await page.getByRole('button', { name: 'Trả lại báo cáo', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Trả lại báo cáo', exact: true })
  const reason = 'Kiểm tra lại nguồn điện'
  const olderRevision = structuredClone(state.reports[1])
  await expect(dialog).toBeVisible()
  await dialog.getByRole('textbox', { name: 'Lý do trả lại (bắt buộc)', exact: true }).fill(reason)
  await dialog.getByRole('button', { name: 'Xác nhận trả lại', exact: true }).click()
  await expect(page).toHaveURL(detail + '?section=survey&reportId=73')
  await expect(dialog).toHaveCount(0)
  expect(state.reviewRequest).toEqual({ approve: false, note: reason, expectedVersion: 6 })
  expect(state.reports[0].status).toBe('Returned')
  await page.getByRole('button', { name: 'Khảo sát', exact: true }).click()
  await expect(page.getByText(/^Yêu cầu chỉnh sửa ·/)).toContainText(reason)
  await page.goto(edit)
  await expect(page.getByRole('alert')).toContainText('không có quyền')
  await page.goto(detail + '/survey/999')
  await expect(page.getByRole('alert')).toContainText('Không tìm thấy báo cáo')
  const engineerPage = await browser.newPage({ baseURL, ignoreHTTPSErrors: true })
  try {
    const engineerState = await scenario(engineerPage, baseURL, { reports: state.reports })
    await engineerPage.goto(detail)
    await engineerPage.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
    await expect(engineerPage.getByText('Lý do trả lại · ' + reason, { exact: true })).toBeVisible()
    await engineerPage.getByRole('link', { name: 'Chỉnh sửa báo cáo' }).click()
    await expect(engineerPage).toHaveURL(edit)
    const back = engineerPage.getByRole('button', { name: 'Quay lại chỉnh sửa', exact: true })
    const next = engineerPage.getByRole('button', { name: 'Tiếp tục', exact: true })
    await back.click()
    await back.click()
    await engineerPage.getByLabel('Tên trang trại').fill('Vườn đã chỉnh sửa')
    await next.click()
    await next.click()
    await engineerPage.getByRole('button', { name: 'Gửi quản trị viên phê duyệt', exact: true }).click()
    await engineerPage.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
    await expect(engineerPage).toHaveURL(surveySection)
    expect(engineerState.reports[0]).toMatchObject({
      revision: 3, status: 'Pending', content: { farmName: 'Vườn đã chỉnh sửa' },
    })
    expect(engineerState.reports[1]).toMatchObject({ id: 73, revision: 2, status: 'Returned', reviewNote: reason })
    expect(engineerState.reports[2]).toEqual(olderRevision)
  } finally {
    await engineerPage.close()
  }
})

test('AE không thể mở trực tiếp hồ sơ của AE khác', async ({ page, baseURL }) => {
  await scenario(page, baseURL, { actor: { ...engineer, id: 5 } })
  for (const path of [edit, detail + '/survey/71']) {
    await page.goto(path)
    await expect(page.getByRole('alert')).toContainText('không có quyền')
  }
})

test('AE gửi lại thành revision mới, Admin duyệt và AE chỉ được xem', async ({ page, browser, baseURL }) => {
  const previous = { id: 75, revision: 1, version: 3, status: 'Returned', reviewNote: 'Bổ sung thông tin',
    engineerName: engineer.fullName, content: { ...content, surveyChannel: 'ONLINE' } }
  const state = await scenario(page, baseURL, { reports: [previous] })
  await page.goto(detail)
  await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
  await page.getByRole('link', { name: 'Chỉnh sửa báo cáo' }).click()
  await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt', exact: true }).click()
  await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
  await expect(page).toHaveURL(surveySection)
  expect(state.reports.map(row => [row.id, row.status])).toEqual([[76, 'Pending'], [75, 'Returned']])

  const adminPage = await browser.newPage({ baseURL, ignoreHTTPSErrors: true })
  try {
    const adminState = await scenario(adminPage, baseURL, { reports: state.reports, actor: admin })
    await adminPage.goto(detail)
    await adminPage.getByRole('button', { name: 'Khảo sát', exact: true }).click()
    await expect(adminPage.getByText('Báo cáo #76 · Phiên bản 2', { exact: true })).toBeVisible()
    await adminPage.getByRole('button', { name: 'Phê duyệt báo cáo' }).click()
    const approval = adminPage.getByRole('dialog', { name: 'Xác nhận phê duyệt' })
    await approval.getByRole('button', { name: 'Xác nhận', exact: true }).click()
    await expect(approval).toHaveCount(0)
    await expect(adminPage).toHaveURL(surveySection)
    expect(adminState.reports[0].status).toBe('Approved')
  } finally {
    await adminPage.close().catch(() => {})
  }
  await page.reload()
  await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
  await expect(page.getByText('Đã phê duyệt', { exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Chỉnh sửa báo cáo' })).toHaveCount(0)
  await page.goto(edit)
  await expect(page.getByRole('alert')).toContainText('không cho phép chỉnh sửa')
})
