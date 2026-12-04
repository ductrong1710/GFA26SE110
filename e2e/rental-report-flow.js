import { expect } from '@playwright/test'
import { cropFlexEnrollment } from '../src/utils/cropFlex.js'

const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII='

export async function publishRentalFixture({ admin, read, write, suffix, monthlyRent = 12000 }) {
  const sku = 'REPORT-' + suffix
  const title = 'DHT11 kiểm thử ' + suffix
  await write(admin, '/admin/inventory/imports', { entries: [{ sku, deviceCode: sku + '-01', title,
    measurements: ['air_temperature', 'air_humidity'], technicalSpecifications: 'Fixture DHT11',
    image: { contentType: 'image/png', dataBase64: png } }] })
  await write(admin, '/admin/inventory/imports', { entries: [{ sku, deviceCode: sku + '-02' }] })
  const type = (await read(admin, '/admin/inventory/products')).find(item => item.sku === sku)
  const stock = await read(admin, '/admin/inventory/products/' + type.id + '/devices')
  const stockPath = '/admin/inventory/devices/' + stock[0].id + '/status'
  const setStock = (expectedStatus, status) => write(admin, stockPath,
    { expectedStatus, status, reason: 'Kiểm thử biến động tồn kho' }, 'PUT')
  const product = await write(admin, '/admin/public-devices', { expectedRevision: 0, inventoryDeviceTypeId: type.id,
    title: type.title, body: 'Thiết bị dùng cho bài kiểm thử', estimatedMonthlyRentVnd: monthlyRent, allowRental: true })
  await write(admin, '/admin/public-devices/' + product.id + '/publish', { expectedRevision: 1, confirmSpecifications: true })
  return { sku, title, type, product, setStock }
}

export async function verifyRentalReport({ ae, admin, engineer, request, api, path, detail, visit, version,
  auth, read, open, onSite, work, transition, rental, secondaryRental, beforeReturn, checkAssignment, returnOrder, afterEarlyReturn }) {
  const { sku, title, type, product, setStock } = rental
  const quantityLabel = 'Số lượng ' + title
  const button = name => ae.getByRole('button', { name, exact: true })
  await ae.getByRole('link', { name: onSite ? 'Tạo báo cáo khảo sát' : 'Tiếp tục lập báo cáo' }).click()
  await ae.getByLabel('Tên trang trại').fill('Vườn kiểm thử báo cáo')
  await ae.getByLabel('Cây trồng chính').fill('Mít')
  await ae.getByLabel('Tình trạng trang trại').fill('Đang canh tác')
  await ae.getByLabel('Nhu cầu giám sát', { exact: true }).fill('Nhiệt độ và độ ẩm')
  await ae.getByLabel('Diện tích khai báo').fill('2')
  await ae.getByLabel('Thời gian lắp đặt mong muốn').fill('2099-01-12T09:30')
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
  await ae.getByRole('button', { name: /tạo zone thủ công/i }).click()
  const zone = ae.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
  await zone.getByLabel('Tên khu vực').fill('Zone tại vườn')
  await zone.getByLabel('Loại cây trồng').fill('Mít')
  await zone.getByLabel('Tuổi cây hoặc giai đoạn sinh trưởng').fill('Trưởng thành')
  await zone.getByLabel('Mô tả khu vực').fill('Gần lối đi')
  await zone.getByLabel('Tình trạng cây trồng').fill('Tốt')
  await zone.getByLabel('Nguồn điện', { exact: true }).selectOption('GRID')
  await zone.getByLabel('Diện tích dự kiến (ha)').fill('1')
  await zone.getByLabel('Ghi chú kỹ thuật').fill('Đặt cạnh luống thử.')
  const quantity = zone.getByLabel(quantityLabel)
  await quantity.fill('2')
  for (const measurement of ['Nhiệt độ không khí', 'Độ ẩm không khí']) {
    await zone.getByRole('button', { name: 'Lọc thiết bị phù hợp' }).click()
    await zone.locator('[popover]').getByRole('button', { name: measurement, exact: true }).click()
    await expect(quantity).toHaveValue('2')
  }
  await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
  await expect(zone.getByText(/Tổng dự kiến: 144.000/)).toBeVisible()
  const policy = await read(engineer, path + '/crop-flex-policy')
  const enrollment = cropFlexEnrollment(144000, policy.standard)
  const standard = dialog => dialog.getByRole('radio', { name: /^CropFlex Standard/ })
  await standard(zone).check()
  await button('Lưu khu vực').click()
  await button('Thêm khu vực').click()
  await ae.getByRole('button', { name: /tạo zone thủ công/i }).click()
  await expect(zone.getByLabel(quantityLabel)).toHaveAttribute('max', '0')
  if (onSite) {
    await zone.getByRole('button', { name: 'Hủy', exact: true }).click()
  } else {
    await zone.getByLabel('Tên khu vực').fill('Zone thứ hai')
    await zone.getByLabel('Loại cây trồng').fill('Mít')
    await zone.getByLabel('Tuổi cây hoặc giai đoạn sinh trưởng').fill('Trưởng thành')
    await zone.getByLabel('Mô tả khu vực').fill('Cuối vườn')
    await zone.getByLabel('Tình trạng cây trồng').fill('Tốt')
    await zone.getByLabel('Nguồn điện', { exact: true }).selectOption('GRID')
    await zone.getByLabel('Diện tích dự kiến (ha)').fill('0.5')
    await zone.getByLabel('Ghi chú kỹ thuật').fill('Theo dõi bằng dữ liệu sẵn có.')
    await zone.getByLabel('Số lượng ' + secondaryRental.title).fill('1')
    await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
    await button('Lưu khu vực').click()
  }
  await ae.locator('.online-zone-row').filter({ hasText: 'Zone tại vườn' }).click()
  await button('Chỉnh sửa thông tin').click()
  const edit = ae.getByRole('dialog', { name: 'Chỉnh sửa thông tin khu vực' })
  await expect(edit.getByLabel(quantityLabel)).toHaveAttribute('max', '2')
  await expect(edit.getByLabel(quantityLabel)).toHaveValue('2')
  await expect(standard(edit)).toBeChecked()
  await edit.getByRole('button', { name: 'Hủy', exact: true }).click()
  await button('Tiếp tục').click()
  await button('Lưu nháp').click()
  const reports = account => read(account, path + '/online-report')
  await expect.poll(async () => {
    const [saved] = await reports(engineer)
    return { status: saved?.status, zones: saved?.content.zones.length }
  }).toEqual({ status: 'Draft', zones: onSite ? 1 : 2 })
  const [draft] = await reports(engineer)
  const draftZone = draft.content.zones[0]
  expect(draftZone.cropFlex).toMatchObject({ packageCode: 'STANDARD', policyVersionId: policy.policyVersionId })
  expect(draftZone.deviceRecommendations).toHaveLength(1)
  expect(draftZone.deviceRecommendations[0]).toMatchObject({ inventoryDeviceTypeId: type.id, publicContentId: product.id,
    quantity: 2, sku, monthlyRentVnd: 12000 })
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
    await button('Gửi Admin phê duyệt').click()
    await button('Xác nhận gửi báo cáo').click()
    await expect(ae.getByRole('link', { name: 'Xem báo cáo', exact: true })).toBeVisible()
  }
  await submit()
  if (onSite) await expect.poll(work).toBe('WAITING_RETURN')
  await checkAssignment?.('Pending')
  const reviewer = await open(admin)
  await reviewer.getByRole('link', { name: 'Xem chi tiết báo cáo' }).click()
  await reviewer.getByRole('button', { name: 'Trả lại báo cáo' }).click()
  await reviewer.getByLabel('Lý do chỉnh sửa').fill('Bổ sung ghi chú tại vườn.')
  await reviewer.getByRole('dialog').getByRole('button', { name: 'Xác nhận', exact: true }).click()
  await expect.poll(async () => (await reports(admin))[0]?.status).toBe('Returned')
  await checkAssignment?.('Returned')
  const notice = (await read(engineer, '/notifications')).find(item => item.subject === 'Báo cáo khảo sát cần chỉnh sửa')
  expect(notice?.message).toContain('#' + path.split('/').at(-1))
  expect(await read(admin, path + '/proposals')).toHaveLength(0)
  await ae.reload()
  if (onSite && returnOrder !== 'after-approval') {
    await transition('Bắt đầu quay về')
    await expect.poll(work).toBe('RETURNING')
    await checkAssignment?.('RETURNING')
    if (returnOrder === 'before-approval') {
      await transition('Xác nhận đã về trụ sở')
      await expect.poll(work).toBe('COMPLETED')
      await afterEarlyReturn?.()
    }
  }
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
  await reviewer.getByRole('link', { name: 'Xem chi tiết báo cáo' }).click()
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
  await expect(reviewer.getByRole('combobox', { name: 'Lịch sử phiên bản' }).locator('option')).toHaveCount(2)
  const snapshot = {
    packageCode: 'STANDARD', policyVersionId: policy.policyVersionId, policyVersionCode: policy.policyVersionCode,
    rentalBaseVnd: 144000, enrollmentFeeVnd: enrollment.packageFee, supportLimitVnd: enrollment.supportLimit, zoneTotalVnd: enrollment.zoneTotal,
  }
  expect(approved.content.zones[0].cropFlexSnapshot).toMatchObject(snapshot)
  expect(returned.content.zones[0].cropFlexSnapshot).toEqual(approved.content.zones[0].cropFlexSnapshot)
  expect(approved.content.boundary).toEqual(draft.content.boundary)
  if (onSite) expect(approved.content.images).toEqual([{ contentType: 'image/png', dataBase64: surveyImage }])
  if (onSite) {
    expect((await read(engineer, visit)).current.arrivalImages).toHaveLength(1)
  } else {
    expect(approved.content.zones).toHaveLength(2)
    expect(await read(engineer, visit)).toMatchObject({ channel: 'ONLINE', current: null, history: [] })
  }
  expect(approved.content.zones[0]).toMatchObject({ key: draftZone.key, rentalMonths: 6, estimatedRentalTotalVnd: 144000,
    deviceRecommendations: [{ inventoryDeviceTypeId: type.id, publicContentId: product.id, quantity: 2, sku,
      monthlyRentVnd: 12000, measurementsJson: draftZone.deviceRecommendations[0].measurementsJson }] })
  if (onSite && returnOrder !== 'before-approval') {
    if (returnOrder === 'after-approval') {
      await ae.goto(detail)
      await transition('Bắt đầu quay về')
      await expect.poll(work).toBe('RETURNING')
      await checkAssignment?.('RETURNING')
    }
    await beforeReturn?.(approved)
    await transition('Xác nhận đã về trụ sở')
    await expect.poll(work).toBe('COMPLETED')
  }
  expect((await read(engineer, '/consultations/rental-catalog')).some(item => item.id === product.id)).toBe(Boolean(beforeReturn))
  const inventory = (await read(admin, '/admin/inventory/products')).find(item => item.id === type.id)
  expect(inventory).toMatchObject({ availableQuantity: beforeReturn ? 2 : 0, total: 2, heldQuantity: beforeReturn ? 0 : 2 })
}
