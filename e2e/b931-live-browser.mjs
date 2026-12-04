import { chromium, expect } from '@playwright/test'
import { preview } from 'vite'
import { mkdir } from 'node:fs/promises'
import { join } from 'node:path'

const { B931_API_ORIGIN: backend, B931_TECH_EMAIL: email, B931_FIXTURE_PASSWORD: password,
  B931_JOB_ID: jobId, B931_BROWSER_OUTPUT: output } = process.env
const frontend = 'http://127.0.0.1:5193'
const jobPath = '/app/installation-jobs/' + jobId
if (!backend || !email || !password || !jobId || !output) throw new Error('Missing isolated installation browser fixture configuration.')
await mkdir(output, { recursive: true })
const server = await preview({
  configFile: false,
  build: { outDir: join(output, 'web') },
  preview: { host: '127.0.0.1', port: 5193, strictPort: true, proxy: {
    '/api': { target: backend, changeOrigin: true },
  } },
})
let browser
try {
  await expect.poll(() => fetch(frontend).then(response => response.ok, () => false)).toBe(true)
  browser = await chromium.launch({ channel: 'msedge' })
  for (const width of [1440, 768, 390]) {
    const context = await browser.newContext({ viewport: { width, height: 850 }, isMobile: width === 390, hasTouch: width === 390 })
    await context.grantPermissions(['clipboard-read', 'clipboard-write'], { origin: frontend })
    const page = await context.newPage()
    await page.goto(frontend + '/dang-nhap')
    await page.locator('input[name="email"]').fill(email)
    await page.locator('input[name="password"]').fill(password)
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    await page.waitForURL(frontend + '/app/dashboard')
    const tileOutcomes = new Set()
    const isTile = url => ['services.arcgisonline.com', 'tile.openstreetmap.org'].includes(new URL(url).hostname)
    page.on('response', response => { if (isTile(response.url())) tileOutcomes.add(String(response.status())) })
    page.on('requestfailed', request => { if (isTile(request.url())) tileOutcomes.add(request.failure()?.errorText) })
    await page.goto(frontend + jobPath + '?work=tests')
    const sections = page.getByRole('navigation', { name: 'Khu vực công việc lắp đặt' })
    const test = page.getByRole('region', { name: 'Kiểm thử lắp đặt', exact: true })
    await expect(test.getByText(/3\/4 đạt/)).toBeVisible()
    await expect(page.getByRole('region', { name: 'Thiết bị lắp đặt', exact: true })).toHaveCount(0)
    const failed = test.getByRole('listitem').filter({ has: page.getByRole('button', { name: 'Xem vị trí' }) })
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
    await test.getByRole('button', { name: 'Xem vị trí' }).click()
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
    await sections.getByRole('button', { name: 'Báo cáo', exact: true }).click()
    await expect(page.getByRole('region', { name: 'Báo cáo theo chuyến', exact: true })).toBeVisible()
    await sections.getByRole('button', { name: 'Kiểm thử', exact: true }).click()
    await expect(test.getByText(/3\/4 đạt/)).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    console.log('Live installation browser checks passed at ' + width + 'px. Street tiles loaded: ' + streetTilesLoaded
      + '. Tile responses: ' + [...tileOutcomes].join(', '))
    await context.close()
  }
} finally {
  if (browser) await browser.close()
  await new Promise((resolve, reject) => server.httpServer.close(error => error ? reject(error) : resolve()))
}
