import { completeFixtureAccount } from './account-mail.js'
import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'
import { publishRentalFixture } from './rental-report-flow.js'
import { localDate } from '../src/shared/utils/display.js'

test.use({ actionTimeout: 10000 })

test('restores a complete zone and a paused zone from real PostgreSQL', async ({ page, request, baseURL }) => {
  const origin = process.env.E2E_API_URL
  const psql = process.env.E2E_PSQL
  const connection = /^Host=127\.0\.0\.1;Port=(?!5432;)(\d+);Database=postgres;Username=auth_test;Password=([^;]+);/
    .exec(process.env.TEST_POSTGRES_CONNECTION ?? '')
  test.skip(origin !== 'http://127.0.0.1:5189' || !psql || !connection, 'Requires the disposable browser database.')
  await assertIsolatedApi(origin)
  expect(new URL(baseURL).origin).toBe('http://127.0.0.1:5179')
  // Keep unavailable external tiles from covering the boundary drawing surface.
  await page.route(url => ['tile.openstreetmap.org', 'services.arcgisonline.com'].includes(url.hostname), route =>
    route.fulfill({ contentType: 'image/svg+xml', body:
      '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256"><rect width="256" height="256" fill="#e8efeb"/></svg>' }))
  const installationDay = localDate(new Date(Date.now() + 14 * 86400000).toISOString())
  const installationDate = installationDay.split('-').reverse().join('/') + ' 09:30'
  const installationInstant = Date.parse(installationDay + 'T09:30:00+07:00')
  const email = 'draft-test-' + randomUUID() + '@example.test'
  const password = 'Draft-test-' + randomUUID() + '!'
  const endpoints = async (method, path, data, token) => {
    const res = await request.fetch(origin + '/api' + path, {
      method, data, headers: token ? { Authorization: 'Bearer ' + token } : undefined,
    })
    expect(res.ok(), method + ' ' + path + ' ' + await res.text()).toBe(true)
    return (await res.json()).data
  }
  const admin = await endpoints('POST', '/auth/login', {
    email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD,
  })
  const read = (account, path) => endpoints('GET', path, undefined, account.accessToken)
  const write = (account, path, data, method = 'POST') => endpoints(method, path, data, account.accessToken)
  const rental = await publishRentalFixture({ admin, read, write, suffix: randomUUID().toUpperCase(), monthlyRent: 25000 })
  await write(admin, '/admin/inventory/imports', { quantity: 6, entries: [{ sku: rental.sku, batchCode: 'DRAFT' }] })
  const ae = await endpoints('POST', '/users', { email, fullName: 'AE kiểm thử bản nháp', roles: ['FarmEngineer'] }, admin.accessToken)
  await completeFixtureAccount(email, password)
  const consultationInput = {
    customerName: 'Hồ sơ test bản nháp', phone: '0901234567', email, farmLocation: 'Cần Thơ', farmArea: 3,
    cropType: 'Điều', serviceNeed: 'Theo dõi độ ẩm', content: 'Kiểm thử bản nháp', preferredChannel: 'ONLINE',
  }
  const other = await endpoints('POST', '/consultations', {
    ...consultationInput, customerName: 'Hồ sơ đối chiếu', email: 'other-' + email,
  })
  const { id } = await endpoints('POST', '/consultations', consultationInput)
  expect(Number.isSafeInteger(id) && id > 1 && id !== other.id).toBe(true)
  console.log('Test consultation ID:', id)
  const url = '/app/consultations/' + id
  const reportApi = '/consultations/' + id + '/online-report'
  await endpoints('POST', '/consultations/' + id + '/assign', { engineerId: ae.id }, admin.accessToken)

  async function signIn(section) {
    await page.goto('/dang-nhap')
    await page.locator('input[name="email"]').fill(email)
    await page.locator('input[name="password"]').fill(password)
    const login = page.waitForResponse(r => r.url().endsWith('/api/auth/login') && r.ok())
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    const session = (await (await login).json()).data
    await expect(page.getByRole('button', { name: /^Tài khoản / })).toBeVisible()
    await page.goto(url + '?section=' + section)
    return session.accessToken
  }

  let token = await signIn('assignment')
  const accepted = page.waitForResponse(response =>
    response.request().method() === 'POST' && new URL(response.url()).pathname === '/api/consultations/' + id + '/assignment-response')
  await page.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
  const assignmentResponse = await accepted
  expect(assignmentResponse.status(), await assignmentResponse.text()).toBe(204)
  const visit = await endpoints('GET', '/consultations/' + id + '/site-visit', undefined, token)
  expect(visit.processingChannel).toBe('ONLINE')
  await page.getByRole('button', { name: 'Khảo sát và báo cáo', exact: true }).click()
  await page.getByRole('link', { name: 'Tạo báo cáo khảo sát' }).click()
  const save = page.getByRole('button', { name: 'Lưu nháp', exact: true })
  const resume = page.getByRole('link', { name: 'Tiếp tục lập báo cáo' })
  const map = page.locator('.online-report-grid > .online-report-map .online-report-leaflet')
  const zone = page.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  await page.getByLabel('Tên trang trại').fill('Vườn thử lưu nháp')
  await page.getByLabel('Cây trồng chính').fill('Điều')
  await page.getByLabel('Tình trạng trang trại').fill('Thông tin do AE khảo sát')
  await page.getByLabel('Nhu cầu giám sát', { exact: true }).fill('Đo nhiệt độ thực tế')
  await page.getByLabel('Thời gian lắp đặt mong muốn').fill(installationDate)
  await page.getByLabel('Thời gian lắp đặt mong muốn').press('Enter')
  await expect(page.getByLabel('Thời gian lắp đặt mong muốn')).toHaveValue(installationDate)
  await page.locator('.online-report input[type=file]').setInputFiles({
    name: 'evidence.png', mimeType: 'image/png',
    buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jBf0AAAAASUVORK5CYII=', 'base64'),
  })
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await page.getByRole('button', { name: 'Vẽ ranh giới trang trại' }).click()
  await map.scrollIntoViewIfNeeded()
  for (const [x, y] of [[95, 150], [500, 150], [500, 400], [95, 400]]) await map.click({ position: { x, y } })
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await expect(map.locator('[data-report-boundary="farm"]')).toBeVisible()

  async function drawZone(points) {
    await page.getByRole('button', { name: 'Thêm khu vực', exact: true }).click()
    await page.getByRole('dialog', { name: 'Thêm khu vực' }).getByRole('button', { name: /Vẽ khu vực trên bản đồ/ }).click()
    const frame = await map.boundingBox()
    const farm = await map.locator('[data-report-boundary="farm"]').boundingBox()
    for (const [x, y] of points) await map.click({
      position: { x: farm.x - frame.x + farm.width * x, y: farm.y - frame.y + farm.height * y },
    })
  }

  async function fillZone(name) {
    await zone.getByLabel('Tên khu vực').fill(name)
    await zone.getByLabel('Loại cây trồng').fill('Điều')
    await zone.getByLabel('Tuổi cây hoặc giai đoạn sinh trưởng').fill('Trưởng thành')
    await zone.getByLabel('Mô tả khu vực').fill('Luống điều kiểm thử')
    await zone.getByLabel('Tình trạng cây trồng').fill('Sinh trưởng bình thường')
    await zone.getByRole('combobox', { name: 'Nguồn điện', exact: true }).selectOption('GRID')
  }

  await drawZone([[.2, .25], [.42, .25], [.42, .65], [.2, .65]])
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await fillZone('Zone A')
  await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
  await zone.getByRole('button', { name: 'Lưu khu vực', exact: true }).click()
  await page.getByRole('button', { name: 'Định vị trang trại', exact: true }).click()
  await drawZone([[.58, .25], [.8, .25], [.8, .65], [.58, .65]])
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await fillZone('Zone B')
  await zone.getByRole('button', { name: 'Lọc thiết bị phù hợp' }).click()
  await zone.getByRole('button', { name: 'Nhiệt độ không khí', exact: true }).click()
  await expect(zone.getByText('Đang lọc Nhiệt độ không khí', { exact: true })).toBeVisible()
  const quantity = zone.getByLabel(`Số lượng ${rental.title}`, { exact: true })
  await quantity.fill('6')
  await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
  await zone.getByLabel('Ghi chú kỹ thuật').fill('Kiểm tra nhiệt độ giữa các hàng cây.')
  await zone.getByRole('button', { name: 'Đóng hộp thoại' }).click()

  async function saveAndVerify(expectedVersion) {
    const pending = page.waitForResponse(r => r.url().endsWith('/online-report/draft') && r.request().method() === 'PUT')
    await save.click()
    const result = await pending
    const sent = result.request().postDataJSON()
    expect(sent.expectedVersion).toBe(expectedVersion)
    expect(result.ok(), await result.text()).toBe(true)
    const returned = (await result.json()).data
    await expect(page).toHaveURL(/\/survey\/edit$/)
    const apiRows = await endpoints('GET', reportApi, undefined, token)
    expect(apiRows.map(row => ({ ...row, createdAt: Date.parse(row.createdAt) })))
      .toEqual([{ ...returned, createdAt: Date.parse(returned.createdAt) }])
    const raw = JSON.parse(execFileSync(psql, ['-X', '-w', '-A', '-t', '-v', 'ON_ERROR_STOP=1',
      '-h', '127.0.0.1', '-p', connection[1], '-U', 'auth_test', '-d', 'postgres', '-c',
      `SELECT jsonb_agg(jsonb_build_object('id', id, 'version', version, 'content', content_json)) FROM online_consultation_reports WHERE consultation_id=${id}`],
    { encoding: 'utf8', env: { ...process.env, PGPASSWORD: connection[2] }, windowsHide: true }).trim())
    expect(raw).toEqual([{ id: returned.id, version: returned.version, content: returned.content }])
    const { draftSavedAt, requestedInstallationAt, polygonAreaM2, zones, ...submittedFields } = sent.content
    expect(returned.content).toMatchObject(submittedFields)
    if (submittedFields.boundary) {
      expect(returned.content.polygonAreaM2).toBeCloseTo(polygonAreaM2, 2)
    } else {
      expect(returned.content.polygonAreaM2).toBeNull()
    }
    expect(returned.content.zones).toHaveLength(zones.length)
    for (const [index, { polygonAreaM2: zoneArea, ...submittedZone }] of zones.entries()) {
      const committed = returned.content.zones[index]
      expect(committed).toMatchObject(submittedZone)
      if (submittedZone.boundary) {
        expect(committed.polygonAreaM2).toBeGreaterThan(0)
        expect(committed.polygonAreaM2).toBeCloseTo(zoneArea, 2)
      } else {
        expect(committed.polygonAreaM2).toBeNull()
      }
    }
    expect(Date.parse(returned.content.requestedInstallationAt)).toBe(Date.parse(requestedInstallationAt))
    expect(Date.parse(returned.content.requestedInstallationAt)).toBe(installationInstant)
    expect(Date.parse(returned.content.draftSavedAt)).toBeGreaterThanOrEqual(draftSavedAt ? Date.parse(draftSavedAt) : 0)
    await page.getByRole('link', { name: /Quay lại chi tiết yêu cầu/ }).click()
    await expect(resume).toBeVisible()
    return returned
  }

  const first = await saveAndVerify(0)
  expect(first.content).toMatchObject({
    draftStep: 1, farmName: 'Vườn thử lưu nháp', boundary: { type: 'Polygon' },
    images: [{ contentType: 'image/png' }], zones: [{ name: 'Zone A', boundary: { type: 'Polygon' } }],
    draftEditor: { zonePaused: true, zone: { name: 'Zone B', rentalMonths: 6, deviceRecommendations: [{ quantity: 6, monthlyRentVnd: 25000 }] } },
  })
  await page.getByRole('button', { name: /^Tài khoản / }).click()
  await page.getByRole('button', { name: 'Đăng xuất' }).click()
  await expect(page).toHaveURL(/dang-nhap/)
  token = await signIn('survey')
  await resume.click()
  const resumeZone = page.getByRole('button', { name: 'Tiếp tục chỉnh sửa khu vực', exact: true })
  await resumeZone.click()
  await expect(zone.getByLabel('Tên khu vực')).toHaveValue('Zone B')
  await expect(quantity).toHaveValue('6')
  await expect(zone.getByLabel('Thời hạn thuê dự kiến (tháng)')).toHaveValue('6')
  await expect(zone.getByLabel('Ghi chú kỹ thuật')).toHaveValue('Kiểm tra nhiệt độ giữa các hàng cây.')
  await quantity.fill('7')
  await zone.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  const second = await saveAndVerify(first.version)
  expect(second).toMatchObject({ id: first.id, revision: first.revision, version: first.version + 1 })
  expect(second.content.zones).toEqual(first.content.zones)
  expect(second.content.draftEditor.zone.deviceRecommendations[0].quantity).toBe(7)
  await resume.click()
  await resumeZone.click()
  await expect(quantity).toHaveValue('7')
  await zone.getByRole('button', { name: 'Lưu khu vực', exact: true }).click()
  await page.getByRole('button', { name: 'Quay lại chỉnh sửa' }).click()
  await expect(page.getByLabel('Tên trang trại')).toHaveValue('Vườn thử lưu nháp')
  await expect(page.getByLabel('Nhu cầu giám sát', { exact: true })).toHaveValue('Đo nhiệt độ thực tế')
  await expect(page.getByLabel('Thời gian lắp đặt mong muốn')).toHaveValue(installationDate)
  await expect(page.locator('.online-report img[src^="data:image/png"]')).toHaveCount(1)
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(3)
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  const review = page.locator('.report-review')
  await expect(review.locator('.report-review-zone-list')).toContainText('Zone B')
  await review.getByRole('button', { name: 'Xem bản đồ trang trại', exact: true }).click()
  const mapPreview = page.getByRole('dialog', { name: 'Bản đồ trang trại', exact: true })
  const reviewMap = await mapPreview.locator('.online-report-leaflet').boundingBox()
  expect(reviewMap.height).toBeGreaterThanOrEqual(320)
  expect(reviewMap.height).toBeLessThanOrEqual(400)
  await expect(mapPreview.locator('.leaflet-tooltip')).toHaveCount(0)
  await mapPreview.getByRole('button', { name: 'Mở rộng bản đồ' }).click()
  await expect(mapPreview.locator('.online-map-expanded')).toBeVisible()
  await mapPreview.getByRole('button', { name: 'Thu gọn bản đồ' }).click()
  await mapPreview.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await review.getByRole('button', { name: 'Xem ảnh minh chứng khảo sát 1' }).click()
  await expect(page.getByRole('dialog', { name: 'Ảnh minh chứng khảo sát 1' }).getByRole('img')).toBeVisible()
  await page.getByRole('button', { name: 'Đóng ảnh' }).click()
  await review.getByRole('button', { name: 'Xem chi tiết · Zone B', exact: true }).click()
  const reviewZone = page.getByRole('dialog', { name: /^Zone B\b/ })
  await expect(reviewZone.getByText('Kiểm tra nhiệt độ giữa các hàng cây.', { exact: true })).toBeVisible()
  await reviewZone.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await expect(review.getByRole('table', { name: 'Tổng hợp thiết bị theo SKU' })).toContainText(rental.sku)
  await expect(page.getByRole('button', { name: 'Lưu nháp', exact: true })).toHaveCount(1)
  await page.getByRole('button', { name: 'Quay lại chỉnh sửa' }).click()
  await page.getByRole('button', { name: 'Định vị trang trại', exact: true }).click()
  await drawZone([[.12, .78], [.26, .83]])
  const third = await saveAndVerify(second.version)
  expect(third.id).toBe(first.id)
  expect(third.content.zones).toHaveLength(2)
  expect(third.content.draftEditor.map.points).toHaveLength(2)
  await page.reload()
  await resume.click()
  await expect(page.getByText('2 điểm', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Hủy vẽ' }).click()
  await page.locator('.online-zone-farm').getByRole('button', { name: 'Trang trại' }).click()
  await page.getByRole('button', { name: 'Xóa ranh giới trang trại', exact: true }).click()
  const farmDelete = page.getByRole('dialog', { name: 'Xóa ranh giới trang trại?' })
  await expect(farmDelete).toContainText('toàn bộ 2 khu vực')
  await farmDelete.getByRole('button', { name: 'Hủy', exact: true }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(3)
  await page.locator('.online-zone-list').getByRole('button', { name: /^Zone A/ }).click()
  await page.getByRole('button', { name: 'Xóa khu vực', exact: true }).click()
  await page.getByRole('dialog', { name: 'Xóa khu vực canh tác?' }).getByRole('button', { name: 'Xác nhận xóa' }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(2)
  await expect(page.locator('.online-zone-list')).toContainText('Zone B')
  await expect(page.locator('.online-zone-list')).not.toContainText('Zone A')
  await page.locator('.online-zone-list').getByRole('button', { name: /^Zone B/ }).click()
  await page.getByRole('button', { name: 'Vẽ ranh giới khu vực canh tác', exact: true }).click()
  await page.getByRole('button', { name: 'Vẽ lại · Zone B', exact: true }).click()
  const redrawFrame = await map.boundingBox()
  const redrawFarm = await map.locator('[data-report-boundary="farm"]').boundingBox()
  for (const [x, y] of [[.3, .3], [.5, .3], [.5, .5], [.3, .5]]) await map.click({
    position: { x: redrawFarm.x - redrawFrame.x + redrawFarm.width * x, y: redrawFarm.y - redrawFrame.y + redrawFarm.height * y },
  })
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await review.getByRole('button', { name: 'Xem chi tiết · Zone B', exact: true }).click()
  const devicesTab = reviewZone.getByRole('tab', { name: 'Thiết bị', exact: true })
  await devicesTab.click()
  await expect(devicesTab).toHaveAttribute('aria-selected', 'true')
  await expect(reviewZone.locator('.report-review-devices')).toContainText('DHT11')
  await expect(reviewZone.locator('.report-review-devices').getByText('7', { exact: true })).toBeVisible()
  await reviewZone.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await page.getByRole('button', { name: 'Quay lại chỉnh sửa' }).click()
  const addZoneButton = page.getByRole('button', { name: 'Thêm khu vực', exact: true })
  await addZoneButton.click()
  const addZone = page.getByRole('dialog', { name: 'Thêm khu vực', exact: true })
  await expect(addZone.getByRole('button', { name: /Vẽ khu vực trên bản đồ/ })).toBeEnabled()
  await expect(addZone.getByRole('button', { name: /Tạo khu vực thủ công/ })).toBeEnabled()
  await addZone.getByRole('button', { name: 'Hủy', exact: true }).click()
  await page.locator('.online-zone-farm').getByRole('button', { name: 'Trang trại' }).click()
  await page.getByRole('button', { name: 'Vẽ lại ranh giới trang trại' }).click()
  const farmFrame = await map.boundingBox()
  const oldFarm = await map.locator('[data-report-boundary="farm"]').boundingBox()
  for (const [x, y] of [[.58, .52], [.72, .52], [.72, .68], [.58, .68]]) await map.click({
    position: { x: oldFarm.x - farmFrame.x + oldFarm.width * x, y: oldFarm.y - farmFrame.y + oldFarm.height * y },
  })
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await expect(page.locator('.online-map-error')).toContainText('Zone B phải nằm trong ranh giới trang trại')
  await expect(map.locator('[data-report-boundary]')).toHaveCount(2)
  await page.getByRole('button', { name: 'Xóa ranh giới trang trại', exact: true }).click()
  await farmDelete.getByRole('button', { name: 'Xác nhận xóa' }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(0)
  await expect(page.locator('.online-zone-list')).toContainText('(0)')
  await expect(addZoneButton).toBeDisabled()
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt', exact: true }).click()
  await expect(page.getByText('Chưa xác định ranh giới trang trại trên bản đồ.', { exact: true })).toBeVisible()
  await expect(page.getByText('Hãy thêm ít nhất một khu vực canh tác.', { exact: true })).toBeVisible()
  await expect.poll(async () => (await endpoints('GET', reportApi, undefined, token)).map(row => row.status)).toEqual(['Draft'])
  await page.getByRole('button', { name: 'Quay lại chỉnh sửa' }).click()
  await expect(save).toBeEnabled()
  const fourth = await saveAndVerify(third.version)
  expect(fourth.content).toMatchObject({ boundary: null, fieldPoints: null, zones: [], draftEditor: null })
  expect(fourth.content.images).toEqual(third.content.images)
  await page.reload()
  await resume.click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(0)
  await expect(page.locator('.online-zone-list')).toContainText('(0)')
})
