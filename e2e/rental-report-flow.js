import { expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { cropFlexEnrollment } from '../src/features/crop-management/utils/cropFlex.js'

const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII='

export async function publishRentalFixture({ admin, read, write, suffix, monthlyRent = 12000, title = 'DHT11 kiểm thử ' + suffix, fromInventory = false }) {
  const sku = 'REPORT-' + suffix
  if (!fromInventory) {
    await write(admin, '/admin/inventory/imports', { entries: [{ sku, deviceCode: sku + '-01', title,
      measurements: ['air_temperature', 'air_humidity'], technicalSpecifications: 'Fixture DHT11',
      image: { contentType: 'image/png', dataBase64: png } }] })
    await write(admin, '/admin/inventory/imports', { entries: [{ sku, deviceCode: sku + '-02' }] })
  }
  const type = (await read(admin, '/admin/inventory/products')).find(item => item.sku === sku)
  if (fromInventory && type.deploymentRole === 'SENSOR') {
    await write(admin, '/admin/inventory/products/' + type.id, {
      title: type.title, measurements: JSON.parse(type.measurementsJson), technicalSpecifications: type.technicalSpecifications,
      deploymentRole: type.deploymentRole, driverCode: type.driverCode, sensorBoardCode: type.sensorBoardCode,
      image: { contentType: 'image/png', dataBase64: png },
    }, 'PUT')
  }
  const stock = await read(admin, '/admin/inventory/products/' + type.id + '/devices')
  const stockPath = '/admin/inventory/devices/' + stock[0].id + '/status'
  const setStock = (expectedStatus, status) => write(admin, stockPath,
    { expectedStatus, status, inspectionPassed: status === 0, reason: 'Kiểm thử biến động tồn kho và xác nhận thiết bị hoạt động tốt khi nhập lại' }, 'PUT')
  const product = await write(admin, '/admin/public-devices', { expectedRevision: 0, inventoryDeviceTypeId: type.id,
    title: type.title, body: 'Thiết bị dùng cho bài kiểm thử', estimatedMonthlyRentVnd: monthlyRent, allowRental: true })
  await write(admin, '/admin/public-devices/' + product.id + '/publish', { expectedRevision: 1, confirmSpecifications: true })
  return { sku, title, type, product, setStock }
}

export async function publishFarmKitFixture({ admin, engineer, read, write, suffix }) {
  const kit = []
  for (const [role, monthlyRent] of [['UAV', 20000], ['UAV_GATEWAY', 5000]]) {
    const sku = `FARM-${role}-${suffix}`
    const title = `${role} kiểm thử ${suffix}`
    await write(admin, '/admin/inventory/imports', { entries: [{ sku, deviceCode: sku + '-01', title,
      image: { contentType: 'image/png', dataBase64: png } }] })
    let type = (await read(admin, '/admin/inventory/products')).find(item => item.sku === sku)
    // JSON imports do not assign hardware roles. Use the inventory product contract.
    await write(admin, '/admin/inventory/products/' + type.id, { title, measurements: [],
      technicalSpecifications: 'Thiết bị dùng chung cấp Farm', deploymentRole: role }, 'PUT')
    type = (await read(admin, '/admin/inventory/products')).find(item => item.id === type.id)
    expect(type).toMatchObject({ deploymentRole: role, availableQuantity: 1 })
    const product = await write(admin, '/admin/public-devices', { expectedRevision: 0,
      inventoryDeviceTypeId: type.id, title, body: 'Fixture Farm', estimatedMonthlyRentVnd: monthlyRent, allowRental: true })
    await write(admin, '/admin/public-devices/' + product.id + '/publish', { expectedRevision: 1, confirmSpecifications: true })
    const catalog = (await read(engineer, '/consultations/rental-catalog')).find(item => item.id === product.id)
    expect(catalog).toMatchObject({ deploymentRole: role, availableQuantity: 1, estimatedMonthlyRentVnd: monthlyRent })
    kit.push({ sku, title, type, product, monthlyRent })
  }
  return kit
}

export const farmKitProposal = kit => ({
  devices: kit.map(fixture => ({ publicContentId: fixture.product.id, quantity: 1 })),
  landingPoints: [], gatewayMounts: [],
})

export async function verifyRentalReport({ ae, admin, engineer, request, api, path, detail, visit, version,
  auth, read, open, onSite, work, transition, rental, secondaryRental, gateway, farmKit,
  beforeReturn, checkAssignment, returnOrder, afterEarlyReturn }) {
  const { sku, title, type, product, setStock } = rental
  const quantityLabel = 'Số lượng ' + title
  const firstZoneTotal = gateway ? 168000 : 144000
  const gatewayQuantity = dialog => dialog.getByLabel('Số lượng ' + gateway.title, { exact: true })
  const button = name => ae.getByRole('button', { name, exact: true })
  await button('Khảo sát và báo cáo').click()
  await ae.getByRole('link', { name: onSite ? 'Tạo báo cáo khảo sát' : 'Tiếp tục lập báo cáo' }).click()
  await ae.getByLabel('Tên trang trại').fill('Vườn kiểm thử báo cáo')
  await ae.getByRole('textbox', { name: 'Cây trồng chính', exact: true }).fill('Mít')
  if (!onSite) await ae.getByLabel('Tình trạng trang trại').fill('Đang canh tác')
  if (onSite) await ae.getByRole('combobox', { name: 'Nguồn thông tin', exact: true }).selectOption('ON_SITE_OBSERVED')
  await ae.getByRole('textbox', { name: 'Nhu cầu giám sát', exact: true }).fill('Nhiệt độ và độ ẩm')
  await ae.getByLabel('Diện tích khai báo').fill('2')
  if (onSite) {
    const verification = ae.getByRole('group', { name: 'Xác minh tại vườn', exact: true })
    for (const name of ['Địa chỉ', 'Cây trồng chính', 'Nhu cầu giám sát'])
      await verification.getByRole('combobox', { name, exact: true }).selectOption('VERIFIED')
  }
  const installationTime = ae.getByLabel('Thời gian lắp đặt mong muốn')
  await installationTime.fill('12/01/2099 09:30')
  await installationTime.press('Enter')
  await expect(installationTime).toHaveValue('12/01/2099 09:30')
  const surveyImage = await ae.evaluate(() => {
    const canvas = document.createElement('canvas')
    canvas.width = 3
    canvas.height = 3
    canvas.getContext('2d').fillRect(0, 0, 3, 3)
    return canvas.toDataURL().split(',')[1]
  })
  if (onSite) await ae.getByLabel('Chọn ảnh minh chứng khảo sát').setInputFiles({
    name: 'survey.png', mimeType: 'image/png', buffer: Buffer.from(surveyImage, 'base64'),
  })
  if (onSite) await expect(ae.getByAltText('Ảnh minh chứng khảo sát 1')).toBeVisible()
  await button('Tiếp tục').click()
  await button('Vẽ ranh giới trang trại').click()
  const map = ae.locator('.online-report-grid > .online-report-map .online-report-leaflet')
  for (const position of [{ x: 90, y: 110 }, { x: 240, y: 140 }, { x: 240, y: 310 }]) await map.click({ position })
  await button('Hoàn tất ranh giới').click()
  await button('Thêm khu vực').click()
  await ae.getByRole('button', { name: /Tạo khu vực thủ công/ }).click()
  const zone = ae.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  await zone.getByRole('textbox', { name: 'Tên khu vực', exact: true }).fill('Zone tại vườn')
  await zone.getByRole('textbox', { name: 'Loại cây trồng', exact: true }).fill('Mít')
  await zone.getByRole('textbox', { name: 'Tuổi cây hoặc giai đoạn sinh trưởng', exact: true }).fill('Trưởng thành')
  await zone.getByRole('textbox', { name: 'Mô tả khu vực', exact: true }).fill('Gần lối đi')
  await zone.getByRole('textbox', { name: 'Tình trạng cây trồng', exact: true }).fill('Tốt')
  await zone.locator('.online-report-fields').first().getByRole('combobox', { name: 'Nguồn điện', exact: true }).selectOption('GRID')
  await zone.getByLabel('Diện tích dự kiến (ha)').fill('1')
  await zone.getByRole('textbox', { name: 'Ghi chú kỹ thuật', exact: true }).fill('Đặt cạnh luống thử.')
  if (onSite) {
    await zone.getByRole('combobox', { name: 'Nguồn thông tin', exact: true }).selectOption('ON_SITE_OBSERVED')
    const verification = zone.getByRole('group', { name: 'Xác minh tại vườn', exact: true })
    // Observed crop/name fields are automatic; power still requires an explicit check.
    await verification.getByRole('combobox', { name: 'Nguồn điện', exact: true }).selectOption('VERIFIED')
  }
  const quantity = zone.getByLabel(quantityLabel, { exact: true })
  await quantity.fill('2')
  for (const measurement of ['Nhiệt độ không khí', 'Độ ẩm không khí']) {
    await zone.getByRole('button', { name: 'Lọc thiết bị phù hợp' }).click()
    await zone.locator('[popover]').getByRole('button', { name: measurement, exact: true }).click()
    await expect(quantity).toHaveValue('2')
  }
  if (gateway) {
    await zone.getByRole('button', { name: 'Bỏ lọc', exact: true }).click()
    await gatewayQuantity(zone).fill('1')
  }
  await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
  await expect(zone.getByText('Tổng dự kiến: ' + firstZoneTotal.toLocaleString('vi-VN'), { exact: false })).toBeVisible()
  const policy = await read(engineer, path + '/crop-flex-policy')
  const enrollment = cropFlexEnrollment(firstZoneTotal, policy.standard)
  const standard = dialog => dialog.getByRole('radio', { name: /^CropFlex Standard/ })
  await standard(zone).check()
  await button('Lưu khu vực').click()
  await button('Thêm khu vực').click()
  await ae.getByRole('button', { name: /Tạo khu vực thủ công/ }).click()
  await expect(zone.getByLabel(quantityLabel, { exact: true })).toHaveAttribute('max', '0')
  if (onSite) {
    await zone.getByRole('button', { name: 'Hủy', exact: true }).click()
  } else {
    await zone.getByRole('textbox', { name: 'Tên khu vực', exact: true }).fill('Zone thứ hai')
    await zone.getByRole('textbox', { name: 'Loại cây trồng', exact: true }).fill('Mít')
    await zone.getByRole('textbox', { name: 'Tuổi cây hoặc giai đoạn sinh trưởng', exact: true }).fill('Trưởng thành')
    await zone.getByRole('textbox', { name: 'Mô tả khu vực', exact: true }).fill('Cuối vườn')
    await zone.getByRole('textbox', { name: 'Tình trạng cây trồng', exact: true }).fill('Tốt')
    await zone.locator('.online-report-fields').first().getByRole('combobox', { name: 'Nguồn điện', exact: true }).selectOption('GRID')
    await zone.getByLabel('Diện tích dự kiến (ha)').fill('0.5')
    await zone.getByRole('textbox', { name: 'Ghi chú kỹ thuật', exact: true }).fill('Theo dõi bằng dữ liệu sẵn có.')
    await zone.getByLabel('Số lượng ' + secondaryRental.title, { exact: true }).fill('1')
    if (gateway) await gatewayQuantity(zone).fill('1')
    await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
    await button('Lưu khu vực').click()
  }
  await ae.locator('.online-zone-row').filter({ hasText: 'Zone tại vườn' }).click()
  await button('Chỉnh sửa thông tin').click()
  const edit = ae.getByRole('dialog', { name: 'Chỉnh sửa thông tin khu vực' })
  await expect(edit.getByLabel(quantityLabel, { exact: true })).toHaveAttribute('max', '2')
  await expect(edit.getByLabel(quantityLabel, { exact: true })).toHaveValue('2')
  await expect(standard(edit)).toBeChecked()
  await edit.getByRole('button', { name: 'Hủy', exact: true }).click()
  if (onSite) {
    await ae.getByRole('button', { name: /1\. Thông tin/ }).click()
    await ae.getByRole('group', { name: 'Xác minh tại vườn', exact: true })
      .getByRole('combobox', { name: 'Ranh giới và diện tích', exact: true }).selectOption('VERIFIED')
    await button('Tiếp tục').click()
  }
  await button('Tiếp tục').click()
  await button('Lưu nháp').click()
  const reports = account => read(account, path + '/online-report')
  await expect.poll(async () => {
    const [saved] = await reports(engineer)
    return { status: saved?.status, zones: saved?.content.zones.length }
  }).toEqual({ status: 'Draft', zones: onSite ? 1 : 2 })
  let [draft] = await reports(engineer)
  const draftZone = draft.content.zones[0]
  expect(draftZone.cropFlex).toMatchObject({ packageCode: 'STANDARD', policyVersionId: policy.policyVersionId })
  expect(draftZone.deviceRecommendations).toHaveLength(gateway ? 2 : 1)
  expect(draftZone.deviceRecommendations[0]).toMatchObject({ inventoryDeviceTypeId: type.id, publicContentId: product.id,
    quantity: 2, sku, monthlyRentVnd: 12000 })
  if (gateway) {
    // Typed inventory requires a proposed location for every unit. Save the surveyed coordinates through the normal draft API.
    const corners = draft.content.boundary.coordinates[0].slice(0, 3)
    const centerOfFarm = corners[0].map((_, axis) => corners.reduce((sum, point) => sum + point[axis], 0) / corners.length)
    const devicePoints = []
    const zones = draft.content.zones.map((zone, index) => {
      const origin = corners[index]
      const ring = corners.map(point => point.map((coordinate, axis) =>
        origin[axis] * 0.59 + coordinate * 0.36 + centerOfFarm[axis] * 0.05))
      const center = ring[0].map((_, axis) => ring.reduce((sum, point) => sum + point[axis], 0) / ring.length)
      const gatewayKey = randomUUID()
      for (const item of zone.deviceRecommendations) {
        for (let unit = 0; unit < item.quantity; unit++) {
          const isGateway = item.publicContentId === gateway.product.id
          const [longitude, latitude] = isGateway ? center : center.map((coordinate, axis) =>
            coordinate + (ring[unit % ring.length][axis] - coordinate) * 0.2)
          devicePoints.push({ key: isGateway ? gatewayKey : randomUUID(), zoneKey: zone.key,
            publicContentId: item.publicContentId, latitude, longitude, sensorGatewayKey: isGateway ? null : gatewayKey })
        }
      }
      return { ...zone, boundary: { type: 'Polygon', coordinates: [[...ring, ring[0]]] }, boundaryMethod: 'DRAWN' }
    })
    const saved = await request.put(api + '/api' + path + '/online-report/draft', {
      headers: auth(engineer), data: { expectedVersion: draft.version, expectedProcessingVersion: version,
        content: { ...draft.content, zones, devicePoints } },
    })
    expect(saved.ok(), await saved.text()).toBe(true)
    draft = (await saved.json()).data
  }
  // Shared Farm hardware is required even when no Zone Sensor Gateway is used.
  if (farmKit) {
    const saved = await request.put(api + '/api' + path + '/online-report/draft', {
      headers: auth(engineer), data: { expectedVersion: draft.version, expectedProcessingVersion: version,
        content: { ...draft.content, farmDevices: farmKitProposal(farmKit) } },
    })
    expect(saved.ok(), await saved.text()).toBe(true)
    draft = (await saved.json()).data
    expect(draft.content.farmDevices.devices).toMatchObject(farmKit.map(fixture => ({
      publicContentId: fixture.product.id, deploymentRole: fixture.type.deploymentRole, quantity: 1,
    })))
  }
  if (onSite) {
    expect(draft.content.verification).toBe('ON_SITE_OBSERVED')
    expect(draft.content.verifiedFarmChecks).toEqual(expect.arrayContaining(['address', 'crop', 'monitoring', 'boundary']))
    expect(draft.content.zones[0]).toMatchObject({ verification: 'ON_SITE_OBSERVED', verifiedChecks: expect.arrayContaining(['power']) })
  }
  await ae.reload()
  await expect(ae.getByText('Vườn kiểm thử báo cáo', { exact: true })).toBeVisible()
  await setStock(0, 1)
  const rejectedSubmit = await request.post(api + '/api' + path + '/online-report/submit', {
    headers: auth(engineer), data: { expectedVersion: draft.version, expectedProcessingVersion: version },
  })
  expect(rejectedSubmit.status(), await rejectedSubmit.text()).toBe(409)
  expect(JSON.stringify(await rejectedSubmit.json())).toContain('Kho không đủ')
  await setStock(1, 0)
  const submit = async () => {
    await button('Gửi quản trị viên phê duyệt').click()
    const confirmSubmit = button('Xác nhận gửi báo cáo')
    await expect(confirmSubmit).toBeVisible()
    const submitted = ae.waitForResponse(response => response.url().endsWith('/online-report/submit') && response.request().method() === 'POST')
    await confirmSubmit.click()
    const response = await submitted
    expect(response.ok(), await response.text()).toBe(true)
    await expect.poll(async () => (await reports(engineer))[0]?.status, { timeout: 20000 }).toBe('Pending')
    await expect(ae.getByRole('link', { name: 'Xem báo cáo', exact: true })).toBeVisible({ timeout: 20000 })
  }
  await submit()
  if (onSite) await expect.poll(work).toBe('WAITING_RETURN')
  await checkAssignment?.('Pending')
  const reviewer = await open(admin)
  await reviewer.getByRole('button', { name: 'Khảo sát', exact: true }).click()
  await expect(reviewer.getByRole('navigation', { name: 'Nội dung duyệt báo cáo' })).toBeVisible()
  await reviewer.getByRole('button', { name: 'Trả lại báo cáo' }).click()
  const returnDialog = reviewer.getByRole('dialog', { name: 'Trả lại báo cáo' })
  await returnDialog.getByLabel('Lý do trả lại (bắt buộc)').fill('Bổ sung ghi chú tại vườn.')
  await returnDialog.getByRole('button', { name: 'Xác nhận trả lại', exact: true }).click()
  await expect.poll(async () => (await reports(admin))[0]?.status).toBe('Returned')
  await checkAssignment?.('Returned')
  const notice = (await read(engineer, '/notifications')).find(item => item.subject === 'Báo cáo khảo sát cần chỉnh sửa')
  expect(notice?.message).toContain('#' + path.split('/').at(-1))
  expect(await read(admin, path + '/proposals')).toHaveLength(0)
  await ae.reload()
  if (onSite && returnOrder !== 'after-approval') {
    await button('Khảo sát và báo cáo').click()
    await transition('Bắt đầu quay về')
    await expect.poll(work).toBe('RETURNING')
    await checkAssignment?.('RETURNING')
    if (returnOrder === 'before-approval') {
      await transition('Xác nhận đã về trụ sở')
      await expect.poll(work).toBe('COMPLETED')
      await afterEarlyReturn?.()
    }
  }
  await button('Khảo sát và báo cáo').click()
  await ae.getByRole('link', { name: 'Chỉnh sửa báo cáo' }).click()
  const confirmation = ae.getByRole('dialog', { name: 'Chính sách CropFlex đã thay đổi' })
  await confirmation.getByRole('button', { name: 'Xác nhận chính sách mới' }).click()
  await ae.getByRole('button', { name: /1\. Thông tin/ }).click()
  await ae.getByLabel('Tên trang trại').fill('Vườn kiểm thử đã bổ sung')
  await button('Tiếp tục').click()
  await ae.getByRole('button', { name: /3\. Tổng hợp/ }).click()
  await submit()
  const [pending] = await reports(admin)
  expect(await read(admin, path + '/proposals')).toHaveLength(0)
  const beforeApproval = (await read(admin, '/admin/inventory/products')).find(item => item.id === type.id)
  expect(beforeApproval).toMatchObject({ availableQuantity: 2, heldQuantity: 0 })
  await setStock(0, 1)
  await reviewer.goto(detail + '/survey/' + pending.id)
  await reviewer.getByRole('button', { name: 'Phê duyệt báo cáo' }).click()
  const approvalDialog = reviewer.getByRole('dialog', { name: 'Xác nhận phê duyệt' })
  const shortage = reviewer.waitForResponse(r => r.url().endsWith('/online-report/review') && r.request().method() === 'POST')
  await approvalDialog.getByRole('button', { name: 'Xác nhận', exact: true }).click()
  expect((await shortage).status()).toBe(409)
  await expect(approvalDialog.getByRole('alert')).toContainText(/cần 2, khả dụng 1, thiếu 1/)
  await expect(approvalDialog.getByRole('alert')).toContainText(sku)
  await setStock(1, 0)
  await reviewer.goto(detail)
  await reviewer.getByRole('button', { name: 'Khảo sát', exact: true }).click()
  await expect(reviewer.getByRole('navigation', { name: 'Nội dung duyệt báo cáo' })).toBeVisible()
  await reviewer.getByRole('button', { name: 'Phê duyệt báo cáo' }).click()
  const approval = reviewer.waitForResponse(r => r.url().endsWith('/online-report/review') && r.request().method() === 'POST')
  await reviewer.getByRole('dialog').getByRole('button', { name: 'Xác nhận', exact: true }).click()
  expect((await approval).ok()).toBe(true)
  await expect.poll(async () => (await reports(admin))[0]?.status).toBe('Approved')
  if (onSite) {
    expect(await work()).toBe(returnOrder === 'after-approval' ? 'WAITING_RETURN'
      : returnOrder === 'before-approval' ? 'COMPLETED' : 'RETURNING')
    if (returnOrder !== 'before-approval') await checkAssignment?.('Approved')
  }
  const [approved, returned] = await reports(admin)
  expect(approved.revision).toBe(2)
  expect(approved.content.farmName).toBe('Vườn kiểm thử đã bổ sung')
  expect(returned.status).toBe('Returned')
  await reviewer.goto(detail + '/survey/' + approved.id)
  await reviewer.getByRole('button', { name: 'Phương án thuê', exact: true }).click()
  const expectedTotal = approved.content.zones.reduce((total, zone) =>
    total + (zone.cropFlexSnapshot?.zoneTotalVnd ?? zone.estimatedRentalTotalVnd), 0) +
    draft.content.farmDevices.devices.reduce((total, item) => total + item.monthlyRentVnd * item.quantity * 6, 0)
  await expect(reviewer.locator('.report-review-total')).toContainText(expectedTotal.toLocaleString('vi-VN') + ' ₫')
  await reviewer.getByRole('button', { name: 'Lịch sử báo cáo', exact: true }).click()
  const versions = reviewer.getByRole('table', { name: 'Lịch sử báo cáo' })
  await expect(versions.getByRole('link', { name: 'Phiên bản 2' })).toBeVisible()
  await versions.getByRole('link', { name: 'Phiên bản 1' }).click()
  await expect(reviewer).toHaveURL(new RegExp('/survey/' + returned.id + '$'))
  await expect(reviewer.getByText('Bổ sung ghi chú tại vườn.', { exact: false }).first()).toBeVisible()
  const snapshot = {
    packageCode: 'STANDARD', policyVersionId: policy.policyVersionId, policyVersionCode: policy.policyVersionCode,
    rentalBaseVnd: firstZoneTotal, enrollmentFeeVnd: enrollment.packageFee, supportLimitVnd: enrollment.supportLimit, zoneTotalVnd: enrollment.zoneTotal,
  }
  expect(approved.content.zones[0].cropFlexSnapshot).toMatchObject(snapshot)
  expect(returned.content.zones[0].cropFlexSnapshot).toEqual(approved.content.zones[0].cropFlexSnapshot)
  expect(approved.content.boundary).toEqual(draft.content.boundary)
  expect(approved.content.farmDevices).toEqual(returned.content.farmDevices)
  const farmRent = (draft.content.farmDevices?.devices ?? []).reduce((total, item) => total + item.monthlyRentVnd * item.quantity, 0) * 6
  expect(approved.content.farmDevices.pricing.rentalTotalVnd).toBe(farmRent)
  if (onSite) {
    expect(approved.content.verifiedFarmChecks).toEqual(draft.content.verifiedFarmChecks)
    expect(approved.content.zones[0].verifiedChecks).toEqual(draft.content.zones[0].verifiedChecks)
  }
  if (onSite) expect(approved.content.images).toEqual([{ contentType: 'image/png', dataBase64: surveyImage }])
  if (onSite) {
    expect((await read(engineer, visit)).current.arrivalImages).toHaveLength(1)
  } else {
    expect(approved.content.zones).toHaveLength(2)
    expect(await read(engineer, visit)).toMatchObject({ channel: 'ONLINE', current: null, history: [] })
  }
  expect(approved.content.zones[0]).toMatchObject({ key: draftZone.key, rentalMonths: 6, estimatedRentalTotalVnd: firstZoneTotal })
  const expectedDevices = [{ inventoryDeviceTypeId: type.id, publicContentId: product.id, quantity: 2, sku,
    monthlyRentVnd: 12000, measurementsJson: draftZone.deviceRecommendations[0].measurementsJson }]
  if (gateway) expectedDevices.push({ inventoryDeviceTypeId: gateway.type.id, publicContentId: gateway.product.id,
    quantity: 1, sku: gateway.sku, monthlyRentVnd: 4000 })
  expect(approved.content.zones[0].deviceRecommendations).toMatchObject(expectedDevices)
  if (onSite && returnOrder !== 'before-approval') {
    if (returnOrder === 'after-approval') {
      await ae.goto(detail)
      await button('Khảo sát và báo cáo').click()
      await transition('Bắt đầu quay về')
      await expect.poll(work).toBe('RETURNING')
      await checkAssignment?.('RETURNING')
    }
    await beforeReturn?.(approved)
    await button('Khảo sát và báo cáo').click()
    await transition('Xác nhận đã về trụ sở')
    await expect.poll(work).toBe('COMPLETED')
  }
  expect((await read(engineer, '/consultations/rental-catalog')).some(item => item.id === product.id)).toBe(Boolean(beforeReturn))
  const inventory = (await read(admin, '/admin/inventory/products')).find(item => item.id === type.id)
  expect(inventory).toMatchObject({ availableQuantity: beforeReturn ? 2 : 0, total: 2, heldQuantity: beforeReturn ? 0 : 2 })
}
