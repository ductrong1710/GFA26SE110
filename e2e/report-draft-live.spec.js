import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'

test('restores a complete zone and a paused zone from real PostgreSQL', async ({ page, request, baseURL }) => {
  const origin = process.env.DRAFT_TEST_API
  test.skip(!origin || !process.env.DRAFT_TEST_PSQL, 'Requires opt-in local API and PostgreSQL')
  expect(new URL(origin).hostname).toBe('127.0.0.1')
  expect(['localhost', '127.0.0.1']).toContain(new URL(baseURL).hostname)
  const email = 'draft-test-' + randomUUID() + '@example.test'
  const password = 'Draft-test-' + randomUUID() + '!'
  const endpoints = async (method, path, data, token) => {
    const res = await request.fetch(origin + '/api' + path, {
      method, data, headers: token ? { Authorization: 'Bearer ' + token } : undefined,
    })
    expect(res.ok(), await res.text()).toBe(true)
    return (await res.json()).data
  }
  const admin = await endpoints('POST', '/auth/login', {
    email: process.env.DRAFT_TEST_ADMIN_EMAIL, password: process.env.DRAFT_TEST_ADMIN_PASSWORD,
  })
  const ae = await endpoints('POST', '/users', { email, password, fullName: 'AE kiểm thử bản nháp', roles: ['FarmEngineer'] }, admin.accessToken)
  const { id } = await endpoints('POST', '/consultations', {
    customerName: 'Hồ sơ test bản nháp', phone: '0901234567', email, farmLocation: 'Cần Thơ', farmArea: 3,
    cropType: 'Điều', serviceNeed: 'Theo dõi độ ẩm', content: 'Kiểm thử bản nháp', preferredChannel: 'ONLINE',
  })
  expect(Number.isSafeInteger(id) && id > 1).toBe(true)
  console.log('Test consultation ID:', id)
  const url = '/app/consultations/' + id
  const reportApi = '/consultations/' + id + '/online-report'
  await endpoints('POST', '/consultations/' + id + '/assign', { engineerId: ae.id }, admin.accessToken)

  async function signIn() {
    await page.goto('/dang-nhap')
    await page.locator('input[name="email"]').fill(email)
    await page.locator('input[name="password"]').fill(password)
    const login = page.waitForResponse(r => r.url().endsWith('/api/auth/login') && r.ok())
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    const session = (await (await login).json()).data
    await expect(page.getByRole('button', { name: /^Account:/ })).toBeVisible()
    await page.goto(url)
    return session.accessToken
  }

  let token = await signIn()
  await page.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
  await page.getByRole('button', { name: 'Đổi hình thức', exact: true }).click()
  await page.getByRole('radio', { name: 'Tư vấn trực tuyến' }).check()
  await page.getByRole('button', { name: 'Xác nhận thay đổi' }).click()
  await page.getByRole('button', { name: 'Tạo báo cáo' }).click()
  const save = page.getByRole('button', { name: 'Lưu nháp', exact: true })
  const resume = page.getByRole('button', { name: 'Tiếp tục lập báo cáo' })
  const map = page.locator('.online-report-grid > .online-report-map .online-report-leaflet')
  const zone = page.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  await page.getByLabel('Tên trang trại').fill('Vườn thử lưu nháp')
  await page.getByLabel('Tình trạng trang trại').fill('Thông tin do AE khảo sát')
  await page.getByLabel('Nhu cầu giám sát', { exact: true }).fill('Đo nhiệt độ thực tế')
  await page.getByLabel('Thời gian lắp đặt mong muốn').fill('2027-01-12T09:30')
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
    await page.getByRole('button', { name: 'Vẽ Zone', exact: true }).click()
    const frame = await map.boundingBox()
    const farm = await map.locator('[data-report-boundary="farm"]').boundingBox()
    for (const [x, y] of points) await map.click({
      position: { x: farm.x - frame.x + farm.width * x, y: farm.y - frame.y + farm.height * y },
    })
  }

  await drawZone([[.2, .25], [.42, .25], [.42, .65], [.2, .65]])
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await zone.getByLabel('Tên khu vực').fill('Zone A')
  await zone.getByLabel('Loại cây trồng').fill('Điều')
  await zone.getByRole('button', { name: 'Lưu khu vực', exact: true }).click()
  await page.getByRole('button', { name: 'Xem toàn trang trại' }).click()
  await drawZone([[.58, .25], [.8, .25], [.8, .65], [.58, .65]])
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await zone.getByLabel('Tên khu vực').fill('Zone B')
  await zone.getByLabel('Nhiệt độ không khí', { exact: true }).check()
  await zone.getByLabel(/Số lượng .*DHT11/).fill('6')
  await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').selectOption('6')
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
    await expect(resume).toBeVisible()
    const apiRows = await endpoints('GET', reportApi, undefined, token)
    expect(apiRows.map(row => ({ ...row, createdAt: Date.parse(row.createdAt) })))
      .toEqual([{ ...returned, createdAt: Date.parse(returned.createdAt) }])
    const raw = JSON.parse(execFileSync(process.env.DRAFT_TEST_PSQL, ['-X', '-w', '-A', '-t', '-v', 'ON_ERROR_STOP=1', '-c',
      `SELECT jsonb_agg(jsonb_build_object('id', id, 'version', version, 'content', content_json)) FROM online_consultation_reports WHERE consultation_id=${id}`],
    { encoding: 'utf8' }).trim())
    expect(raw).toEqual([{ id: returned.id, version: returned.version, content: returned.content }])
    const { draftSavedAt, requestedInstallationAt, zones, ...submittedFields } = sent.content
    expect(returned.content).toMatchObject(submittedFields)
    expect(returned.content.zones.map(({ polygonAreaM2, ...zone }) => zone))
      .toMatchObject(zones.map(({ polygonAreaM2, ...zone }) => zone))
    for (const committed of returned.content.zones.filter(zone => zone.boundary))
      expect(committed.polygonAreaM2).toBeGreaterThan(0)
    expect(Date.parse(returned.content.requestedInstallationAt)).toBe(Date.parse(requestedInstallationAt))
    expect(Date.parse(returned.content.draftSavedAt)).toBeGreaterThanOrEqual(draftSavedAt ? Date.parse(draftSavedAt) : 0)
    return returned
  }

  const first = await saveAndVerify(0)
  expect(first.content).toMatchObject({
    draftStep: 1, farmName: 'Vườn thử lưu nháp', boundary: { type: 'Polygon' },
    images: [{ contentType: 'image/png' }], zones: [{ name: 'Zone A', boundary: { type: 'Polygon' } }],
    draftEditor: { zone: { name: 'Zone B', rentalMonths: 6, deviceRecommendations: [{ quantity: 6, monthlyRentVnd: 25000 }] } },
  })
  await page.getByRole('button', { name: /^Account:/ }).click()
  await page.getByRole('button', { name: 'Đăng xuất' }).click()
  await expect(page).toHaveURL(/dang-nhap/)
  token = await signIn()
  await resume.click()
  await expect(zone.getByLabel('Tên khu vực')).toHaveValue('Zone B')
  await expect(zone.getByLabel(/Số lượng .*DHT11/)).toHaveValue('6')
  await expect(zone.getByLabel('Thời hạn thuê dự kiến (tháng)')).toHaveValue('6')
  await expect(zone.getByLabel('Ghi chú kỹ thuật')).toHaveValue('Kiểm tra nhiệt độ giữa các hàng cây.')
  await zone.getByLabel(/Số lượng .*DHT11/).fill('7')
  await zone.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  const second = await saveAndVerify(first.version)
  expect(second).toMatchObject({ id: first.id, revision: first.revision, version: first.version + 1 })
  expect(second.content.zones).toEqual(first.content.zones)
  expect(second.content.draftEditor.zone.deviceRecommendations[0].quantity).toBe(7)
  await resume.click()
  await expect(zone.getByLabel(/Số lượng .*DHT11/)).toHaveValue('7')
  await zone.getByRole('button', { name: 'Lưu khu vực', exact: true }).click()
  await page.getByRole('button', { name: 'Quay lại chỉnh sửa' }).click()
  await expect(page.getByLabel('Tên trang trại')).toHaveValue('Vườn thử lưu nháp')
  await expect(page.getByLabel('Nhu cầu giám sát', { exact: true })).toHaveValue('Đo nhiệt độ thực tế')
  await expect(page.getByLabel('Thời gian lắp đặt mong muốn')).toHaveValue('2027-01-12T09:30')
  await expect(page.locator('.online-report img[src^="data:image/png"]')).toHaveCount(1)
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(3)
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  const review = page.locator('.report-review')
  await expect(review.getByRole('table', { name: 'Tổng hợp khu vực' })).toContainText('Zone B')
  const reviewMap = await review.locator('.online-report-leaflet').boundingBox()
  expect(reviewMap.height).toBeGreaterThanOrEqual(320)
  expect(reviewMap.height).toBeLessThanOrEqual(400)
  await expect(review.locator('.leaflet-tooltip')).toHaveCount(0)
  await review.getByRole('button', { name: 'Mở rộng bản đồ' }).click()
  await expect(review.locator('.online-map-expanded')).toBeVisible()
  await review.getByRole('button', { name: 'Thu gọn bản đồ' }).click()
  await review.getByRole('button', { name: 'Xem ảnh minh chứng khảo sát 1' }).click()
  await expect(page.getByRole('dialog', { name: 'Ảnh minh chứng khảo sát 1' }).getByRole('img')).toBeVisible()
  await page.getByRole('button', { name: 'Đóng ảnh' }).click()
  await review.locator('summary').filter({ hasText: 'Zone B' }).click()
  await expect(review.getByText('Kiểm tra nhiệt độ giữa các hàng cây.')).toBeVisible()
  await expect(review.getByRole('table', { name: 'Tổng hợp thiết bị theo SKU' })).toContainText('SENSOR-DHT11')
  await expect(page.getByRole('button', { name: 'Lưu nháp', exact: true })).toHaveCount(1)
  await page.getByRole('button', { name: 'Quay lại chỉnh sửa' }).click()
  await page.getByRole('button', { name: 'Xem toàn trang trại' }).click()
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
  await page.getByRole('button', { name: 'Xóa ranh giới', exact: true }).click()
  const farmDelete = page.getByRole('dialog', { name: 'Xóa ranh giới trang trại?' })
  await expect(farmDelete).toContainText('toàn bộ 2 khu vực')
  await farmDelete.getByRole('button', { name: 'Hủy', exact: true }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(3)
  await page.locator('.online-zone-list').getByRole('button', { name: /^Zone A/ }).click()
  await page.getByRole('button', { name: 'Xóa ranh giới', exact: true }).click()
  await page.getByRole('dialog', { name: 'Xóa khu vực canh tác?' }).getByRole('button', { name: 'Xác nhận xóa' }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(2)
  await expect(page.locator('.online-zone-list')).toContainText('Zone B')
  await expect(page.locator('.online-zone-list')).not.toContainText('Zone A')
  await page.locator('.online-zone-list').getByRole('button', { name: /^Zone B/ }).click()
  await page.getByRole('button', { name: 'Vẽ lại ranh giới khu vực' }).click()
  const redrawFrame = await map.boundingBox()
  const redrawFarm = await map.locator('[data-report-boundary="farm"]').boundingBox()
  for (const [x, y] of [[.3, .3], [.5, .3], [.5, .5], [.3, .5]]) await map.click({
    position: { x: redrawFarm.x - redrawFrame.x + redrawFarm.width * x, y: redrawFarm.y - redrawFrame.y + redrawFarm.height * y },
  })
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await page.locator('.report-review summary').filter({ hasText: 'Zone B' }).click()
  await expect(page.locator('.report-review-devices')).toContainText('DHT11')
  await expect(page.locator('.report-review-devices')).toContainText('7')
  await page.getByRole('button', { name: 'Quay lại chỉnh sửa' }).click()
  await page.locator('.online-zone-farm').getByRole('button', { name: 'Trang trại' }).click()
  await page.getByRole('button', { name: 'Vẽ lại ranh giới trang trại' }).click()
  const farmFrame = await map.boundingBox()
  const oldFarm = await map.locator('[data-report-boundary="farm"]').boundingBox()
  for (const [x, y] of [[.05, .05], [.2, .05], [.2, .2], [.05, .2]]) await map.click({
    position: { x: oldFarm.x - farmFrame.x + oldFarm.width * x, y: oldFarm.y - farmFrame.y + oldFarm.height * y },
  })
  await page.getByRole('button', { name: 'Hoàn tất ranh giới' }).click()
  await expect(page.locator('.online-map-error')).toContainText('Zone B phải nằm trong ranh giới trang trại')
  await expect(map.locator('[data-report-boundary]')).toHaveCount(2)
  await page.getByRole('button', { name: 'Xóa ranh giới', exact: true }).click()
  await farmDelete.getByRole('button', { name: 'Xác nhận xóa' }).click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(0)
  await expect(page.locator('.online-zone-list')).toContainText('(0)')
  await expect(page.getByRole('button', { name: 'Thêm khu vực', exact: true })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Tiếp tục', exact: true })).toBeDisabled()
  await expect(save).toBeEnabled()
  const fourth = await saveAndVerify(third.version)
  expect(fourth.content).toMatchObject({ boundary: null, fieldPoints: null, zones: [], draftEditor: null })
  expect(fourth.content.images).toEqual(third.content.images)
  await page.reload()
  await resume.click()
  await expect(map.locator('[data-report-boundary]')).toHaveCount(0)
  await expect(page.locator('.online-zone-list')).toContainText('(0)')
})
