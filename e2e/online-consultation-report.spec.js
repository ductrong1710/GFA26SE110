import { expect, test } from '@playwright/test'

const farmProducts = [
  { id: 91, title: 'UAV kiểm thử', sku: 'UAV-TEST', deploymentRole: 'UAV', revision: 1,
    estimatedMonthlyRentVnd: 100000, availableQuantity: 2 },
  { id: 92, title: 'Bộ thu trên thiết bị bay kiểm thử', sku: 'UAV-GATEWAY-TEST', deploymentRole: 'UAV_GATEWAY', revision: 1,
    estimatedMonthlyRentVnd: 50000, availableQuantity: 2 },
]

test.use({ actionTimeout: 10000, ignoreHTTPSErrors: true })

test('collects, edits and reviews confirmed boundaries on the survey route', async ({ page, context, baseURL }) => {
  const origin = new URL(baseURL).origin
  const user = { id: 4, fullName: 'AE kiểm thử', roles: ['FarmEngineer'] }
  let draft
  await context.grantPermissions(['geolocation'], { origin })
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/draft')) {
      const { content, expectedVersion } = route.request().postDataJSON()
      draft = { id: 150, revision: 1, status: 'Draft', version: expectedVersion + 1, content }
    }
    if (path.endsWith('/submit')) draft = { ...draft, status: 'Pending', version: draft.version + 1 }
    const data = /\/(draft|submit)$/.test(path) ? draft : path.endsWith('/online-report') ? (draft ? [draft] : [])
      : path === '/api/auth/me' ? user
      : path.endsWith('/rental-catalog') ? [{ id: 9, title: 'DHT11', measurementsJson: '["air_humidity"]',
        inventoryDeviceTypeId: 4, availableQuantity: 2, estimatedMonthlyRentVnd: 12000 }, ...farmProducts]
      : path.endsWith('/site-visit') ? { channel: 'ON_SITE', revision: 1, current: {
        workStatus: 'SURVEYING', reviewStatus: 'APPROVED', amountVnd: 0, scheduledAt: '2026-11-28T01:00:00Z',
        arrivedAt: '2026-11-28T01:00:00Z', surveyStartedAt: '2026-11-28T01:01:00Z',
        arrivalImages: [{ contentType: 'image/png', dataBase64: 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=' }],
      } }
      : path === '/api/consultations/945' ? { id: 945, engineerId: 4, status: 'IN_PROGRESS', farmLocation: 'Cần Thơ', history: [] } : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.setViewportSize({ width: 1920, height: 1080 })
  await page.goto('/app/consultations/945/survey/edit')
  const button = name => page.getByRole('button', { name, exact: true })
  const finish = () => button('Hoàn tất ranh giới').click()
  const controls = page.locator('.field-boundary-controls')
  const map = page.locator('.online-report-grid > .online-report-map .online-report-leaflet')
  const marker = name => map.locator('.field-confirmed-marker').filter({ hasText: name })
  const editor = page.getByRole('region', { name: 'Thu thập tọa độ thực địa' })
  const zoneDialog = page.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  await page.getByLabel('Tên trang trại').fill('Vườn kiểm thử')
  await button('Tiếp tục').click()
  const farmAction = 'Thu thập ranh giới trang trại'
  const zoneAction = 'Thu thập ranh giới khu vực'
  const start = async (action, target, method = 'MANUAL') => {
    await button(action).click()
    const choice = page.getByRole('dialog', { name: /^Thu thập ranh giới/ })
    await expect(editor).toHaveCount(0)
    if (target) {
      await choice.getByLabel('Đối tượng thu thập').selectOption({ label: target })
      await expect(choice).toHaveAccessibleName('Thu thập ranh giới ' + target)
    }
    await choice.getByRole('radio', { name: method === 'GPS' ? 'GPS' : 'Nhập tọa độ thủ công' }).check()
    await expect(editor).toHaveCount(0)
    await choice.getByRole('button', { name: 'Bắt đầu thu thập' }).click()
  }
  const addManual = async (points) => {
    for (const [lng, lat] of points) {
      await editor.getByLabel('Kinh độ', { exact: true }).fill(String(lng))
      await editor.getByLabel('Vĩ độ', { exact: true }).fill(String(lat))
      await editor.getByLabel('Nguồn đo hoặc giải trình').fill('Nguồn kiểm thử')
      await editor.getByLabel('Xác nhận nguồn tọa độ nhập thủ công').check()
      await button('Thêm tọa độ').click()
    }
  }
  const preview = map.locator('.boundary-point-preview')
  const expectSegments = count => expect.poll(async () =>
    (await preview.getAttribute('d'))?.match(/L/g)?.length ?? 0).toBe(count)
  const moveP3 = async () => {
    const point = marker('P3')
    await point.scrollIntoViewIfNeeded()
    const bounds = await point.boundingBox()
    const x = bounds.x + bounds.width / 2
    const y = bounds.y + bounds.height / 2
    await page.mouse.move(x, y)
    await page.mouse.down()
    await page.mouse.move(x + 13, y + 9, { steps: 4 })
    await page.mouse.up()
  }
  await start(farmAction)
  await addManual([[106.803,10.776]])
  await expectSegments(0)
  await addManual([[106.807,10.776]])
  await expectSegments(1)
  await context.setGeolocation({ latitude: 10.779, longitude: 106.807, accuracy: 5 })
  await button('Thu thập tọa độ điểm P3').click()
  await expect(button('Hoàn tất ranh giới')).toBeDisabled()
  await button('Xác nhận điểm P3').click()
  await expectSegments(2)
  await expect(preview).toHaveAttribute('fill', 'none')
  await expect(editor.getByText(/Diện tích tạm tính/)).toBeVisible()
  await button('Lưu nháp').click()
  await expect.poll(() => draft?.content.draftEditor?.fieldBoundary?.points.length).toBe(3)
  expect(draft.content.boundary).toBeNull()
  await page.reload()
  await expectSegments(2)
  await addManual([[106.809,10.777]])
  await expectSegments(3)
  await finish()
  await expect(editor.getByText('Trang trại · 4 điểm')).toBeVisible()
  await button('Hoàn tác điểm cuối').click()
  await expectSegments(2)
  await addManual([[106.805,10.780]])
  await expectSegments(3)
  await addManual([[106.803,10.779]])
  await expectSegments(4)
  await moveP3()
  await expectSegments(4)
  await expect(marker('P4')).toHaveCount(1)
  await expect(marker('P5')).toHaveCount(1)
  await expect(button('Lưu ranh giới')).toHaveCount(0)
  await button('Lưu nháp').click()
  await expect.poll(() => draft?.content.draftEditor?.fieldBoundary?.points.length).toBe(5)
  expect(draft.content.draftEditor.fieldBoundary.points[2]).toMatchObject({
    source: 'GPS', adjusted: true, originalLatitude: 10.779, originalLongitude: 106.807, gpsAccuracy: 5,
  })
  await button('Hủy thu thập').click()
  await expect(preview).toHaveCount(0)
  await start(farmAction)
  await addManual([[105,10],[106,10],[106,11],[105.5,11.1],[105,11]])
  await finish()
  await expect(controls.getByRole('button')).toHaveText([farmAction, zoneAction])
  const farmList = page.locator('.online-zone-farm').getByText('Xem danh sách điểm (5 điểm)')
  await farmList.click()
  await expect(page.locator('.online-zone-farm tbody tr')).toHaveCount(5)
  await expect(editor).toHaveCount(0)

  const dragP3 = async () => {
    await moveP3()
    await expect(marker('P4')).toHaveCount(1)
    await expect(marker('P5')).toHaveCount(1)
    await expect(zoneDialog).toHaveCount(0)
    await expect(button('Lưu ranh giới')).toBeVisible()
  }
  await dragP3()
  await button('Hủy thay đổi').click()
  await expect(page.locator('.online-zone-farm tbody tr').nth(2)).toContainText('P311106')
  await dragP3()
  await button('Lưu ranh giới').click()

  await start(zoneAction, null, 'GPS')
  for (const [index, [longitude, latitude]] of [[105.12,10.12],[105.30,10.12],[105.12,10.30]].entries()) {
    await context.setGeolocation({ longitude, latitude, accuracy: 5 })
    await button('Thu thập tọa độ điểm P' + (index + 1)).click()
    await button('Xác nhận điểm P' + (index + 1)).click()
  }
  await expect(zoneDialog).toHaveCount(0)
  await finish()
  await zoneDialog.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await button('Tiếp tục chỉnh sửa khu vực').click()
  await expect(zoneDialog.getByRole('textbox', { name: 'Tên khu vực', exact: true })).toHaveValue('Zone A')
  await expect(zoneDialog.getByRole('checkbox', { name: 'Địa hình', exact: true })).toHaveCount(0)
  await expect(zoneDialog.getByRole('textbox', { name: 'Địa hình', exact: true })).toHaveCount(0)
  const description = zoneDialog.getByLabel('Mô tả khu vực')
  await expect(description).toHaveAttribute('placeholder', 'Ví dụ: Khu phía bắc, địa hình dốc nhẹ, gần đường nội bộ và mương nước.')
  const growth = zoneDialog.getByLabel('Tuổi cây hoặc giai đoạn sinh trưởng')
  expect((await growth.boundingBox()).width).toBeCloseTo((await description.boundingBox()).width)
  await description.fill('Gần đường nội bộ.')
  await zoneDialog.getByLabel('Ghi chú kỹ thuật').fill('Kiểm tra vị trí lắp đặt.')
  await zoneDialog.getByRole('button', { name: 'Lọc thiết bị phù hợp' }).click()
  await zoneDialog.locator('[popover]').getByRole('button', { name: 'Độ ẩm không khí' }).click()
  await zoneDialog.getByLabel('Số lượng DHT11').fill('1')
  await zoneDialog.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
  await button('Lưu khu vực').click()
  await expect(controls.getByRole('button')).toHaveText([farmAction, zoneAction])

  await button(zoneAction).click()
  const choice = page.getByRole('dialog', { name: /^Thu thập ranh giới/ })
  await choice.getByLabel('Đối tượng thu thập').selectOption({ label: 'Zone A' })
  await expect(choice).toHaveAccessibleName('Thu thập ranh giới Zone A')
  const gps = choice.getByRole('radio', { name: 'GPS' })
  const manual = choice.getByRole('radio', { name: 'Nhập tọa độ thủ công' })
  await expect(gps).toBeChecked()
  await choice.getByText('Nhập các điểm ranh giới').click()
  await expect(manual).toBeChecked()
  await manual.press('ArrowLeft')
  await expect(gps).toBeChecked()
  await expect(editor).toHaveCount(0)
  await choice.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await button(zoneAction).click()
  await expect(gps).toBeChecked()
  await expect(choice.getByLabel('Đối tượng thu thập')).toHaveValue('')
  const cards = choice.locator('.boundary-method-card')
  const desktopGps = await cards.nth(0).boundingBox()
  const desktopManual = await cards.nth(1).boundingBox()
  expect(desktopGps.width).toBeCloseTo(desktopManual.width)
  expect(desktopGps.height).toBeCloseTo(desktopManual.height)
  expect(desktopGps.y).toBeCloseTo(desktopManual.y)
  await page.setViewportSize({ width: 375, height: 700 })
  const gpsCard = await cards.nth(0).boundingBox()
  const manualCard = await cards.nth(1).boundingBox()
  expect(gpsCard.width).toBeCloseTo(manualCard.width)
  expect(manualCard.y).toBeGreaterThan(gpsCard.y)
  expect(await choice.evaluate(dialog => dialog.scrollWidth <= dialog.clientWidth)).toBe(true)
  await choice.getByRole('button', { name: 'Hủy', exact: true }).click()
  await expect(editor).toHaveCount(0)
  await page.setViewportSize({ width: 1920, height: 1080 })

  await button('Vẽ ranh giới khu vực canh tác').click()
  await button('Vẽ khu vực mới').click()
  const bounds = await map.boundingBox()
  for (const [x, y] of [[.55,.40],[.61,.40],[.58,.45]]) {
    await map.click({ position: { x: Math.floor(bounds.width * x), y: Math.floor(bounds.height * y) } })
  }
  await finish()
  await zoneDialog.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('7')
  await button('Lưu khu vực').click()
  await expect(controls.getByRole('button')).toHaveText([farmAction, zoneAction])
  await start(zoneAction, 'Zone B', 'GPS')
  await expect(editor.getByText('Zone B · 3 điểm', { exact: true })).toBeVisible()
  const zonePolygon = map.locator('[data-report-boundary]').last()
  await expect(zonePolygon).toHaveAttribute('fill-opacity', '0')
  await context.setGeolocation({ latitude: 10.6, longitude: 105.6, accuracy: 5 })
  await button('Thu thập tọa độ điểm P4').click()
  await expect(button('Xác nhận điểm P4')).toBeVisible()
  await button('Hủy thu thập').click()
  await expect(zonePolygon).not.toHaveAttribute('fill-opacity', '0')

  await button('Lưu nháp').click()
  await expect.poll(() => draft?.content.zones.length).toBe(2)
  expect(draft.content.fieldPoints[2]).toMatchObject({ source: 'MANUAL', adjusted: true, originalLatitude: 11, originalLongitude: 106 })
  const farmRing = draft.content.boundary.coordinates[0]
  expect(farmRing).toHaveLength(6)
  expect(farmRing.at(-1)).toEqual(farmRing[0])
  expect(draft.content.zones[0].fieldPoints.map(point => point.sequence)).toEqual([1, 2, 3])
  expect(draft.content.zones[0].fieldPoints[0]).toMatchObject({ source: 'GPS', accuracy: 5, longitude: 105.12, latitude: 10.12 })
  expect(draft.content.zones[1]).toMatchObject({ fieldPoints: null, boundaryMethod: 'DRAWN' })
  expect(draft.content.zones[1].boundary.coordinates[0]).toHaveLength(4)
  expect(draft.content.zones[0]).toMatchObject({ description: 'Gần đường nội bộ.' })
  expect(draft.content.zones[0].terrain).toBeUndefined()
  const surveyDetails = { crop: 'Mít', growth: 'Trưởng thành', cropCondition: 'Tốt', power: 'GRID', notes: 'Không có' }
  draft = { ...draft, content: { ...draft.content, crop: 'Mít', description: 'Khảo sát', monitoringNeeds: 'Độ ẩm',
    declaredArea: 1, requestedInstallationAt: '2099-01-01T00:00:00Z', zones: [
      { ...draft.content.zones[0], ...surveyDetails, terrain: 'Địa hình đã lưu từ bản cũ' },
      { ...draft.content.zones[1], ...surveyDetails, description: 'Zone B',
        deviceRecommendations: draft.content.zones[0].deviceRecommendations },
    ],
  } }
  await page.reload()
  await page.locator('.online-zone-row').filter({ hasText: 'Zone A' }).click()
  await page.locator('.online-zone-actions').getByRole('button', { name: 'Chỉnh sửa thông tin' }).click()
  const editedDescription = page.getByRole('dialog', { name: 'Chỉnh sửa thông tin khu vực' }).getByLabel('Mô tả khu vực')
  await expect(editedDescription).toHaveValue('Gần đường nội bộ.')
  await expect(page.getByLabel('Số lượng DHT11')).toHaveValue('1')
  await editedDescription.fill('Gần đường nội bộ và mương nước.')
  await button('Lưu khu vực').click()
  await button('Lưu nháp').click()
  await expect.poll(() => draft.content.zones[0].description).toBe('Gần đường nội bộ và mương nước.')
  expect(draft.content.zones[0].terrain).toBe('Địa hình đã lưu từ bản cũ')
  await button('Tiếp tục').click()
  await button('Xem bản đồ trang trại').click()
  const farmPreview = page.getByRole('dialog', { name: 'Bản đồ trang trại', exact: true })
  await farmPreview.getByText('Tọa độ · Trang trại (5 điểm)', { exact: true }).click()
  await expect(farmPreview.locator('.boundary-point-list tbody tr')).toHaveCount(5)
  await farmPreview.getByRole('button', { name: 'Đóng hộp thoại', exact: true }).click()
  for (const name of ['Zone A', 'Zone B']) {
    await button('Xem chi tiết · ' + name).click()
    const preview = page.getByRole('dialog').filter({ has: page.getByRole('heading', { name: new RegExp('^' + name + ' ') }) })
    await preview.getByText('Tọa độ ranh giới (3 điểm)', { exact: true }).click()
    await expect(preview.locator('.boundary-point-list tbody tr')).toHaveCount(3)
    await expect(preview.locator('input')).toHaveCount(0)
    await preview.getByRole('button', { name: 'Đóng hộp thoại', exact: true }).click()
  }
  await button('Gửi quản trị viên phê duyệt').click()
  await button('Xác nhận gửi báo cáo').click()
  await expect.poll(() => draft.status).toBe('Pending')
})

test('restores unfinished map vertices and an unconfirmed zone from the same draft', async ({ page, baseURL }) => {
  const user = { id: 4, fullName: 'AE kiểm thử', roles: ['FarmEngineer'] }
  const row = { id: 943, status: 'IN_PROGRESS', engineerId: user.id, channel: 'ONLINE', farmLocation: 'Đồng Nai', history: [] }
  const sensor = { id: 9, title: 'DHT11', sku: 'SENSOR-DHT11', measurementsJson: '["air_temperature","AIR_HUMIDITY","TEMPERATURE"," "]',
    estimatedMonthlyRentVnd: 25000, availableQuantity: 30 }
  const ph = { id: 10, title: 'Cảm biến pH', sku: 'SENSOR-PH', measurementsJson: '["Độ pH"]',
    estimatedMonthlyRentVnd: 30000, availableQuantity: 10 }
  let catalog = [sensor]
  let rejectCatalog = false
  await page.clock.install()
  let draft
  let rejectSave = false
  let omitWorkspace = false
  const saves = []
  await page.addInitScript(user => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user, accessToken: 'test', refreshToken: 'test' })), user)
  const origin = new URL(baseURL).origin
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/rental-catalog') && rejectCatalog)
      return route.fulfill({ status: 503, json: { success: false, message: 'Tải danh mục thất bại' } })
    if (path.endsWith('/draft')) {
      if (rejectSave) return route.fulfill({ status: 503, json: { success: false, message: 'Lưu thất bại' } })
      const { expectedVersion, content } = route.request().postDataJSON()
      saves.push(expectedVersion)
      if (omitWorkspace) delete content.draftEditor
      draft = { id: 150, revision: 1, status: 'Draft', version: expectedVersion + 1, content }
    }
    const data = path.endsWith('/draft') ? draft : path.endsWith('/online-report') ? draft ? [draft] : []
      : path === '/api/auth/refresh' ? { user, accessToken: 'test', refreshToken: 'test' }
        : path === '/api/auth/me' ? user : path.endsWith('/site-visit') ? { channel: 'ONLINE', revision: 0 }
        : path === '/api/consultations/943' ? row : path.endsWith('/rental-catalog') ? catalog : []
    const pagination = ['/api/notifications', '/api/farms'].includes(path) ? { totalPages: 1, totalItems: 0 } : undefined
    return route.fulfill({ json: { success: true, data, pagination } })
  })
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.goto('/app/consultations/943/survey/edit')
  await page.setViewportSize({ width: 1920, height: 1080 })
  await page.getByLabel('Tên trang trại').fill('Vườn kiểm thử')
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  const map = page.locator('.online-report-grid > .online-report-map .online-report-leaflet')
  await page.getByRole('button', { name: 'Vẽ ranh giới trang trại' }).click()
  await map.click({ position: { x: 90, y: 110 } })
  await map.click({ position: { x: 240, y: 140 } })
  const toolbar = page.locator('.online-map-drawing')
  const assertToolbarBelowMap = async () => {
    const frame = await map.boundingBox()
    const controls = await toolbar.boundingBox()
    expect(controls.y).toBeGreaterThanOrEqual(frame.y + frame.height)
    const buttons = await toolbar.getByRole('button').all()
    const positions = await Promise.all(buttons.map(button => button.boundingBox()))
    expect(new Set(positions.map(position => position.y)).size).toBe(1)
  }
  await assertToolbarBelowMap()
  const save = page.getByRole('button', { name: 'Lưu nháp', exact: true })
  await expect(save).toHaveCount(1)
  await expect(page.locator('.online-report > header').getByRole('button', { name: 'Lưu nháp', exact: true })).toBeEnabled()
  await page.getByRole('button', { name: 'Mở rộng bản đồ' }).click()
  await assertToolbarBelowMap()
  await expect(toolbar.getByRole('button', { name: 'Hủy vẽ' })).toBeInViewport()
  await page.getByRole('button', { name: 'Thu gọn bản đồ' }).click()
  await save.click()
  await expect.poll(() => draft?.version).toBe(1)
  expect(draft.content.boundary).toBeNull()
  expect(draft.content.draftEditor.map.points).toHaveLength(2)
  await page.reload()
  await expect(page.getByText('2 điểm', { exact: true })).toBeVisible()
  await map.click({ position: { x: 240, y: 310 } })
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await page.getByRole('button', { name: 'Thêm khu vực', exact: true }).click()
  await page.getByRole('dialog', { name: 'Thêm khu vực', exact: true })
    .getByRole('button', { name: 'Tạo khu vực thủ công Áp dụng khi chưa xác định được ranh giới GPS.', exact: true }).click()
  const zone = page.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  await zone.getByRole('textbox', { name: 'Tên khu vực', exact: true }).fill('Khu vực đang nhập')
  const filter = zone.getByRole('button', { name: 'Lọc thiết bị phù hợp' })
  const options = zone.locator('[popover]')
  await expect(options).toBeHidden()
  await filter.click()
  await expect(options).toBeInViewport({ ratio: 1 })
  await expect(options.getByRole('button')).toHaveCount(3)
  await options.getByRole('button', { name: 'Nhiệt độ không khí' }).click()
  await expect(options).toBeHidden()
  await zone.getByLabel('Số lượng DHT11').fill('6')
  await filter.click()
  await options.getByRole('button', { name: 'Độ ẩm không khí' }).click()
  await expect(zone.getByLabel('Số lượng DHT11')).toHaveValue('6')
  await expect(zone.getByLabel('Số lượng Cảm biến pH')).toHaveCount(0)
  catalog = [sensor, ph]
  await page.clock.fastForward(30_000)
  await filter.click()
  await expect(options.getByRole('button')).toHaveCount(4)
  await options.getByRole('button', { name: 'Độ pH' }).click()
  await expect(zone.getByText('Đang lọc Độ pH')).toBeVisible()
  await expect(zone.getByLabel('Số lượng DHT11')).toHaveCount(0)
  await expect(zone.getByText(/6 thiết bị · 150.000/)).toBeVisible()
  catalog = [{ ...sensor, availableQuantity: 4, estimatedMonthlyRentVnd: 30000 }, ph]
  await page.clock.fastForward(30_000)
  await expect(zone.getByText(/Bỏ lọc để kiểm tra/)).toBeVisible()
  await zone.getByRole('button', { name: 'Bỏ lọc' }).click()
  await expect(zone.getByText(/Giảm số lượng để phù hợp/)).toBeVisible()
  await expect(zone.getByLabel('Số lượng DHT11')).toHaveValue('6')
  await zone.getByRole('button', { name: 'Dùng giá mới' }).click()
  await expect(zone.getByText(/6 thiết bị · 180.000/)).toBeVisible()
  await filter.click()
  await options.getByRole('button', { name: 'Độ pH', exact: true }).click()
  catalog = [ph]
  await page.clock.fastForward(30_000)
  await expect(zone.getByRole('button', { name: 'Bỏ thiết bị' })).toBeVisible()
  await expect(zone.getByText('Đang lọc Độ pH')).toBeVisible()
  rejectCatalog = true
  await page.clock.fastForward(30_000)
  await expect(zone.getByText('Không thể hoàn tất yêu cầu. Vui lòng thử lại.')).toBeVisible()
  await expect(zone.getByRole('button', { name: 'Bỏ thiết bị' })).toHaveCount(0)
  await expect(zone.getByText('Đang lọc Độ pH')).toBeVisible()
  rejectCatalog = false
  catalog = []
  await zone.getByRole('button', { name: 'Thử lại' }).click()
  await expect(zone.getByRole('button', { name: 'Bỏ thiết bị' })).toBeVisible()
  await expect(zone.getByText(/6 thiết bị · 180.000/)).toBeVisible()
  await filter.click()
  await expect(options.getByRole('button')).toHaveCount(1)
  await options.getByRole('button', { name: 'Tất cả' }).click()
  catalog = [{ ...sensor, estimatedMonthlyRentVnd: 30000 }, { ...ph, measurementsJson: '"Độ pH"' }]
  await page.clock.fastForward(30_000)
  await filter.click()
  await options.getByRole('button', { name: 'Độ pH' }).click()
  catalog = [{ ...sensor, estimatedMonthlyRentVnd: 30000 }]
  await page.clock.fastForward(30_000)
  await expect(zone.getByLabel('Số lượng DHT11')).toHaveValue('6')
  await expect(zone.getByText('Đang lọc Độ pH')).toHaveCount(0)
  await filter.click()
  await options.getByRole('button', { name: 'Nhiệt độ không khí' }).click()
  await zone.getByRole('button', { name: 'Bỏ lọc' }).click()
  await expect(zone.getByLabel('Số lượng DHT11')).toHaveValue('6')
  await expect(zone.getByRole('button', { name: /Lưu nháp/ })).toHaveCount(1)
  for (const [width, height, count] of [[360, 800, 50], [390, 844, 50], [768, 1024, 20], [1366, 768, 1]]) {
    const names = Array.from({ length: count }, (_, index) => 'Chức năng thử ' + (index + 1))
    names[names.length - 1] += ' với tên dài để kiểm tra cách xuống dòng trong danh sách chức năng đo'
    catalog = [{ ...sensor, estimatedMonthlyRentVnd: 30000, measurementsJson: JSON.stringify([...names, names[0]]) }]
    await page.clock.fastForward(30_000)
    await page.setViewportSize({ width, height })
    await filter.click()
    await expect(options.getByRole('button')).toHaveCount(count + 1)
    await expect(filter).toBeInViewport({ ratio: 1 })
    await expect(options).toBeInViewport({ ratio: 1 })
    expect(await options.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true)
    for (const name of new Set([names[0], names[Math.floor(count / 2)], names.at(-1)])) {
      await options.getByRole('button', { name, exact: true }).click()
      await expect(options).toBeHidden()
      await expect(zone.getByLabel('Số lượng DHT11')).toHaveValue('6')
      await expect(zone.getByText(/6 thiết bị · 180.000/)).toBeVisible()
      await filter.click()
    }
    await options.getByRole('button', { name: 'Tất cả', exact: true }).focus()
    await page.keyboard.press('Escape')
    await expect(options).toBeHidden()
    await zone.getByRole('button', { name: 'Bỏ lọc' }).click()
    await expect(zone.getByRole('button', { name: 'Lưu khu vực', exact: true })).toBeVisible()
  }
  await page.setViewportSize({ width: 1920, height: 1080 })
  await zone.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  const reopenZone = page.getByRole('button', { name: 'Tiếp tục chỉnh sửa khu vực' })
  rejectSave = true
  await save.click()
  await expect(page.locator('.online-report').getByRole('alert')).toBeVisible()
  await reopenZone.click()
  await expect(zone.getByRole('textbox', { name: 'Tên khu vực', exact: true })).toHaveValue('Khu vực đang nhập')
  await expect(zone.getByLabel('Số lượng DHT11')).toHaveValue('6')
  await zone.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  rejectSave = false
  omitWorkspace = true
  await save.click()
  await expect(page.locator('.online-report').getByRole('alert')).toContainText('Máy chủ chưa lưu đủ')
  omitWorkspace = false
  await save.click()
  await expect.poll(() => draft?.version).toBe(3)
  expect(draft.content.zones).toEqual([])
  expect(draft.content.draftEditor.zone.name).toBe('Khu vực đang nhập')
  expect(draft.content.draftEditor.zone.deviceRecommendations[0].quantity).toBe(6)
  await page.reload()
  await reopenZone.click()
  await expect(zone.getByRole('textbox', { name: 'Tên khu vực', exact: true })).toHaveValue('Khu vực đang nhập')
  await expect(zone.getByLabel('Số lượng DHT11')).toHaveValue('6')
  expect(saves).toEqual([0, 1, 2])
})

test('Admin reviews the selected snapshot with read-only geometry and rental prices', async ({ page, baseURL }) => {
  const origin = new URL(baseURL).origin
  const user = { id: 1, fullName: 'Quản trị viên', roles: ['FarmAdministrator'] }
  const row = { id: 42, engineerId: 4, status: 'IN_PROGRESS', channel: 'ONLINE', farmArea: 5, history: [],
    customerName: 'Khách hàng A', farmLocation: 'Cần Thơ' }
  const polygon = (x, y, side) => ({ type: 'Polygon', coordinates: [[
    [x, y], [x + side, y], [x, y + side], [x, y],
  ]] })
  const history = { id: 12, revision: 1, version: 3, status: 'Returned', engineerId: 4, content: {
    farmName: 'Phiên bản 1', surveyChannel: 'ONLINE', address: 'Cần Thơ', declaredArea: 0.4, areaUnit: 'ha',
    verification: 'CUSTOMER', boundary: polygon(105, 10, 0.01), zones: [
      { key: 'zone-a', name: 'Zone A lịch sử', boundary: polygon(105.001, 10.001, 0.002), fieldPoints: null,
        power: 'UNKNOWN', terrain: 'Dốc về phía mương', notes: 'Đối chiếu mương tưới', rentalMonths: 3,
        deviceRecommendations: [{ publicContentId: 5, productName: 'Cảm biến snapshot', sku: 'S5', quantity: 2, monthlyRentVnd: 10000 }] },
      { key: 'zone-b', name: 'Zone B lịch sử', boundary: polygon(105.004, 10.001, 0.002), fieldPoints: null,
        power: 'GRID', rentalMonths: 6,
        deviceRecommendations: [{ publicContentId: 5, productName: 'Cảm biến snapshot', sku: 'S5', quantity: 1, monthlyRentVnd: 10000 }] },
    ],
  } }
  let latest = { ...history, id: 13, revision: 2, status: 'Pending', content: {
    ...history.content, farmName: 'Phiên bản 2', zones: [{ ...history.content.zones[0], name: 'Zone mới',
      terrain: null, description: 'Gần mương nước.', estimatedRentalTotalVnd: 60000,
      cropFlexSnapshot: { packageCode: 'STANDARD', policyVersionId: 1, policyVersionCode: 'CROPFLEX-1',
        packageRateBps: 1000, supportRateBps: 5000, supportMultiplier: 3, enrollmentFeeVnd: 6000,
        rentalBaseVnd: 60000, supportLimitVnd: 18000, zoneTotalVnd: 66000 } }],
  } }
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), route => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/review')) latest = { ...latest, status: 'Approved', version: 4 }
    const data = path.endsWith('/review') ? latest : path.endsWith('/online-report') ? [latest, history]
      : path.endsWith('/rental-deposit-policies/current') ? { id: 1, rateBps: 3000 }
      : path === '/api/consultations/42' ? row : path === '/api/auth/me' ? user : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.goto('/app/consultations/42/survey/12')
  await expect(page.getByText('Phiên bản 1', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Thông tin khu vực', exact: true }).click()
  await expect(page.getByText('Tọa độ · Zone A lịch sử (3 điểm)', { exact: true })).toBeVisible()
  const map = page.locator('.report-review .online-report-leaflet')
  const zoneB = map.locator('[data-report-boundary="zone-b"]')
  const zoneBounds = await zoneB.boundingBox()
  await zoneB.click({ position: { x: zoneBounds.width * 0.25, y: zoneBounds.height * 0.75 } })
  const zoneCoordinates = page.getByText('Tọa độ · Zone B lịch sử (3 điểm)', { exact: true })
  await expect(zoneCoordinates).toBeVisible()
  const farm = map.locator('[data-report-boundary="farm"]')
  await expect(farm).toBeAttached()
  const viewport = await map.boundingBox()
  const outline = await farm.boundingBox()
  expect(outline.width).toBeGreaterThan(viewport.width * 0.15)
  expect(outline.width).toBeLessThan(viewport.width)
  await zoneCoordinates.click()
  const afterOpen = await farm.boundingBox()
  expect(afterOpen.width).toBeCloseTo(outline.width)
  expect(afterOpen.height).toBeCloseTo(outline.height)
  await expect(page.getByText('Chưa xác định phương thức').first()).toBeVisible()
  await page.getByRole('button', { name: 'Zone A lịch sử', exact: true }).click()
  await expect(page.getByRole('dialog', { name: 'Zone A lịch sử' })).toContainText('Dốc về phía mương')
  await expect(page.getByRole('dialog', { name: 'Zone A lịch sử' })).toContainText('Đối chiếu mương tưới')
  await page.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await page.getByRole('button', { name: 'Phương án thuê', exact: true }).click()
  const skuTable = page.getByRole('table', { name: 'Tổng hợp thiết bị theo SKU' })
  const sku = skuTable.getByRole('row').filter({ hasText: 'Cảm biến snapshot' })
  await expect(sku.getByRole('cell', { name: 'S5', exact: true })).toBeVisible()
  await expect(sku.getByRole('cell', { name: '3', exact: true })).toBeVisible()
  await expect(page.getByText('120.000 ₫').first()).toBeVisible()
  await page.getByRole('button', { name: 'Xem thiết bị · Zone A lịch sử' }).click()
  await expect(page.locator('.report-review-zone-body')).toContainText('Cảm biến snapshot')
  await expect(page.locator('.report-review-zone-body')).toContainText('10.000 ₫')
  await expect(page.getByRole('button', { name: 'Lưu nháp' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Vẽ ranh giới trang trại' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Phê duyệt báo cáo' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Lịch sử báo cáo', exact: true }).click()
  await page.getByRole('link', { name: 'Phiên bản 2', exact: true }).click()
  await page.getByRole('button', { name: 'Thông tin khu vực', exact: true }).click()
  await expect(page.getByText('Tọa độ · Zone mới (3 điểm)', { exact: true })).toBeVisible()
  await expect(page.getByText('Địa hình lắp đặt', { exact: true })).toHaveCount(0)
  await page.getByRole('button', { name: 'Zone mới', exact: true }).click()
  const details = page.getByRole('dialog', { name: 'Zone mới' })
  await expect(details).toContainText('Gần mương nước.')
  await expect(details.getByText('Địa hình', { exact: true })).toHaveCount(0)
  await details.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await page.getByRole('button', { name: 'Phương án thuê', exact: true }).click()
  await page.getByRole('button', { name: 'Xem thiết bị · Zone mới' }).click()
  const snapshotDetails = page.locator('.report-review-zone-body')
  await expect(snapshotDetails).toContainText('CROPFLEX-1')
  await expect(snapshotDetails).toContainText('18.000 ₫')
  await expect(snapshotDetails.getByRole('radio')).toHaveCount(0)
  await page.getByRole('button', { name: 'Phê duyệt báo cáo' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click()
  await expect.poll(() => latest.status).toBe('Approved')
})

test('AE reopens an adjustment draft on step 2 and can save only rental fields', async ({ page, baseURL }) => {
  const origin = new URL(baseURL).origin
  const user = { id: 4, fullName: 'AE kiểm thử', roles: ['FarmEngineer'] }
  const key = '583404d0-909f-4724-81dc-85027b00d112'
  let draft = { id: 151, revision: 2, version: 3, status: 'Draft', content: {
    farmName: 'Vườn nguồn', address: 'Cần Thơ', areaUnit: 'ha', verification: 'CUSTOMER', declaredArea: 1,
    crop: 'Mít', description: 'Khảo sát', monitoringNeeds: 'Độ ẩm', requestedInstallationAt: '2099-01-01T00:00:00Z',
    surveyChannel: 'ONLINE', draftStep: 1, rentalPlanVersion: 1, images: [],
    boundary: { type: 'Polygon', coordinates: [[[105, 10], [105.001, 10], [105.001, 10.001], [105, 10.001], [105, 10]]] },
    zones: [{ key, name: 'Zone A', crop: 'Mít', power: 'GRID', verification: 'CUSTOMER', rentalMonths: 3, declaredAreaHa: 0.2,
      growth: 'Trưởng thành', description: 'Zone A', cropCondition: 'Tốt', notes: 'Không có',
      deviceRecommendations: [{ publicContentId: 9, productName: 'DHT11', quantity: 1, priceRevision: 1, monthlyRentVnd: 25000 }] }],
  } }
  const source = { ...draft, id: 150, revision: 1, status: "Approved" }
  const policyTerms = { packageRateBps: 1000, supportRateBps: 5000, supportMultiplier: 3 }
  let policy = { policyVersionId: 1, policyVersionCode: 'CROPFLEX-1', standard: policyTerms,
    basic: { ...policyTerms, packageRateBps: 500 }, premium: { ...policyTerms, packageRateBps: 1500 } }
  let submissions = 0
  draft.content.zones[0].cropFlex = { packageCode: 'STANDARD', policyVersionId: 1, policyVersionCode: 'CROPFLEX-1', previewTerms: policyTerms }
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/draft')) {
      const { content, expectedVersion, confirmCurrentPrices } = route.request().postDataJSON()
      expect(content.farmName).toBe('Vườn nguồn')
      expect(content.zones[0].key).toBe(key)
      expect(content.zones[0].crop).toBe('Mít')
      expect(content.draftEditor).toBeNull()
      if (confirmCurrentPrices) expect(content.zones[0].deviceRecommendations[0].monthlyRentVnd).toBe(30000)
      draft = { ...draft, version: expectedVersion + 1, content: { ...content, rentalPricesConfirmed: Boolean(confirmCurrentPrices) } }
    }
    if (path.endsWith('/submit')) {
      submissions++
      if (submissions === 1) {
        policy = { ...policy, policyVersionId: 2, policyVersionCode: 'CROPFLEX-2', standard: { ...policyTerms, packageRateBps: 1100 } }
        const message = 'Chính sách CropFlex đã thay đổi. Vui lòng đối chiếu và xác nhận lại.'
        return route.fulfill({ status: 409, json: { success: false, message, errors: [{ field: 'cropFlexPolicyVersion', message }] } })
      }
      expect(draft.content.zones[0].cropFlex.policyVersionId).toBe(2)
      draft = { ...draft, status: 'Pending', version: draft.version + 1 }
    }
    const data = /\/(draft|submit)$/.test(path) ? draft : path.endsWith('/online-report') ? [draft, source]
      : path.endsWith('/rental-catalog') ? [{ id: 9, title: 'DHT11', revision: 2, inventoryDeviceTypeId: 4,
        availableQuantity: 2, estimatedMonthlyRentVnd: 30000 }]
      : path.endsWith('/crop-flex-policy') ? policy : path === '/api/auth/me' ? user
      : path.endsWith('/site-visit') ? { channel: 'ONLINE', processingVersion: 0 }
      : path === '/api/consultations/945' ? { id: 945, engineerId: 4, status: 'IN_PROGRESS', history: [],
        rentalAdjustment: { status: draft.status === 'Pending' ? 'WAITING_REVIEW' : 'ADJUSTING', sourceReportId: 150, draftReportId: 151, reason: 'Đổi thời hạn thuê' } } : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.goto('/app/consultations/945/survey/edit')
  await expect(page.getByText('Nội dung khách yêu cầu: Đổi thời hạn thuê')).toBeVisible()
  await expect(page.getByRole('button', { name: '2. Bản đồ và khu vực canh tác' })).toHaveAttribute('aria-current', 'step')
  await expect(page.getByRole('button', { name: /Thêm khu vực|Vẽ ranh giới|Thu thập GPS/ })).toHaveCount(0)
  await page.getByRole('button', { name: '1. Thông tin trang trại' }).click()
  await expect(page.getByLabel('Tên trang trại')).toBeDisabled()
  await page.getByRole('button', { name: '2. Bản đồ và khu vực canh tác' }).click()
  await page.getByRole('button', { name: 'Điều chỉnh Zone A' }).click()
  const dialog = page.getByRole('dialog', { name: 'Điều chỉnh thiết bị thuê' })
  await expect(dialog.getByRole('textbox', { name: 'Tên khu vực', exact: true })).toBeDisabled()
  await dialog.getByLabel('Thời hạn thuê dự kiến (tháng)', { exact: true }).fill('7')
  await dialog.getByRole('button', { name: 'Lưu khu vực' }).click()
  await page.getByRole('button', { name: /^Lưu nháp/ }).click()
  await expect.poll(() => draft.content.zones[0].rentalMonths).toBe(7)
  await page.reload()
  await page.getByRole('button', { name: 'Điều chỉnh Zone A' }).click()
  await expect(dialog.getByLabel('Thời hạn thuê dự kiến (tháng)', { exact: true })).toHaveValue('7')
  await dialog.getByRole('button', { name: 'Hủy', exact: true }).click()
  await page.getByRole('button', { name: '3. Tổng hợp và gửi báo cáo' }).click()
  const send = page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt', exact: true })
  await expect(send).toBeDisabled()
  await page.getByRole('button', { name: 'Xác nhận giá và CropFlex hiện hành' }).click()
  const pricing = page.getByRole('dialog', { name: 'Xác nhận giá và CropFlex hiện hành' })
  await expect(pricing.getByText(/DHT11.*25.000/)).toBeVisible()
  await expect(pricing.getByText(/DHT11.*30.000/)).toBeVisible()
  await pricing.getByRole('button', { name: 'Áp dụng giá hiện hành' }).click()
  await expect.poll(() => draft.content.rentalPricesConfirmed).toBe(true)
  await expect(send).toBeEnabled()
  await send.click()
  await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
  await expect(page.getByText(/Chính sách CropFlex đã thay đổi/)).toBeVisible()
  await expect(send).toBeDisabled()
  expect(submissions).toBe(1)
  expect(draft.status).toBe('Draft')
  expect(draft.content.zones[0].rentalMonths).toBe(7)
  const policyChange = page.getByRole('dialog', { name: 'Chính sách CropFlex đã thay đổi' })
  await policyChange.getByRole('button', { name: 'Xác nhận chính sách mới' }).click()
  await expect(send).toBeDisabled()
  await page.getByRole('button', { name: 'Xác nhận giá và CropFlex hiện hành' }).click()
  await expect(pricing.getByText(/CROPFLEX-2/)).toBeVisible()
  await pricing.getByRole('button', { name: 'Áp dụng giá hiện hành' }).click()
  await expect.poll(() => draft.content.zones[0].cropFlex.policyVersionId).toBe(2)
  expect(submissions).toBe(1)
  await send.click()
  await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
  await expect.poll(() => draft.status).toBe('Pending')

})
test('Admin compares an adjustment and approves only after reloading the changed deposit policy', async ({ page, baseURL }) => {
  const origin = new URL(baseURL).origin
  const user = { id: 1, fullName: 'Quản trị viên', roles: ['FarmAdministrator'] }
  const farm = { type: 'Polygon', coordinates: [[[105, 10], [105.01, 10], [105, 10.01], [105, 10]]] }
  const zone = { key: 'zone-a', name: 'Zone A', rentalMonths: 3, estimatedRentalTotalVnd: 75000,
    deviceRecommendations: [{ publicContentId: 5, productName: 'DHT11', quantity: 1, monthlyRentVnd: 25000 }],
  }
  const source = { id: 12, revision: 1, version: 2, status: 'Approved', content: {
    farmName: 'Vườn nguồn', surveyChannel: 'ONLINE', boundary: farm, zones: [zone],
  } }
  let latest = { ...source, id: 13, revision: 2, version: 4, status: 'Pending', content: {
    ...source.content, zones: [{ ...zone, rentalMonths: 5, estimatedRentalTotalVnd: 300000,
      deviceRecommendations: [{ ...zone.deviceRecommendations[0], quantity: 2, monthlyRentVnd: 30000 }],
      cropFlexSnapshot: { packageCode: 'STANDARD', policyVersionCode: 'CROPFLEX-2', enrollmentFeeVnd: 30000, supportLimitVnd: 90000 },
    }],
  } }
  let policy = { id: 1, rateBps: 3000 }
  const reviewVersions = []
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/review')) {
      const expected = route.request().postDataJSON().expectedDepositPolicyVersionId
      reviewVersions.push(expected)
      if (expected === 1) {
        policy = { id: 2, rateBps: 4000 }
        return route.fulfill({ status: 409, json: { success: false, message: 'Chính sách đặt cọc đã thay đổi. Vui lòng tải lại.' } })
      }
      latest = { ...latest, status: 'Approved' }
    }
    const data = path.endsWith('/review') ? latest : path.endsWith('/online-report') ? [latest, source]
      : path.endsWith('/rental-deposit-policies/current') ? policy : path.endsWith('/site-visit') ? { processingVersion: 0, channel: 'ONLINE' }
      : path === '/api/auth/me' ? user : path === '/api/consultations/42' ? { id: 42, status: 'IN_PROGRESS', history: [],
        rentalAdjustment: { status: 'WAITING_REVIEW', sourceReportId: 12, draftReportId: 13, reason: 'Tăng thiết bị và thời hạn' } } : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.goto('/app/consultations/42/survey/13')
  await expect(page.getByRole('heading', { name: 'Báo cáo điều chỉnh phương án thuê' })).toBeVisible()
  await expect(page.getByText('Báo cáo nguồn #12 · Phiên bản 1')).toBeVisible()
  await expect(page).toHaveURL('/app/consultations/42/survey/13')
  await expect(page.getByRole('button', { name: 'Lịch sử báo cáo', exact: true })).toBeVisible()
  const comparison = page.getByRole('table', { name: 'Phương án nguồn và phương án điều chỉnh' })
  for (const text of ['3 tháng', '5 tháng', 'DHT11 × 1', 'DHT11 × 2', '25.000 ₫', '30.000 ₫', 'CROPFLEX-2', '90.000 ₫'])
    await expect(comparison).toContainText(text)
  await expect(page.getByText(/Tổng nguồn.*75.000.*Tổng mới.*330.000.*Chênh lệch.*255.000/)).toBeVisible()
  const preview = page.getByText(/Thanh toán lần đầu dự kiến/)
  await expect(preview).toContainText(/Tiền đặt cọc dự kiến 90.000.*Thanh toán lần đầu dự kiến 120.000/)
  await expect(page.getByRole('button', { name: 'Lưu nháp' })).toHaveCount(0)
  const approve = async () => {
    await page.getByRole('button', { name: 'Phê duyệt báo cáo' }).click()
    await page.getByRole('dialog', { name: 'Xác nhận phê duyệt' }).getByRole('button', { name: 'Xác nhận', exact: true }).click()
  }
  await approve()
  await expect(preview).toContainText(/Tiền đặt cọc dự kiến 120.000.*Thanh toán lần đầu dự kiến 150.000/)
  await expect(page.getByRole('dialog', { name: 'Xác nhận phê duyệt' })).toHaveCount(0)
  expect(reviewVersions).toEqual([1])
  await approve()
  await expect.poll(() => reviewVersions).toEqual([1, 2])
})
