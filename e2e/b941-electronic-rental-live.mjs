import { createHash } from 'node:crypto'
import { readFile, writeFile } from 'node:fs/promises'
import { chromium, expect } from '@playwright/test'
import { preview } from 'vite'
import { mkdir } from 'node:fs/promises'
import { join } from 'node:path'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'

const { B941_FINANCIAL_CASE: financialCase, B941_BACKEND: backend, B941_CONTRACT: id, B941_WIDTH: widthText, B941_PDF_OUTPUT: output } = process.env
const width = Number(widthText)
const port = 5218
const origin = 'http://127.0.0.1:' + port
const path = '/app/rental-contracts/electronic/' + id
const api = '/api/electronic-rentals/' + id
await assertIsolatedApi(backend)
await mkdir(output, { recursive: true })
const server = await preview({ configFile: false, build: { outDir: join(output, 'web') },
  preview: { host: '127.0.0.1', port, strictPort: true, proxy: { '/api': { target: backend, changeOrigin: true } } } })
let browser
try {
  browser = await chromium.launch({ channel: 'msedge' })
  async function open(email) {
    const context = await browser.newContext({ viewport: { width, height: 950 }, serviceWorkers: 'block' })
    await restrictBrowserApi(context, origin, backend)
    const page = await context.newPage()
    await page.goto(origin + '/dang-nhap')
    await page.locator('input[name="email"]').fill(email)
    await page.locator('input[name="password"]').fill('Test-password-123!')
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    await page.waitForURL(origin + '/app/dashboard')
    await page.goto(origin + path)
    await expect(page.getByRole('heading', { name: 'Giá trị hợp đồng' })).toBeVisible()
    return page
  }
  const owner = await open('owner@example.com')
  const admin = await open('admin@example.com')
  async function capture(page, name) {
    await expect(page.getByText('Đang tải…', { exact: true })).toHaveCount(0)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
    await page.screenshot({ path: join(output, 'live-' + (financialCase ? financialCase + '-' : '') + name + '-' + width + '.png') })
  }
  const terms = {
    company: 'Công ty TNHH Thiết bị Nông nghiệp An Phú', address: 'Cần Thơ', taxId: 'FIXTURE', representative: 'Phạm Minh An',
    contact: 'support@example.test',
    terms: [
      '7.1. Bàn giao theo hồ sơ lắp đặt được duyệt. Biên bản ghi vị trí, thiết bị, số lượng và kết quả vận hành.',
      '7.2. Bên thuê sử dụng thiết bị theo hướng dẫn và thông báo cho bên cung cấp khi phát hiện sự cố.',
      '7.3. Hai bên phối hợp bố trí lịch tiếp cận để bảo trì và ghi nhận tình trạng thiết bị tại Farm.',
      '7.4. Tài khoản người dùng được cấp theo Farm. Dữ liệu được truy cập trong phạm vi quyền được cấp.',
      '7.5. Thay đổi phạm vi, thuê bổ sung hoặc gia hạn cần có xác nhận của các bên trước khi áp dụng.',
      '7.6. Khi kết thúc thuê, các bên lập biên bản kiểm kê và thu hồi theo tình trạng từng thiết bị.',
      '7.7. Tài liệu điện tử ghi mã xác thực nội dung, phiên bản và thời điểm xác nhận của bên thuê.',
    ].join('\n'),
  }
  const token = await admin.evaluate(() => JSON.parse(localStorage.getItem('smartfarm.api.session')).accessToken)
  expect((await admin.request.post(origin + '/api/electronic-rentals/terms', { data: terms, headers: { Authorization: 'Bearer ' + token } })).ok()).toBe(true)
  const send = owner.getByRole('button', { name: 'Gửi thông tin để kiểm tra' })
  const identity = owner.getByLabel('CCCD', { exact: true })
  await identity.scrollIntoViewIfNeeded()
  await capture(owner, 'tenant-form')
  await identity.fill('123')
  await owner.getByLabel('Địa chỉ liên hệ').fill('Ninh Kiều, Cần Thơ')
  await send.click()
  expect(await identity.evaluate(input => input.validity.patternMismatch)).toBe(true)
  await identity.fill('000000000001')
  const phone = owner.getByLabel('Số điện thoại', { exact: true })
  const originalPhone = await phone.inputValue()
  await phone.fill('abcdefghij')
  await send.click()
  await expect(owner.getByRole('alert').filter({ hasText: /Kiểm tra họ tên, CCCD|Validation failed/ }).first()).toBeVisible()
  await expect(owner.getByLabel('Địa chỉ liên hệ')).toHaveValue('Ninh Kiều, Cần Thơ')
  await expect(identity).toHaveValue('000000000001')
  await phone.fill(originalPhone)
  await send.click()
  await expect(owner.getByRole('status').filter({ hasText: 'Chờ Admin kiểm tra' })).toBeVisible()
  await admin.reload()
  await expect(admin.getByRole('button', { name: 'Phát hành hợp đồng' })).toHaveCount(0)
  await admin.getByLabel('Lý do yêu cầu chỉnh sửa').fill('Xác minh địa chỉ liên hệ.')
  await admin.getByRole('button', { name: 'Yêu cầu chỉnh sửa' }).click()
  await expect(admin.getByText('Xác minh địa chỉ liên hệ.', { exact: true })).toBeVisible()
  await owner.reload()
  await expect(owner.getByLabel('Địa chỉ liên hệ')).toHaveValue('Ninh Kiều, Cần Thơ')
  await expect(owner.getByText('Đang tải…', { exact: true })).toHaveCount(0)
  await owner.getByText('Xác minh địa chỉ liên hệ.', { exact: true }).scrollIntoViewIfNeeded()
  await capture(owner, 'correction')
  await owner.getByLabel('Địa chỉ liên hệ').fill('Bình Thủy, Cần Thơ')
  await send.click()
  await expect(owner.getByRole('status').filter({ hasText: 'Chờ Admin kiểm tra' })).toBeVisible()
  await admin.reload()
  const approve = admin.getByRole('button', { name: 'Duyệt thông tin' })
  await approve.scrollIntoViewIfNeeded()
  await capture(admin, 'review')
  await approve.click()
  const publish = admin.getByRole('button', { name: 'Phát hành hợp đồng' })
  await expect(publish).toBeVisible()
  await expect(admin.getByRole('status').filter({ hasText: 'Đã duyệt' })).toBeVisible()
  await expect(admin.getByText('Đang tải…', { exact: true })).toHaveCount(0)
  await publish.scrollIntoViewIfNeeded()
  await capture(admin, 'publish')
  await publish.click()
  await expect(admin.getByRole('heading', { name: 'Lịch sử hợp đồng' })).toBeVisible()
  const ownerToken = await owner.evaluate(() => JSON.parse(localStorage.getItem('smartfarm.api.session')).accessToken)
  const headers = { Authorization: 'Bearer ' + ownerToken }
  const contract = (await (await owner.request.get(origin + api, { headers })).json()).data
  const approved = (await (await owner.request.get(origin + api + '/tenant', { headers })).json()).data
  expect(approved.details.identityNumber).toBe('••••••••0001')
  expect(approved.reason ?? null).toBeNull()
  const financial = {
    A: [6687000, 15603000, 0, 30], Rate35: [7801500, 14488500, 0, 35],
    B: [8916000, 13374000, 0, 40],
  }[financialCase]
  if (financial) {
    const expected = financial.slice(0, 3)
    expect([contract.depositVnd, contract.balanceVnd, contract.cropFlexVnd]).toEqual(expected)
    expect(contract.rentalVnd).toBe(22290000)
    expect(contract.snapshot.zones.reduce((total, zone) => total + zone.rentalTotalVnd, 0)).toBe(22290000)
  }
  const old = contract.document
  const finance = owner.getByRole('region', { name: 'Giá trị hợp đồng' })
  for (const [label, amount] of [
    ['Tổng giá trị hợp đồng', contract.rentalVnd + contract.cropFlexVnd],
    ['Đã thanh toán cọc', contract.depositVnd],
    ...(contract.cropFlexVnd > 0 ? [['Đã thanh toán CropFlex', contract.cropFlexVnd]] : []),
    ['Tiền thuê còn lại', contract.balanceVnd],
  ]) {
    await expect(finance.locator('dl > div').filter({ hasText: label }).locator('dd'))
      .toHaveText(amount.toLocaleString('vi-VN') + ' VNĐ')
  }
  await admin.getByLabel('Lý do thu hồi').fill('Điều chỉnh thông tin liên hệ.')
  await admin.getByRole('button', { name: 'Thu hồi PDF chưa ký' }).click()
  await expect(admin.getByText(/Đã thu hồi/)).toBeVisible()
  const stale = await owner.request.post(origin + api + '/confirm', { headers,
    data: { version: old.version, sha256: old.sha256, agreed: true } })
  expect(stale.status()).toBe(409)
  await owner.reload()
  await send.click()
  await expect(owner.getByRole('status').filter({ hasText: 'Chờ Admin kiểm tra' })).toBeVisible()
  await admin.reload()
  await admin.getByRole('button', { name: 'Duyệt thông tin' }).click()
  await publish.click()
  await expect(admin.getByText(/Phiên bản 2/).first()).toBeVisible()
  await owner.reload()
  await expect(owner.getByText('••••••••0001', { exact: true })).toBeVisible()
  const pdf = '/documents/2'
  const before = await (await owner.request.get(origin + api + pdf, { headers })).body()
  const { getDocument } = await import('pdfjs-dist/legacy/build/pdf.mjs')
  const pdfTask = getDocument({ data: new Uint8Array(before), isEvalSupported: false })
  try {
    const document = await pdfTask.promise
    const pages = []
    for (let index = 1; index <= document.numPages; index++) {
      const content = await (await document.getPage(index)).getTextContent()
      const text = content.items.filter(item => 'str' in item).map(item => item.str).join(' ').replace(/\s+/g, ' ')
      expect(text.replace(/Trang \d+\/\d+/g, '').trim(), 'Every page must contain document content').not.toBe('')
      pages.push(text)
    }
    const paymentPage = pages.find(text => text.includes('Tiến độ thanh toán theo thỏa thuận'))
    expect(paymentPage, 'The note must stay with the payment schedule').toContain('Trạng thái thanh toán thực tế')
    const text = paymentPage.replace(/\s+/g, ' ')
    const { depositVnd: deposit, cropFlexVnd: fee, balanceVnd: balance, rentalVnd: rental } = contract
    const rate = financial?.[3] ?? 30
    const rows = fee > 0
      ? [['Tổng tiền thuê', rental], ['Phí CropFlex', fee], ['Tổng giá trị hợp đồng', rental + fee],
        ['Tiền đặt cọc (' + rate + '%)', deposit], ['Phí CropFlex thanh toán đợt đầu', fee],
        ['Tổng thanh toán đợt 1', deposit + fee]]
      : [['Tổng giá trị hợp đồng', rental], ['Thanh toán đợt 1 – Đặt cọc (' + rate + '%)', deposit]]
    rows.push(['Thanh toán đợt 2 – Sau nghiệm thu', balance])
    for (const [label, amount] of rows) {
      expect(text, 'The issued PDF payment row must match the contract snapshot')
        .toContain(label + ' ' + amount.toLocaleString('vi-VN') + ' VNĐ')
    }
    if (!fee) expect(text).not.toContain('CropFlex')
    expect(text).not.toContain('Tiền thuê còn lại sau nghiệm thu')
    if (financial) await writeFile(join(output, 'option-' + financialCase + '.pdf'), before)
  } finally {
    await pdfTask.destroy()
  }
  const equipment = owner.locator('.rental-equipment-group')
  expect(await equipment.count()).toBeGreaterThan(0)
  await expect(owner.locator('.rental-equipment-group[open]')).toHaveCount(0)
  const group = equipment.first()
  await group.locator('summary').click()
  await expect(group.locator('li').first()).toBeVisible()
  await capture(owner, 'equipment-expanded')
  await group.locator('summary').click()
  await expect(group.locator('li').first()).toBeHidden()
  const [download] = await Promise.all([
    owner.waitForEvent('download'),
    owner.getByRole('button', { name: 'Tải PDF', exact: true }).click(),
  ])
  expect((await readFile(await download.path())).equals(before)).toBe(true)
  await owner.getByRole('button', { name: 'Xem hợp đồng', exact: true }).click()
  const viewer = owner.getByRole('dialog')
  const canvas = viewer.locator('canvas')
  await expect(canvas).toBeVisible()
  expect(await canvas.evaluate(surface => {
    const { data } = surface.getContext('2d').getImageData(0, 0, surface.width, surface.height)
    return data.some((value, index) => index % 4 === 0 && value < 180 && data[index + 3] > 0)
  }), 'The PDF canvas must contain visible content').toBe(true)
  await capture(owner, 'pdf')
  await viewer.getByRole('button', { name: 'Trang sau' }).click()
  await expect(viewer.getByRole('img', { name: 'Nội dung PDF trang 2' })).toBeVisible()
  await viewer.getByRole('button', { name: 'Phóng to' }).click()
  expect(await viewer.locator('.rental-pdf-scroll').evaluate(node => node.scrollWidth > node.clientWidth)).toBe(true)
  await capture(owner, 'pdf-zoom')
  if (width === 390) {
    const scroll = viewer.locator('.rental-pdf-scroll')
    await scroll.hover()
    await owner.mouse.wheel(1200, 0)
    await expect.poll(() => scroll.evaluate(node => node.scrollWidth - node.clientWidth - node.scrollLeft)).toBeLessThanOrEqual(1)
    await capture(owner, 'pdf-mobile-right')
    await owner.mouse.wheel(-1200, 0)
    await expect.poll(() => scroll.evaluate(node => node.scrollLeft)).toBe(0)
    await owner.mouse.wheel(0, 1150)
    await expect.poll(() => viewer.evaluate(node => node.scrollTop)).toBeGreaterThan(0)
    await capture(owner, 'pdf-mobile-left-bottom')
    await viewer.getByRole('button', { name: 'Trang trước' }).click()
    await expect(viewer.getByRole('img', { name: 'Nội dung PDF trang 1' })).toBeVisible()
    await viewer.getByRole('button', { name: 'Vừa khung' }).click()
    await expect.poll(() => scroll.evaluate(node => node.scrollWidth - node.clientWidth)).toBe(0)
    await capture(owner, 'pdf-mobile-fit')
    const [zoomDownload] = await Promise.all([
      owner.waitForEvent('download'), viewer.getByRole('button', { name: 'Tải PDF' }).click(),
    ])
    expect((await readFile(await zoomDownload.path())).equals(before)).toBe(true)
    await viewer.getByRole('button', { name: 'Đóng' }).click()
  }
  await owner.keyboard.press('Escape')
  const failingPreview = '**' + api + pdf
  await owner.route(failingPreview, route => route.abort())
  await owner.getByRole('button', { name: 'Xem hợp đồng', exact: true }).click()
  await expect(viewer.getByRole('alert')).toContainText('Không thể hiển thị PDF')
  await expect(viewer.getByRole('button', { name: 'Tải PDF' })).toBeVisible()
  await owner.keyboard.press('Escape')
  await owner.unroute(failingPreview)
  const checkbox = owner.getByRole('checkbox', { name: /Tôi xác nhận đã đọc/ })
  const consentText = owner.getByText(/^Tôi xác nhận đã đọc/)
  const inputBox = await checkbox.boundingBox()
  const textBox = await consentText.boundingBox()
  expect(inputBox.x + inputBox.width, 'The checkbox must sit left of the consent text').toBeLessThan(textBox.x)
  expect(Math.abs(inputBox.y - textBox.y), 'The checkbox must align with the first line').toBeLessThan(7)
  await checkbox.click()
  await expect(checkbox).toBeChecked()
  await checkbox.click()
  await expect(checkbox).not.toBeChecked()
  await consentText.click()
  await expect(checkbox).toBeChecked()
  await capture(owner, 'consent')
  await owner.getByRole('button', { name: 'Xác nhận ký hợp đồng', exact: true }).click()
  await owner.getByRole('button', { name: 'Đồng ý và xác nhận' }).click()
  await expect(owner.getByText(/Đang chờ phân công kỹ thuật viên/)).toBeVisible()
  await expect(owner.getByRole('status').filter({ hasText: 'Đã duyệt' })).toBeVisible()
  await expect(owner.getByText('Đang tải…', { exact: true })).toHaveCount(0)
  const after = await (await owner.request.get(origin + api + pdf, { headers })).body()
  expect(after.equals(before)).toBe(true)
  const signed = (await (await owner.request.get(origin + api, { headers })).json()).data.document
  expect(signed.sha256.toLowerCase(), 'The signed PDF hash must match the issued bytes')
    .toBe(createHash('sha256').update(before).digest('hex'))
  expect(await owner.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  await capture(owner, 'signed')
  await owner.getByText('••••••••0001', { exact: true }).scrollIntoViewIfNeeded()
  await capture(owner, 'masked')
  await finance.scrollIntoViewIfNeeded()
  await capture(owner, 'finance')
} finally {
  await browser?.close()
  await new Promise(resolve => server.httpServer.close(resolve))
}
