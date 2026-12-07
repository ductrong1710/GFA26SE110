import { chromium, expect } from '@playwright/test'
import { preview } from 'vite'
import { mkdir } from 'node:fs/promises'
import { join } from 'node:path'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'

const { B931_API_ORIGIN: backend, B931_TECH_EMAIL: email, B931_FIXTURE_PASSWORD: password,
  B931_JOB_ID: jobId, B931_BROWSER_OUTPUT: output, B931_BROWSER_PHASE: phase = 'remediate',
  B931_REPORT_ID: reportId, B931_STOCK_PRODUCT: stockProduct, B931_STOCK_SERIAL: stockSerial } = process.env
const port = Number(process.env.B931_BROWSER_PORT ?? 5193)
const frontend = 'http://127.0.0.1:' + port
const jobPath = '/app/installation-jobs/' + jobId
if (!backend || !email || !password || !jobId || !output) throw new Error('Missing isolated installation browser fixture configuration.')
await assertIsolatedApi(backend)
await mkdir(output, { recursive: true })
const server = await preview({
  configFile: false,
  build: { outDir: join(output, 'web') },
  preview: { host: '127.0.0.1', port, strictPort: true, proxy: {
    '/api': { target: backend, changeOrigin: true },
  } },
})
let browser
try {
  await expect.poll(() => fetch(frontend).then(response => response.ok, () => false)).toBe(true)
  browser = await chromium.launch({ channel: 'msedge' })
  for (const width of phase === 'prepare' ? [390] : [1440, 768, 390]) {
    const context = await browser.newContext({ viewport: { width, height: 850 }, isMobile: width === 390,
      hasTouch: width === 390, serviceWorkers: 'block' })
    await restrictBrowserApi(context, frontend, backend)
    await context.grantPermissions(['clipboard-read', 'clipboard-write'], { origin: frontend })
    const page = await context.newPage()
    const pageErrors = []
    page.on('pageerror', error => pageErrors.push(error.message))
    await page.goto(frontend + '/dang-nhap')
    await page.locator('input[name="email"]').fill(email)
    await page.locator('input[name="password"]').fill(password)
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    await page.waitForURL(frontend + '/app/dashboard')
    const tileOutcomes = new Set()
    const isTile = url => ['services.arcgisonline.com', 'tile.openstreetmap.org'].includes(new URL(url).hostname)
    page.on('response', response => { if (isTile(response.url())) tileOutcomes.add(String(response.status())) })
    page.on('requestfailed', request => { if (isTile(request.url())) tileOutcomes.add(request.failure()?.errorText) })
    if (phase === 'shortage-stock-early' || phase === 'shortage-stock-issue') {
      await page.goto(frontend + jobPath)
      const stock = page.getByRole('region', { name: 'Chuẩn bị thiết bị', exact: true })
      await stock.getByLabel('Serial 1', { exact: true }).fill(stockSerial)
      await stock.getByRole('button', { name: 'Kiểm tra', exact: true }).click()
      if (phase === 'shortage-stock-early') {
        await expect(stock.getByRole('alert')).toHaveText(/Chưa đến thời gian chuẩn bị/)
      } else {
        await expect(stock.getByRole('status').filter({ hasText: 'Serial hợp lệ' })).toBeVisible()
      }
      await page.screenshot({ path: join(output, phase + '-' + width + '.png') })
      if (phase === 'shortage-stock-issue' && width === 390) {
        await stock.getByRole('button', { name: 'Gửi đề nghị xuất kho' }).click()
        const dialog = page.getByRole('dialog')
        await dialog.getByRole('button', { name: 'Xác nhận gửi' }).click()
        await expect(dialog).toBeHidden()
      }
      await context.close()
      continue
    }
    if (phase === 'return') {
      await page.goto(frontend + jobPath)
      await page.getByRole('button', { name: 'Xác nhận đã về trụ sở', exact: true }).click()
      const dialog = page.getByRole('dialog')
      await expect(dialog.getByText('Giữ tại Farm', { exact: true })).toBeVisible()
      await expect(dialog.getByRole('button', { name: 'Xác nhận về và hoàn trả' })).toBeDisabled()
      for (const select of await dialog.locator('select').all()) {
        const options = await select.locator('option').evaluateAll(items => items.map(option => option.value))
        await select.selectOption(options.includes('good') ? 'good' : 'damaged')
      }
      for (const reason of await dialog.getByLabel('Nguyên nhân hỏng').all()) await reason.fill('Damaged connector')
      await page.screenshot({ path: join(output, 'technician-stock-return-' + width + '.png') })
      if (width === 390) {
        await dialog.getByRole('button', { name: 'Xác nhận về và hoàn trả' }).click()
        await expect(page.getByRole('status').filter({ hasText: 'thiết bị chờ kiểm tra' })).toBeVisible()
      }
      await context.close()
      continue
    }
    if (phase === 'warehouse') {
      await page.goto(frontend + '/app/inventory/' + stockProduct)
      await page.getByRole('searchbox', { name: 'Tìm theo mã serial' }).fill(stockSerial)
      const damaged = width > 900 ? page.getByRole('row').filter({ hasText: stockSerial }) :
        page.getByRole('article', { name: stockSerial, exact: true })
      await expect(damaged.getByText('Lỗi · Chờ kiểm tra', { exact: true })).toBeVisible()
      if (width <= 900) {
        expect(await damaged.evaluate(card => card.scrollWidth <= card.clientWidth)).toBe(true)
        await damaged.getByRole('button', { name: 'Xử lý thiết bị lỗi' }).scrollIntoViewIfNeeded()
      }
      await damaged.getByRole('button', { name: 'Lịch sử' }).click()
      const history = page.getByRole('dialog', { name: 'Lịch sử thiết bị' })
      await expect(history.getByRole('link', { name: 'Nhiệm vụ #' + jobId }).first()).toBeVisible()
      await page.keyboard.press('Escape')
      await expect(history).toBeHidden()
      await page.screenshot({ path: join(output, 'admin-warehouse-' + width + '.png'), fullPage: true })
      await damaged.getByRole('button', { name: 'Xử lý thiết bị lỗi' }).click()
      const dialog = page.getByRole('dialog')
      await expect(dialog.getByRole('heading', { name: 'Xử lý trạng thái thiết bị' })).toBeVisible()
      await dialog.locator('select[name="status"]').selectOption('0')
      await dialog.getByLabel('Kết quả kiểm tra hoặc nội dung xử lý').fill('Verified the replacement connector and test readings')
      await dialog.getByLabel('Đã kiểm tra thiết bị và xác nhận hoạt động tốt').check()
      await page.screenshot({ path: join(output, 'admin-inspection-' + width + '.png') })
      if (width === 390) {
        await dialog.getByRole('button', { name: 'Lưu trạng thái' }).click()
        await expect(damaged.getByText('Khả dụng', { exact: true })).toBeVisible()
      }
      expect(pageErrors).toEqual([])
      await context.close()
      continue
    }
    if (phase === 'review') {
      await page.goto(frontend + '/app/installation-reports/' + jobId + '/' + reportId)
      const navigation = page.getByRole('navigation', { name: 'Nội dung báo cáo' })
      await expect(navigation.getByRole('button')).toHaveCount(4)
      await navigation.getByRole('button', { name: 'Kết quả kiểm thử', exact: true }).click()
      await expect(page.getByText(/Căn cứ báo cáo.*4\/4 đạt/)).toBeVisible()
      await page.screenshot({ path: join(output, 'admin-report-' + width + '.png') })
      await navigation.getByRole('button', { name: 'Báo cáo', exact: true }).click()
      if (width === 390) {
        await page.getByRole('button', { name: 'Duyệt kỹ thuật', exact: true }).click()
        await page.getByRole('button', { name: 'Xác nhận', exact: true }).click()
        await expect(page.getByRole('status').filter({ hasText: 'Đã duyệt báo cáo' })).toBeVisible()
      }
      await context.close()
      continue
    }
    if (phase === 'acceptance' || phase === 'dispute') {
      await page.goto(frontend + jobPath + '/acceptance')
      await expect(page.getByText('4/4 cảm biến đạt', { exact: true })).toBeVisible()
      await expect(page.getByText('9/9 thiết bị đã lắp', { exact: true })).toBeVisible()
      await expect(page.getByText('Thiết bị dùng chung cấp Farm', { exact: true })).toBeVisible()
      await page.screenshot({ path: join(output, 'owner-' + phase + '-' + width + '.png'), fullPage: true })
      if (width === 390) {
        if (phase === 'dispute') {
          await page.getByRole('button', { name: 'Chưa đồng ý nghiệm thu', exact: true }).click()
          const dialog = page.getByRole('dialog')
          await dialog.getByLabel('Vấn đề khác liên quan đến lắp đặt').check()
          await dialog.getByLabel('Lý do chưa đồng ý nghiệm thu').fill('Please verify sensor position')
          await dialog.getByRole('button', { name: 'Gửi phản ánh', exact: true }).click()
          await expect(page.getByRole('status').filter({ hasText: 'Đã gửi phản ánh nghiệm thu' })).toBeVisible()
          await context.close()
          continue
        }
        await page.getByRole('button', { name: 'Xác nhận nghiệm thu', exact: true }).click()
        const dialog = page.getByRole('dialog')
        await dialog.getByRole('checkbox').check()
        await dialog.getByRole('button', { name: 'Xác nhận nghiệm thu', exact: true }).click()
        await expect(page.getByRole('status').filter({ hasText: 'Đã xác nhận nghiệm thu' })).toBeVisible()
      }
      expect(pageErrors).toEqual([])
      await context.close()
      continue
    }
    const reportPhase = ['report', 'shortage-report', 'shortage-complete'].includes(phase)
    await page.goto(frontend + jobPath + (reportPhase ? '?work=reports' : '?work=tests'))
    const sections = page.getByRole('navigation', { name: 'Khu vực công việc lắp đặt' })
    const test = page.getByRole('region', { name: 'Kiểm thử lắp đặt', exact: true })
    if (reportPhase) {
      const report = page.getByRole('region', { name: 'Báo cáo theo chuyến', exact: true })
      await expect(report.getByText(phase === 'shortage-report' ? '3/4 cảm biến đạt' : 'Đủ điều kiện báo cáo hoàn thành')).toBeVisible()
      await page.screenshot({ path: join(output, (phase === 'report' ? 'technician-report' : phase) + '-' + width + '.png') })
      if (width === 390) {
        const action = phase === 'report' ? 'Chỉnh sửa và gửi lại báo cáo' :
          phase === 'shortage-report' ? 'Lập báo cáo chưa hoàn thành' : 'Lập báo cáo hoàn thành'
        await report.getByRole('button', { name: action, exact: true }).click()
        const dialog = page.getByRole('dialog')
        await dialog.getByLabel('Ghi chú', { exact: true }).fill(phase === 'shortage-report' ? 'Cần cấp bổ sung cảm biến.' : 'Đã kiểm thử đủ cảm biến.')
        if (phase === 'shortage-report') {
          await dialog.getByLabel('Lý do', { exact: true }).fill('Thiếu thiết bị dự phòng cùng SKU.')
          const next = new Date(Date.now() + 32 * 60 * 60 * 1000).toISOString().slice(0, 16)
          await dialog.getByLabel('Lịch quay lại dự kiến').fill(next)
        }
        await dialog.locator('input[type="file"]').setInputFiles({
          name: 'fixture.png', mimeType: 'image/png',
          buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=', 'base64'),
        })
        await dialog.getByRole('button', { name: 'Gửi báo cáo', exact: true }).click()
        await expect(dialog).toBeHidden()
        await expect(report.getByText('Chờ Admin xử lý').first()).toBeVisible()
      }
      await context.close()
      continue
    }
    if (phase === 'prepare') {
      await test.getByRole('button', { name: 'Chuẩn bị lần kiểm thử toàn Farm' }).click()
      await expect(test.getByRole('status').filter({ hasText: 'Đã chuẩn bị' })).toBeVisible()
      await expect(test.getByText(/Đã dùng .*lượt đồng bộ lại/)).toHaveCount(0)
      await sections.getByRole('button', { name: 'Sự cố và dự phòng', exact: true }).click()
      await expect(page.getByRole('region', { name: 'Lịch sử xử lý' }).getByText(/Chờ kiểm thử lại/)).toHaveCount(2)
      await page.screenshot({ path: join(output, 'live-retest-prepared-' + width + '.png') })
      await context.close()
      continue
    }
    if (phase === 'passed') {
      await expect(test.getByText(/4\/4 đạt/)).toBeVisible()
      await page.screenshot({ path: join(output, 'live-retest-passed-' + width + '.png') })
      await test.getByRole('button', { name: 'Xem lịch sử kiểm thử' }).click()
      await expect(page.getByRole('dialog', { name: 'Lịch sử kiểm thử' })).toContainText('2/4')
      await page.getByRole('dialog', { name: 'Lịch sử kiểm thử' }).getByRole('button', { name: 'Đóng', exact: true }).click()
      await test.getByRole('button', { name: 'Chuyển sang báo cáo' }).click()
      await expect(page).toHaveURL(/work=reports$/)
      await sections.getByRole('button', { name: 'Sự cố và dự phòng', exact: true }).click()
      await expect(page.getByRole('region', { name: 'Lịch sử xử lý' }).getByText(/Đã xác nhận đạt/)).toHaveCount(2)
      await context.close()
      continue
    }
    await expect(test.getByText(/2\/4 đạt/)).toBeVisible()
    await expect(page.getByRole('region', { name: 'Thiết bị lắp đặt', exact: true })).toHaveCount(0)
    const failed = test.getByRole('listitem').filter({ has: page.getByRole('button', { name: 'Xem vị trí' }) }).first()
    await expect(failed).toContainText('DHT11 air temperature and humidity sensor')
    await expect(failed).toContainText('Nhiệt độ không khí')
    await expect(failed).toContainText('Độ ẩm không khí')
    await expect(failed).not.toContainText('Soil monitor')
    if (width === 768) {
      const accountName = page.locator('.app-user-copy strong')
      await expect(accountName).toHaveText('KTV kho Farm')
      expect(await accountName.evaluate(name => name.clientWidth >= name.scrollWidth)).toBe(true)
    }
    await page.screenshot({ path: join(output, 'live-tests-' + width + '.png') })
    for (const label of ['Serial', 'Sensor Gateway']) {
      const identifier = failed.locator('details').filter({ has: page.locator('summary[aria-label^="' + label + ' "]') })
      const summary = identifier.locator('summary')
      await expect(summary).toContainText('…')
      const value = (await summary.getAttribute('aria-label')).slice(label.length + 1)
      await summary.click()
      await expect(identifier.locator('div code')).toHaveText(value)
      await identifier.getByRole('button', { name: 'Sao chép ' + label }).click()
      await expect(identifier.getByRole('status')).toHaveText('Đã sao chép.')
      expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(value)
      await page.screenshot({ path: join(output, 'live-' + label.toLowerCase().replace(' ', '-') + '-' + width + '.png') })
      await summary.click()
    }
    await failed.getByRole('button', { name: 'Xem vị trí' }).click()
    const map = page.getByRole('dialog', { name: /Vị trí cảm biến/ })
    await expect(map.getByText(/Tọa độ đã xác nhận/)).toBeVisible()
    expect(await map.evaluate(dialog => dialog.scrollWidth <= dialog.clientWidth)).toBe(true)
    const marker = map.getByRole('button', { name: /^Serial / })
    await expect(marker).toBeInViewport()
    await marker.press('Enter')
    await expect(map.locator('.leaflet-popup-content')).toBeVisible()
    await expect(map.locator('.leaflet-popup-content')).toHaveText('DHT11 air temperature and humidity sensor')
    const [pinBounds, popupBounds] = await Promise.all([marker.boundingBox(), map.locator('.leaflet-popup').boundingBox()])
    expect(popupBounds.y + popupBounds.height).toBeLessThanOrEqual(pinBounds.y + pinBounds.height / 2)
    await map.locator('.leaflet-popup-close-button').click()
    const retryTiles = map.getByRole('button', { name: 'Tải lại lớp nền' })
    if (await retryTiles.isVisible()) await retryTiles.click()
    await map.getByLabel('Map background').selectOption('street')
    await expect(map.getByLabel('Map background')).toHaveValue('street')
    const streetTiles = map.locator('.leaflet-tile-loaded')
    const streetTilesLoaded = await streetTiles.first().waitFor({ state: 'visible', timeout: 4500 }).then(() => true, () => false)
    await page.waitForResponse(response => new URL(response.url()).pathname.endsWith('/field-work/tests') && response.ok())
    await expect(map.getByLabel('Map background')).toHaveValue('street')
    await expect(marker).toBeInViewport()
    await page.screenshot({ path: join(output, 'live-map-' + width + '.png') })
    await map.getByRole('button', { name: 'Quay lại kết quả' }).click()
    await test.getByRole('button', { name: 'Xem lịch sử kiểm thử' }).click()
    await expect(page.getByRole('dialog', { name: 'Lịch sử kiểm thử' })).toContainText('4/4')
    await page.getByRole('dialog', { name: 'Lịch sử kiểm thử' }).getByRole('button', { name: /Lần 1/ }).click()
    await expect(test.getByText(/4\/4 đạt/)).toBeVisible()
    await test.getByRole('button', { name: 'Về lần mới nhất' }).click()
    await sections.getByRole('button', { name: 'Thiết bị', exact: true }).click()
    await expect(page.getByRole('region', { name: 'Bản đồ lắp đặt', exact: true })).toBeVisible()
    await page.reload()
    await expect(sections.getByRole('button', { name: 'Thiết bị', exact: true })).toHaveAttribute('aria-current', 'page')
    await expect(page.getByRole('region', { name: 'Thiết bị lắp đặt', exact: true })).toBeVisible()
    await page.screenshot({ path: join(output, 'live-devices-' + width + '.png') })
    const wiring = page.getByRole('region', { name: 'Kết nối thiết bị' })
    await wiring.getByRole('button', { name: 'Sửa cấu hình', exact: true }).first().click()
    const sharedGateway = page.getByRole('dialog', { name: 'Cấu hình cảm biến', exact: true })
    const sensorPicker = sharedGateway.getByRole('combobox', { name: 'Cảm biến', exact: true })
    expect(await sensorPicker.locator('option').count()).toBeGreaterThanOrEqual(2)
    await expect(sharedGateway.getByRole('group', { name: 'Chân tín hiệu' }).getByRole('button', { pressed: true })).toBeVisible()
    await expect(sharedGateway.getByRole('group', { name: 'Chân tín hiệu' }).getByRole('button', { name: /GPIO[45]/ }).and(
      sharedGateway.locator('button:disabled'))).toHaveCount(1)
    await expect(sharedGateway.getByRole('group', { name: 'Chân tín hiệu' }).getByRole('button', { name: /GPIO0/ })).toHaveCount(0)
    await expect(sharedGateway.getByRole('button', { name: 'Lưu cấu hình', exact: true })).toBeInViewport()
    await sharedGateway.getByText('Thiết bị đang dùng chân', { exact: true }).click()
    await expect(sharedGateway.locator('summary[aria-label*="GPIO5"]')).toBeVisible()
    await sharedGateway.getByText('Thiết bị đang dùng chân', { exact: true }).click()
    await page.screenshot({ path: join(output, 'live-wiring-' + width + '.png') })
    await sharedGateway.getByRole('button', { name: 'Đóng', exact: true }).click()
    await sections.getByRole('button', { name: 'Báo cáo', exact: true }).click()
    const partialReport = page.getByRole('region', { name: 'Báo cáo theo chuyến', exact: true })
    await expect(partialReport.getByRole('button', { name: 'Lập báo cáo chưa hoàn thành' })).toBeVisible()
    await page.screenshot({ path: join(output, 'technician-partial-report-' + width + '.png') })
    await sections.getByRole('button', { name: 'Kiểm thử', exact: true }).click()
    await expect(test.getByText(/2\/4 đạt/)).toBeVisible()
    await failed.getByRole('button', { name: 'Xử lý sự cố' }).click()
    await expect(page).toHaveURL(/work=issues$/)
    const remediation = page.getByRole('region', { name: 'Xử lý kết quả kiểm thử' })
    const deviceCards = remediation.getByRole('list', { name: 'Thiết bị cần xử lý' }).getByRole('button')
    await expect(deviceCards.filter({ has: page.locator('strong', { hasText: 'DHT11' }) }).first()).toHaveAttribute('aria-pressed', 'true')
    await expect(remediation.getByText('Không nhận dữ liệu', { exact: false }).last()).toBeVisible()
    await remediation.getByRole('button', { name: 'Xem vị trí', exact: true }).click()
    await page.getByRole('dialog', { name: 'Vị trí cảm biến' }).getByRole('button', { name: 'Quay lại xử lý' }).click()
    await expect(remediation.getByRole('button', { name: 'Lưu xử lý' })).toBeDisabled()
    await remediation.getByLabel('Mô tả lỗi thực tế').fill('Kiểm tra dây kết nối tại vườn')
    await remediation.getByLabel('Nội dung đã sửa chữa').fill('Gắn lại đầu nối cảm biến')
    await page.screenshot({ path: join(output, 'live-repair-' + width + '.png') })
    await sections.getByRole('button', { name: 'Kiểm thử', exact: true }).click()
    await sections.getByRole('button', { name: 'Sự cố và dự phòng', exact: true }).click()
    await expect(remediation.getByLabel('Nội dung đã sửa chữa')).toHaveValue('Gắn lại đầu nối cảm biến')
    await remediation.getByLabel('Phương án xử lý').selectOption('replace')
    const spare = remediation.getByLabel('Serial dự phòng cùng SKU')
    await expect(spare.locator('option')).toHaveCount(2)
    await spare.selectOption({ index: 1 })
    await expect(spare.locator('option:checked')).toContainText('…')
    const selectedSpare = remediation.locator('summary[aria-label^="Serial dự phòng đã chọn "]')
    await selectedSpare.click()
    await remediation.getByRole('button', { name: 'Sao chép Serial dự phòng đã chọn' }).click()
    const spareSerial = (await selectedSpare.getAttribute('aria-label')).slice('Serial dự phòng đã chọn '.length)
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(spareSerial)
    await selectedSpare.click()
    await expect(remediation.getByRole('button', { name: 'Lưu xử lý' })).toBeEnabled()
    await page.screenshot({ path: join(output, 'live-replace-' + width + '.png') })
    if (width === 390) {
      await remediation.getByLabel('Phương án xử lý').selectOption('unresolved')
      await remediation.getByRole('button', { name: 'Lưu xử lý' }).click()
      await expect(remediation.getByRole('region', { name: 'Lịch sử xử lý' })).toContainText('Chưa khắc phục được')
      await page.screenshot({ path: join(output, 'live-unresolved-' + width + '.png') })
      await deviceCards.nth(1).click()
      await remediation.getByLabel('Mô tả lỗi thực tế').fill('Loose sensor connection')
      await remediation.getByLabel('Nội dung đã sửa chữa').fill('Reseated the sensor connector')
      await remediation.getByRole('button', { name: 'Lưu xử lý' }).click()
      const repairHistory = remediation.locator('summary').filter({ hasText: 'Sửa chữa tại vườn' })
      await expect(repairHistory).toContainText('Chờ kiểm thử lại')
      await expect(remediation.getByText('Reseated the sensor connector')).toBeHidden()
      await repairHistory.click()
      await expect(remediation.getByText('Reseated the sensor connector')).toBeVisible()
      await repairHistory.click()
      await deviceCards.first().click()
      await remediation.getByLabel('Phương án xử lý').selectOption('replace')
      await remediation.getByLabel('Mô tả lỗi thực tế').fill('Damaged sensor lead')
      await spare.selectOption({ index: 1 })
      await remediation.getByRole('button', { name: 'Lưu xử lý' }).click()
      await expect(remediation.getByRole('region', { name: 'Lịch sử xử lý' })).toContainText('Thay bằng thiết bị dự phòng')
      await page.screenshot({ path: join(output, 'live-remediation-history-' + width + '.png') })
      await sections.getByRole('button', { name: 'Kiểm thử', exact: true }).click()
      await test.getByRole('button', { name: 'Chuẩn bị lần kiểm thử toàn Farm' }).click()
      await expect(test.getByRole('alert')).toBeVisible()
      await sections.getByRole('button', { name: 'Sự cố và dự phòng', exact: true }).click()
      await page.getByRole('button', { name: 'Xác nhận vị trí và kết nối' }).click()
      await expect(page).toHaveURL(/work=devices$/)
      const replacement = page.getByRole('region', { name: 'Xác nhận thiết bị thay thế' })
      await replacement.getByRole('button', { name: 'Xác nhận vị trí', exact: true }).click()
      const setup = page.getByRole('dialog', { name: 'Xác nhận thiết bị lắp đặt' })
      await expect(setup).toBeVisible()
      await setup.getByRole('button', { name: 'Dùng tọa độ đề xuất' }).click()
      await setup.getByRole('button', { name: 'Xác nhận', exact: true }).click()
      await expect(setup).toBeHidden()
      await replacement.getByRole('button', { name: 'Xác nhận kết nối', exact: true }).click()
      const configuration = page.getByRole('dialog', { name: 'Cấu hình cảm biến', exact: true })
      const replacementSerial = (await replacement.locator('summary[aria-label^="Serial mới "]').getAttribute('aria-label')).slice('Serial mới '.length)
      const replacementSensor = configuration.locator('fieldset').filter({ has: page.locator('summary[aria-label="Serial ' + replacementSerial + '"]') })
      await expect(configuration.getByRole('combobox', { name: 'UAV Gateway', exact: true })).toHaveCount(0)
      await expect(configuration.getByText('UAV Gateway · Raspberry Pi UAV Gateway', { exact: true })).toBeVisible()
      await replacementSensor.getByLabel('Kết nối cảm biến này').check()
      await replacementSensor.getByRole('group', { name: 'Chân tín hiệu' }).getByRole('button', { name: /GPIO4/ }).click()
      await page.screenshot({ path: join(output, 'live-replacement-connection-' + width + '.png') })
      await configuration.getByRole('button', { name: 'Lưu cấu hình' }).click()
      await expect(configuration).toBeHidden()
      await expect(page.getByRole('region', { name: 'Kết nối thiết bị' }).getByText('Đã lưu cấu hình kết nối.', { exact: true })).toHaveCount(1)
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    console.log('Live installation browser checks passed at ' + width + 'px. Street tiles loaded: ' + streetTilesLoaded
      + '. Tile responses: ' + [...tileOutcomes].join(', '))
    await context.close()
  }
} finally {
  if (browser) await browser.close()
  await new Promise((resolve, reject) => server.httpServer.close(error => error ? reject(error) : resolve()))
}
