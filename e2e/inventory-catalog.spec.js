import { postFixtureAccount } from './account-mail.js'
import { expect, test } from '@playwright/test'
import { publishFarmKitFixture, farmKitProposal } from './rental-report-flow.js'

const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=', 'base64')

test.use({ actionTimeout: 10000 })

test('Inventory, Homepage and rental survey use the same SKU', async ({ page, request, browser }) => {
  const origin = process.env.E2E_API_URL
  test.skip(origin !== 'http://127.0.0.1:5189' || !process.env.TEST_POSTGRES_CONNECTION, 'Cần PostgreSQL tạm')
  const login = await request.post(origin + '/api/auth/login', { data: { email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD } })
  expect(login.ok()).toBeTruthy()
  const { data: account } = await login.json()
  const headers = { Authorization: 'Bearer ' + account.accessToken }
  const sku = 'BROWSER-' + Date.now()
  const imported = await request.post(origin + '/api/admin/inventory/imports', {
    headers, data: { entries: [{ sku, deviceCode: '000-' + sku, title: 'Cảm biến kiểm thử',
      measurements: ['Độ pH đất'], technicalSpecifications: 'Dải đo kiểm thử\nĐiều kiện sử dụng',
      image: { contentType: 'image/png', dataBase64: png.toString('base64') } }] },
  })
  expect(imported.ok(), await imported.text()).toBeTruthy()
  for (let index = 0; index < 20; index++) {
    const extraSku = sku + '-' + index
    const extra = await request.post(origin + '/api/admin/inventory/imports', {
      headers, data: { newType: true, entries: [{ sku: extraSku, deviceCode: extraSku, title: 'Thiết bị phụ ' + index,
        image: { contentType: 'image/png', dataBase64: png.toString('base64') } }] },
    })
    expect(extra.ok(), await extra.text()).toBeTruthy()
  }
  await page.addInitScript(account => {
    if (!localStorage.getItem('smartfarm.api.session')) localStorage.setItem('smartfarm.api.session', JSON.stringify(account))
  }, account)
  await page.goto('/app/inventory')
  await page.getByRole('button', { name: 'Trang 3', exact: true }).click()
  await expect(page.getByRole('table', { name: 'Tồn kho thiết bị' }).getByRole('row')).toHaveCount(2)
  await page.getByRole('button', { name: 'Trang 1', exact: true }).click()
  await page.getByRole('button', { name: 'Nhập kho', exact: true }).click()
  await page.getByRole('button', { name: 'Nhập Excel', exact: true }).click()
  await expect(page.getByText(/Place over Cells/)).toBeVisible()
  const download = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Tải Excel mẫu' }).click()
  expect(await (await download).failure()).toBeNull()
  await page.getByRole('dialog').getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await expect(page.getByRole('button', { name: 'Danh mục thiết bị', exact: true })).toHaveCount(0)
  const row = page.getByRole('row').filter({ has: page.getByText(sku, { exact: true }) })
  await expect(row.locator('img')).toBeVisible()
  await row.getByRole('button', { name: 'Chỉnh sửa' }).click()
  const edit = page.getByRole('dialog', { name: 'Chỉnh sửa loại thiết bị' })
  await expect(edit.getByLabel('SKU')).toHaveAttribute('readonly')
  await edit.getByLabel('Tên thiết bị').fill('Cảm biến đã đổi tên')
  await edit.getByLabel('Chức năng đo').fill('Độ pH đất; Độ dẫn điện')
  await edit.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await expect(row).toContainText('Độ dẫn điện')
  await page.getByLabel('Tìm theo SKU, tên hoặc chức năng đo').fill(sku)
  await row.getByRole('link', { name: 'Xem chi tiết' }).click()
  await page.waitForURL(/\/app\/inventory\/\d+\?q=/)
  await expect(page.getByRole('table', { name: 'Thiết bị vật lý' })).toContainText('000-' + sku)
  await page.reload()
  await expect(page.getByRole('table', { name: 'Thiết bị vật lý' })).toContainText('000-' + sku)
  await page.getByRole('button', { name: 'Nhập thêm thiết bị', exact: true }).click()
  const extraImport = page.getByRole('dialog', { name: 'Nhập thêm thiết bị' })
  await expect(extraImport.getByText(sku, { exact: false }).first()).toBeVisible()
  await extraImport.getByRole('button', { name: 'Đóng hộp thoại' }).click()
  await expect(page.getByRole('table', { name: 'Thiết bị vật lý' }).getByRole('row')).toHaveCount(2)
  await page.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Quản lý kho' }).click()
  await expect(page.getByLabel('Tìm theo SKU, tên hoặc chức năng đo')).toHaveValue(sku)
  await expect(row).toContainText('Cảm biến đã đổi tên')
  await expect(row.locator('img')).toBeVisible()
  await page.goto('/app/settings')
  await page.getByRole('button', { name: 'Thiết bị', exact: true }).click()
  await page.getByRole('button', { name: 'Đăng sản phẩm' }).click()
  const posting = page.getByRole('dialog')
  for (const viewport of [{ width: 1366, height: 768 }, { width: 1920, height: 1080 }]) {
    await page.setViewportSize(viewport)
    await expect(posting.getByRole('button', { name: 'Tiếp tục' })).toBeInViewport()
    await expect(posting.getByRole('table').locator('tbody tr')).toHaveCount(5)
    await expect(posting.getByRole('button', { name: 'Tiếp tục' })).toBeDisabled()
  }
  await posting.getByRole('button', { name: 'Hủy' }).click()
  const inventory = await request.get(origin + '/api/admin/inventory/publication-candidates', { headers })
  const inventoryResponse = await inventory.json()
  for (const size of [0, 2, 5, 6, 20, 21]) {
    const inventoryPath = '**/api/admin/inventory/publication-candidates'
    await page.route(inventoryPath, route => route.request().method() !== 'GET' ? route.continue() :
      route.fulfill({ headers: { 'access-control-allow-origin': new URL(page.url()).origin },
        json: { ...inventoryResponse, data: inventoryResponse.data.slice(0, size) } }))
    await page.reload()
    await page.getByRole('button', { name: 'Thiết bị', exact: true }).click()
    await page.getByRole('button', { name: 'Đăng sản phẩm' }).click()
    const picker = posting.getByRole('table', { name: 'Thiết bị trong kho' })
    if (size === 0) await expect(picker.getByText('Không có thiết bị đủ điều kiện để đăng sản phẩm mới.')).toBeVisible()
    else await expect(picker.getByRole('radio')).toHaveCount(Math.min(size, 5))
    if (size > 5) {
      await posting.getByRole('button', { name: 'Trang cuối cùng' }).click()
      await expect(picker.getByRole('radio')).toHaveCount(size % 5 || 5)
    }
    await expect(posting.getByRole('button', { name: 'Tiếp tục' })).toBeInViewport()
    await posting.getByRole('button', { name: 'Hủy' }).click()
    await page.unroute(inventoryPath)
  }
  await page.reload()
  await page.getByRole('button', { name: 'Thiết bị', exact: true }).click()
  await page.getByRole('button', { name: 'Đăng sản phẩm' }).click()
  const search = posting.getByLabel('Tìm thiết bị trong kho')
  const choice = posting.getByRole('radio', { name: 'Chọn ' + sku, exact: true })
  const choices = posting.getByRole('table').getByRole('radio')
  const nextStep = posting.getByRole('button', { name: 'Tiếp tục' })
  await search.fill('DO  DAN DIEN')
  await search.press('Enter')
  await expect(choices).toHaveCount(1)
  await choice.click()
  await expect(choice).toBeChecked()
  await choice.click()
  await expect(choice).not.toBeChecked()
  await expect(nextStep).toBeDisabled()
  const bounds = await posting.boundingBox()
  await search.fill('khong ton tai xyz')
  await posting.getByRole('button', { name: 'Tìm kiếm' }).click()
  await expect(posting.getByText('Không tìm thấy thiết bị phù hợp.')).toBeVisible()
  expect(await posting.boundingBox()).toEqual(bounds)
  await posting.getByRole('button', { name: 'Xóa từ khóa' }).click()
  await expect(choices).toHaveCount(5)
  await choice.click()
  const other = choices.nth(1)
  await other.click()
  await expect(other).toBeChecked()
  await expect(choice).not.toBeChecked()
  await choice.click()
  await posting.getByRole('button', { name: 'Trang 2', exact: true }).click()
  await expect(posting.getByRole('button', { name: 'Tiếp tục' })).toBeEnabled()
  await posting.getByRole('button', { name: 'Tiếp tục' }).click()
  await expect(posting.locator('input[type=file]')).toHaveCount(0)
  await posting.getByRole('checkbox', { name: /Đã đối chiếu thông số/ }).check()
  await posting.getByLabel('Mô tả giới thiệu sản phẩm').fill('Mô tả kiểm thử')
  await posting.getByLabel('Giá thuê mỗi thiết bị/tháng (VNĐ)').fill('15000')
  const publishPath = '**/api/admin/public-devices/*/publish'
  await page.route(publishPath, route => route.request().method() !== 'POST' ? route.continue() :
    route.fulfill({ status: 409, headers: { 'access-control-allow-origin': new URL(page.url()).origin },
      json: { message: 'Tạm thời không thể công khai.' } }))
  await posting.getByRole('button', { name: 'Công khai sản phẩm' }).click()
  await expect(posting.getByRole('alert')).toContainText('Đã lưu bản nháp')
  await expect(posting.getByLabel('Mô tả giới thiệu sản phẩm')).toHaveValue('Mô tả kiểm thử')
  const drafts = (await (await request.get(origin + '/api/public-devices')).json()).data
  expect(drafts.some(product => product.sku === sku)).toBe(false)
  await page.unroute(publishPath)
  await posting.getByRole('button', { name: 'Công khai sản phẩm' }).click()
  await expect(row).toContainText('Đang hiển thị')
  await page.getByRole('button', { name: 'Đăng sản phẩm' }).click()
  await expect(posting.getByRole('table').getByRole('radio').first()).toBeVisible()
  await expect(posting.getByRole('button', { name: 'Chọn ' + sku, exact: true })).toHaveCount(0)
  await posting.getByRole('button', { name: 'Hủy' }).click()
  for (const path of ['/', '/thiet-bi']) {
    await page.goto(path)
    const card = page.locator('.homepage-equipment-card').filter({ hasText: 'Cảm biến đã đổi tên' })
    await expect(card).toContainText('Độ dẫn điện')
    await expect(card).toContainText('Còn 1 thiết bị')
    await card.locator('img').scrollIntoViewIfNeeded()
    await expect.poll(() => card.locator('img').evaluate(image => image.naturalWidth)).toBeGreaterThan(0)
  }
  const publicProductsBefore = (await (await request.get(origin + '/api/public-devices')).json()).data
  const published = publicProductsBefore.find(product => product.sku === sku)
  const imagePath = origin + '/api/public-devices/' + published.id + '/image'
  const originalImage = await request.get(imagePath)
  expect(await originalImage.body()).toEqual(png)
  const updatedImage = await page.evaluate(() => {
    const canvas = document.createElement('canvas')
    canvas.width = 12
    canvas.height = 8
    const context = canvas.getContext('2d')
    context.fillStyle = '#176143'
    context.fillRect(0, 0, canvas.width, canvas.height)
    return canvas.toDataURL().split(',')[1]
  })
  await page.goto('/app/inventory')
  await page.getByLabel('Tìm theo SKU, tên hoặc chức năng đo').fill(sku)
  await row.getByRole('button', { name: 'Chỉnh sửa' }).click()
  const imageEditor = page.getByRole('dialog', { name: 'Chỉnh sửa loại thiết bị' })
  const imageField = imageEditor.locator('input[type=file]')
  const imageFile = {
    name: 'updated.png', mimeType: 'image/png', buffer: Buffer.from(updatedImage, 'base64'),
  }
  await imageField.setInputFiles({ name: 'invalid.txt', mimeType: 'text/plain', buffer: Buffer.from('invalid') })
  await expect(imageEditor.getByRole('alert')).toContainText('PNG hoặc JPEG')
  await imageField.setInputFiles({ ...imageFile, buffer: Buffer.alloc(2 * 1024 * 1024 + 1) })
  await expect(imageEditor.getByRole('alert')).toContainText('2 MiB')
  await imageField.setInputFiles(imageFile)
  await expect(imageEditor.getByAltText('Ảnh vừa chọn')).toBeVisible()
  await imageEditor.getByRole('button', { name: 'Xóa ảnh vừa chọn' }).click()
  await expect.poll(() => imageEditor.locator('img').evaluate(image => image.naturalWidth)).toBe(1)
  await imageField.setInputFiles(imageFile)
  await imageEditor.getByRole('button', { name: 'Hủy' }).click()
  expect(await (await request.get(imagePath)).body()).toEqual(png)
  await row.getByRole('button', { name: 'Chỉnh sửa' }).click()
  await imageField.setInputFiles(imageFile)
  await imageEditor.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await expect(imageEditor).toHaveCount(0)
  const moreRecent = await request.get(imagePath)
  expect(moreRecent.headers()['cache-control']).toContain('no-store')
  expect(await moreRecent.body()).toEqual(Buffer.from(updatedImage, 'base64'))
  const publicProductsAfter = (await (await request.get(origin + '/api/public-devices')).json()).data
  expect(publicProductsAfter.find(product => product.id === published.id)).toEqual(published)
  await page.goto('/')
  const refreshedCard = page.locator('.homepage-equipment-card').filter({ hasText: 'Cảm biến đã đổi tên' })
  await refreshedCard.locator('img').scrollIntoViewIfNeeded()
  await expect.poll(() => refreshedCard.locator('img').evaluate(image => image.naturalWidth)).toBe(12)
  await refreshedCard.getByRole('link', { name: 'Xem chi tiết' }).click()
  await expect(page).toHaveURL(/\/thiet-bi\/\d+$/)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Cảm biến đã đổi tên' })).toBeVisible()
  await expect(page.locator('.equipment-detail-description')).toContainText('Mô tả kiểm thử')
  await expect.poll(() => page.locator('.equipment-detail-image img').evaluate(image => image.naturalWidth)).toBe(12)
  await page.getByRole('link', { name: 'Đăng ký tư vấn thiết bị' }).click()
  await expect(page.getByLabel(/Mô tả nhu cầu/)).toHaveValue('Thiết bị quan tâm: Cảm biến đã đổi tên')

  const email = sku.toLowerCase() + '@example.test'
  const password = 'Isolated-test-2026!'
  const created = await postFixtureAccount(request, origin + '/api/users', { headers, data: {
    email, password, fullName: 'Kỹ sư kiểm thử', roles: ['FarmEngineer'],
  } })
  expect(created.ok(), await created.text()).toBeTruthy()
  const { data: engineer } = await created.json()
  const intake = await request.post(origin + '/api/consultations', { data: {
    customerName: 'Khách hàng kiểm thử', phone: '0901234567', email: 'farm@example.test',
    farmLocation: 'Cần Thơ', farmArea: 3, cropType: 'Cà phê', preferredChannel: 'ONLINE',
    serviceNeed: 'Theo dõi độ pH', content: 'Cần tư vấn thiết bị kiểm thử',
  } })
  expect(intake.ok(), await intake.text()).toBeTruthy()
  const { data: consultation } = await intake.json()
  const assigned = await request.post(origin + '/api/consultations/' + consultation.id + '/assign', {
    headers, data: { engineerId: engineer.id },
  })
  expect(assigned.ok(), await assigned.text()).toBeTruthy()
  const session = await request.post(origin + '/api/auth/login', { data: { email, password } })
  expect(session.ok()).toBeTruthy()
  const { data: engineerAccount } = await session.json()
  // Seed after catalog and pagination checks so their fixture counts stay unchanged.
  async function write(actor, path, data, method = 'POST') {
    const response = await request.fetch(origin + '/api' + path, {
      method, headers: { Authorization: 'Bearer ' + actor.accessToken }, data,
    })
    expect(response.ok(), await response.text()).toBe(true)
    return response.status() === 204 ? null : (await response.json()).data
  }
  const read = (actor, path) => write(actor, path, undefined, 'GET')
  const farmKit = await publishFarmKitFixture({ admin: account, engineer: engineerAccount, read, write, suffix: sku })
  const ae = await browser.newPage({ baseURL: new URL(page.url()).origin, viewport: { width: 1920, height: 1080 } })
  try {
    const button = name => ae.getByRole('button', { name, exact: true })
    const submit = async () => {
      await button('Gửi quản trị viên phê duyệt').click()
      await button('Xác nhận gửi báo cáo').click()
      await button('Khảo sát và báo cáo').click()
      await expect(ae.getByRole('link', { name: 'Xem báo cáo', exact: true })).toBeVisible()
    }
    await ae.addInitScript(account => {
      if (!localStorage.getItem('smartfarm.api.session')) localStorage.setItem('smartfarm.api.session', JSON.stringify(account))
    }, engineerAccount)
    await ae.goto('/app/consultations/' + consultation.id)
    const breadcrumb = ae.getByRole('navigation', { name: 'Đường dẫn' })
    await expect(breadcrumb.locator('[aria-current="page"]')).toHaveText('Công việc tư vấn #' + consultation.id)
    await breadcrumb.getByRole('link', { name: 'Công việc được giao' }).click()
    await expect(ae).toHaveURL(/\/app\/consultations$/)
    await ae.goto('/app/consultations/' + consultation.id)
    await ae.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
    await ae.getByRole('button', { name: 'Đổi hình thức', exact: true }).click()
    await ae.getByRole('radio', { name: 'Tư vấn trực tuyến' }).check()
    await expect(ae.getByRole('button', { name: 'Xác nhận thay đổi' })).toBeDisabled()
    await ae.getByRole('dialog').getByRole('button', { name: 'Hủy', exact: true }).click()
    await button('Khảo sát và báo cáo').click()
    await ae.getByRole('link', { name: 'Tạo báo cáo khảo sát' }).click()
    await ae.getByLabel('Tên trang trại').fill('Trang trại kiểm thử')
    await ae.getByLabel('Cây trồng chính').fill('Cà phê')
    await ae.getByLabel('Tình trạng trang trại').fill('Đang hoạt động')
    await ae.getByLabel('Nhu cầu giám sát', { exact: true }).fill('Theo dõi độ pH')
    const installationDay = new Date(Date.now() + 14 * 86400000).toISOString().slice(0, 10)
    const installationDisplay = installationDay.split('-').reverse().join('/') + ' 09:30'
    const installationAt = Date.parse(installationDay + 'T09:30:00+07:00')
    const installationField = ae.getByLabel('Thời gian lắp đặt mong muốn')
    await installationField.fill(installationDisplay)
    await installationField.press('Enter')
    await expect(installationField).toHaveValue(installationDisplay)
    await button('Tiếp tục').click()
    await button('Vẽ ranh giới trang trại').click()
    const map = ae.locator('.online-report-grid > .online-report-map .online-report-leaflet')
    for (const position of [{ x: 90, y: 110 }, { x: 240, y: 140 }, { x: 240, y: 310 }])
      await map.click({ position })
    await button('Hoàn tất ranh giới').click()
    await button('Thêm khu vực').click()
    await ae.getByRole('button', { name: /tạo khu vực thủ công/i }).click()
    const zone = ae.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })
    await zone.getByLabel('Tên khu vực').fill('Khu vực kiểm thử')
    await zone.getByLabel('Loại cây trồng').fill('Cà phê')
    await zone.getByLabel('Tuổi cây hoặc giai đoạn sinh trưởng').fill('Trưởng thành')
    await zone.getByLabel('Mô tả khu vực').fill('Vườn phía nam')
    await zone.getByLabel('Tình trạng cây trồng').fill('Đang sinh trưởng')
    await zone.getByRole('combobox', { name: 'Nguồn điện', exact: true }).selectOption('GRID')
    const option = zone.locator('.online-rental-product').filter({ hasText: 'Cảm biến đã đổi tên' })
    await expect(option).toHaveCount(1)
    await expect.poll(() => option.locator('img').evaluate(image => image.naturalWidth)).toBe(12)
    await zone.getByRole('button', { name: 'Tăng Cảm biến đã đổi tên' }).click()
    await expect(zone.getByRole('button', { name: 'Tăng Cảm biến đã đổi tên' })).toBeDisabled()
    await zone.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
    await expect(zone).toContainText(/90[.\s]000/)
    await zone.getByLabel('Diện tích dự kiến (ha)').fill('1')
    await zone.getByLabel('Ghi chú kỹ thuật').fill('Đặt cạnh luống cây để theo dõi định kỳ.')
    await zone.getByRole('button', { name: 'Lưu khu vực', exact: true }).click()
    await expect(zone).toHaveCount(0)
    await button('Tiếp tục').click()
    const draftSaved = ae.waitForResponse(response => response.url().endsWith('/api/consultations/' + consultation.id + '/online-report/draft') && response.request().method() === 'PUT')
    await button('Lưu nháp').click()
    const savedDraft = await draftSaved
    expect(savedDraft.ok(), await savedDraft.text()).toBe(true)
    const reportDraft = (await savedDraft.json()).data
    expect(Date.parse(reportDraft.content.requestedInstallationAt)).toBe(installationAt)
    const withFarm = await write(engineerAccount, '/consultations/' + consultation.id + '/online-report/draft', {
      expectedVersion: reportDraft.version,
      content: { ...reportDraft.content, farmDevices: farmKitProposal(farmKit) },
    }, 'PUT')
    expect(withFarm.content.farmDevices.devices).toMatchObject(farmKit.map(item => ({
      publicContentId: item.product.id, quantity: 1, deploymentRole: item.type.deploymentRole,
    })))
    expect(withFarm.content.farmDevices.pricing.rentalTotalVnd).toBe(150000)
    expect(withFarm.content.zones[0].rentalMonths).toBe(6)
    await expect(ae.getByText(/Đã lưu bản nháp/).first()).toBeVisible()
    await ae.reload()
    await expect(button('Gửi quản trị viên phê duyệt')).toBeVisible()
    // The API captures zone prices on submission, after revalidating the catalog.
    const snapshot = ae.waitForResponse(response => response.url().endsWith('/api/consultations/' + consultation.id + '/online-report/submit') && response.request().method() === 'POST')
    await submit()
    expect((await (await snapshot).json()).data.content.zones[0].estimatedRentalTotalVnd).toBe(90000)

    await page.goto('/app/consultations/' + consultation.id)
    await page.getByRole('button', { name: 'Khảo sát', exact: true }).click()
    await expect(page.getByRole('navigation', { name: 'Nội dung duyệt báo cáo' })).toBeVisible()
    await page.getByRole('button', { name: 'Phương án thuê', exact: true }).click()
    await expect(page.locator('.report-review-total').filter({ hasText: 'Tổng chi phí thuê dự kiến' })).toContainText('240.000 ₫')
    await page.getByRole('button', { name: 'Trả lại báo cáo' }).click()
    const returnDialog = page.getByRole('dialog', { name: 'Trả lại báo cáo', exact: true })
    await returnDialog.getByLabel('Lý do trả lại (bắt buộc)').fill('Bổ sung ghi chú cho khu vực kiểm thử.')
    await returnDialog.getByRole('button', { name: 'Xác nhận trả lại', exact: true }).click()
    await page.getByRole('button', { name: 'Khảo sát', exact: true }).click()
    await expect(page.getByText(/Yêu cầu chỉnh sửa/).first()).toBeVisible()
    await ae.reload()
    await button('Khảo sát và báo cáo').click()
    await ae.getByRole('link', { name: 'Chỉnh sửa báo cáo' }).click()
    await ae.getByRole('button', { name: '3. Tổng hợp và gửi báo cáo' }).click()
    await submit()
  } finally {
    await ae.close()
  }
  await page.goto('/app/consultations/' + consultation.id)
  await page.getByRole('button', { name: 'Khảo sát', exact: true }).click()
  await expect(page.getByRole('navigation', { name: 'Nội dung duyệt báo cáo' })).toBeVisible()
  await page.getByRole('button', { name: 'Phê duyệt báo cáo' }).click()
  await page.getByRole('dialog', { name: 'Xác nhận phê duyệt' }).getByRole('button', { name: 'Xác nhận', exact: true }).click()
  await expect(page.getByText(/Đã phê duyệt/).first()).toBeVisible()
  const publicCatalog = await request.get(origin + '/api/public-devices')
  const { data: publicProducts } = await publicCatalog.json()
  expect(publicProducts.find(product => product.sku === sku)?.availableQuantity).toBe(0)
  const proposals = await request.get(origin + '/api/consultations/' + consultation.id + '/proposals', { headers })
  expect(proposals.ok()).toBe(true)
  const [proposal] = (await proposals.json()).data
  const deposit = await request.get(origin + '/api/consultations/' + consultation.id +
    '/proposals/' + proposal.id + '/deposit-payment/details', { headers })
  expect(deposit.ok()).toBe(true)
  const { data: payment } = await deposit.json()
  expect(payment.holds.find(hold => hold.id === payment.currentHoldId)).toMatchObject({ status: 'Temporary' })
  await page.goto('/app/inventory')
  await page.getByLabel('Tìm theo SKU, tên hoặc chức năng đo').fill(sku)
  await row.getByRole('link', { name: 'Xem chi tiết' }).click()
  for (const viewport of [{ width: 1366, height: 768 }, { width: 1920, height: 1080 }]) {
    await page.setViewportSize(viewport)
    await page.getByRole('button', { name: 'Nhập thêm thiết bị', exact: true }).click()
    const modal = page.getByRole('dialog', { name: 'Nhập thêm thiết bị' })
    await expect(modal.getByRole('button', { name: 'Xác nhận nhập kho' })).toBeInViewport()
    expect(await modal.locator('.inventory-add-device-body').evaluate(el => el.scrollHeight <= el.clientHeight)).toBe(true)
    await expect(modal.getByRole('button', { name: 'Nhập thủ công' })).toHaveCount(0)
    await modal.getByRole('button', { name: 'Hủy' }).click()
  }
  await page.getByRole('button', { name: 'Nhập thêm thiết bị', exact: true }).click()
  const modal = page.getByRole('dialog', { name: 'Nhập thêm thiết bị' })
  await modal.getByLabel('Cách cấp mã').selectOption('list')
  const serial = modal.getByLabel('Mã số sê-ri')
  await modal.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
  await expect(modal.getByRole('alert')).toContainText('Vui lòng nhập mã số sê-ri')
  await serial.fill('000-' + sku)
  await modal.getByLabel('Giá nhập').fill('28000')
  await modal.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
  await expect(modal.getByRole('alert')).toContainText('đã có trong kho')
  await expect(modal.getByLabel('Giá nhập')).toHaveValue('28000')
  await serial.fill('001-' + sku)
  await modal.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
  await expect(modal).toContainText('001-' + sku)
  await modal.getByRole('button', { name: 'Hoàn tất' }).click()
  await expect(modal).toHaveCount(0)
  await expect(page.getByRole('table', { name: 'Thiết bị vật lý' })).toContainText('001-' + sku)
  await expect(page.locator('.inventory-detail-stats')).toContainText('28.000')
  const detailAfterImport = (await (await request.get(origin + '/api/public-devices/' + published.id)).json()).data
  expect(detailAfterImport).toMatchObject({ id: published.id, availableQuantity: 1,
    estimatedMonthlyRentVnd: published.estimatedMonthlyRentVnd, body: published.body })
  const aeCatalog = (await (await request.get(origin + '/api/consultations/rental-catalog', {
    headers: { Authorization: 'Bearer ' + engineerAccount.accessToken },
  })).json()).data
  expect(aeCatalog.find(product => product.id === published.id)?.availableQuantity).toBe(1)
  await page.goto('/')
  await expect(page.locator('.homepage-equipment-card').filter({ hasText: 'Cảm biến đã đổi tên' })).toContainText('Còn 1 thiết bị')
  for (const role of ['FarmOwner', 'Technician']) {
    const email = `${role.toLowerCase()}-${sku.toLowerCase()}@example.test`
    const created = await postFixtureAccount(request, origin + '/api/users', { headers, data: { email, password, fullName: role, roles: [role] } })
    expect(created.ok(), await created.text()).toBeTruthy()
    const login = await request.post(origin + '/api/auth/login', { data: { email, password } })
    expect(login.ok()).toBeTruthy()
    const visitor = await browser.newPage()
    try {
      await visitor.addInitScript(account => localStorage.setItem('smartfarm.api.session', JSON.stringify(account)), (await login.json()).data)
      await visitor.goto('/app/missions/create')
      const trail = visitor.getByRole('navigation', { name: 'Đường dẫn' })
      if (role === 'FarmOwner') {
        await expect(trail.locator('[aria-current="page"]')).toHaveText('Tạo nhiệm vụ bay')
        await visitor.reload()
        await trail.getByRole('link', { name: 'Nhiệm vụ bay' }).click()
        await expect(visitor).toHaveURL(/\/app\/missions$/)
      } else {
        await expect(visitor.getByRole('heading', { name: 'Bạn không có quyền truy cập', exact: true })).toBeVisible()
        await expect(trail).toHaveCount(0)
      }
    } finally { await visitor.close() }
  }
})

for (const width of [390, 768, 1440]) {
  test('Receive a batch and inspect committed inventory at ' + width, async ({ page, request }, info) => {
    const origin = process.env.E2E_API_URL
    const login = await request.post(origin + '/api/auth/login', { data: {
      email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD } })
    expect(login.ok()).toBeTruthy()
    await page.addInitScript(account => localStorage.setItem('smartfarm.api.session', JSON.stringify(account)), (await login.json()).data)
    await page.setViewportSize({ width, height: 900 })
    await page.goto('/app/inventory')
    await page.getByRole('button', { name: 'Nhập kho', exact: true }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByRole('button', { name: 'Nhập thủ công' }).click()
    if (await dialog.getByLabel('Loại nhập').count()) await dialog.getByLabel('Loại nhập').selectOption('new')
    const sku = 'PI-' + width + '-' + Date.now()
    await dialog.getByLabel('Tên thiết bị').fill('Raspberry Pi')
    await dialog.getByLabel('Mã loại thiết bị (SKU)').fill(sku)
    await dialog.getByLabel('Vai trò triển khai').selectOption('UAV_GATEWAY')
    await dialog.locator('input[type=file]').setInputFiles({ name: 'pi.png', mimeType: 'image/png', buffer: png })
    await dialog.getByLabel('Số lượng', { exact: true }).fill('2')
    await dialog.getByLabel('Mã lô').fill('lot-' + width)
    await dialog.getByLabel('Giá nhập').fill('999999999999999999')
    await dialog.getByRole('button', { name: 'Xác nhận nhập kho' }).click()
    await expect(dialog).toContainText('1.999.999.999.999.999.998')
    await expect(dialog).toContainText(sku + '-LOT-' + width + '-0002')
    await dialog.screenshot({ path: info.outputPath('receipt-' + width + '.png') })
    await dialog.getByRole('button', { name: 'Hoàn tất' }).click()
    await page.getByRole('button', { name: 'Lô hàng', exact: true }).click()
    await page.getByLabel('Tìm mã lô').fill('lot-' + width)
    await page.getByRole('button', { name: 'LOT-' + width, exact: true }).click()
    await expect(page.getByRole('table')).toContainText(sku + '-LOT-' + width + '-0001')
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  })
}
