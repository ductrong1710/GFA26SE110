// Isolated component browser check: no application API or database is contacted.
// Run: node tests/device-bootstrap.browser.mjs
import assert from 'node:assert/strict'
import { mkdir, readFile } from 'node:fs/promises'
import { createServer } from 'vite'
import react from '@vitejs/plugin-react'
import { chromium, expect } from '@playwright/test'

const config = { schemaVersion: 1, deviceCode: 'ESP-TEST', nodeId: 7, farmId: 2, zoneId: 3,
  gatewaySsid: 'Test AP', gatewayBaseUrl: 'http://192.168.7.1', gatewayPassword: 'test-wifi-pass',
  deviceSecret: 'test-device-secret', provisioningSecret: 'test-provisioning-key-at-least-32-characters' }
const html = '<html><head><meta name="viewport" content="width=device-width,initial-scale=1"></head><body><div id="root"></div><script type="module" src="/__bootstrap_fixture.jsx"></script></body></html>'
const source = `import React from 'react';import{createRoot}from'react-dom/client';
import DeviceBootstrap from '/src/features/sensors/components/DeviceBootstrap.jsx';
import '/src/shared/styles/app-ui.css';import '/src/shared/styles/operations.css';
createRoot(document.getElementById('root')).render(<div className="app-ui"><DeviceBootstrap nodeId={7}/></div>);`
const server = await createServer({ configFile: false, envDir: false, plugins: [react(), {
  name: 'bootstrap-fixture', resolveId(id) { if (id === '/__bootstrap_fixture.jsx') return id },
  load(id) { if (id === '/__bootstrap_fixture.jsx') return source },
  configureServer(s) { s.middlewares.use(async (req, res, next) => {
    if (req.url !== '/__bootstrap_fixture') return next()
    res.setHeader('Content-Type', 'text/html'); res.end(await s.transformIndexHtml('/__bootstrap_fixture', html))
  }) },
}], server: { host: '127.0.0.1', port: 5183, strictPort: true } })
let browser
try {
  await server.listen()
  browser = await chromium.launch({ channel: 'msedge', headless: true })
  await mkdir('test-results/bootstrap', { recursive: true })
  for (const width of [1440, 768, 390]) {
    const context = await browser.newContext({ viewport: { width, height: 900 }, permissions: ['clipboard-read', 'clipboard-write'] })
    const page = await context.newPage(); const errors = []; let missing = false
    page.on('pageerror', e => { errors.push(e.message); console.error(e.message) })
    await context.route('**/*', route => {
      const url = new URL(route.request().url())
      if (url.pathname.startsWith('/api/')) {
        assert.equal(url.pathname, '/api/sensor-nodes/7/bootstrap')
        return route.fulfill({ status: missing ? 409 : 200, json: missing
          ? { success: false, message: 'Pi chưa cung cấp cấu hình' } : { success: true, data: config } })
      }
      return url.origin === 'http://127.0.0.1:5183' ? route.continue() : route.abort()
    })
    await page.goto('http://127.0.0.1:5183/__bootstrap_fixture')
    await page.getByRole('button', { name: 'Copy cấu hình ESP8266' }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByText('ESP-TEST', { exact: true })).toBeVisible()
    await expect(dialog.getByText(config.deviceSecret, { exact: true })).toHaveCount(0)
    await dialog.getByRole('button', { name: 'Sao chép JSON cấu hình' }).click()
    await expect(dialog.getByText(/Đã sao chép/)).toBeVisible()
    assert.deepEqual(JSON.parse(await page.evaluate(() => navigator.clipboard.readText())), config)
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
    await page.screenshot({ path: `test-results/bootstrap/web-${width}.png`, fullPage: true })
    await page.keyboard.press('Escape'); await expect(dialog).toHaveCount(0)
    missing = true
    await page.getByRole('button', { name: 'Copy cấu hình ESP8266' }).click()
    await expect(dialog.getByRole('alert')).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Sao chép JSON cấu hình' })).toHaveCount(0)
    assert.deepEqual(errors, [])
    await context.close()
  }
  // Render the actual firmware HTML, with all device HTTP requests intercepted.
  const firmwarePath = process.env.ESP_SETUP_PAGE ?? '../ESP6288/src/setup/SetupPage.h'
  const firmware = (await readFile(firmwarePath, 'utf8')).split('R"HTML(')[1].split(')HTML"')[0]
  for (const width of [1440, 768, 390]) {
    const context = await browser.newContext({ viewport: { width, height: 900 } })
    const page = await context.newPage(); let saved; let previews = 0
    await context.route('**/*', route => {
      const url = new URL(route.request().url()); const request = route.request()
      if (url.origin !== 'http://192.168.4.1') return route.abort()
      if (url.pathname === '/') return route.fulfill({ contentType: 'text/html', body: firmware })
      if (request.method() === 'GET' && url.pathname === '/api/setup/settings')
        return route.fulfill({ json: { configured: false, csrfToken: 'test-only' } })
      if (url.pathname === '/api/setup/preview') { previews++; return route.fulfill({ json: { success: true } }) }
      if (url.pathname === '/api/setup/settings') { saved = request.postDataJSON(); return route.fulfill({ json: { success: true, message: 'Saved' } }) }
      return route.abort()
    })
    await page.goto('http://192.168.4.1/')
    await expect(page.locator('#mode')).toContainText('Enter the identity')
    await page.locator('#bootstrap').fill('{broken')
    await page.getByRole('button', { name: 'Preview Quick Setup' }).click()
    await expect(page.locator('#status')).toContainText('Invalid JSON'); assert.equal(previews, 0)
    await page.locator('#bootstrap').fill(JSON.stringify(config))
    await page.getByRole('button', { name: 'Preview Quick Setup' }).click()
    await expect(page.locator('#quickPreview')).toContainText('ESP-TEST / node 7 / farm 2 / zone 3')
    assert.equal(saved, undefined)
    await expect(page.locator('#bootstrap')).toHaveValue('')
    await expect(page.locator('#deviceSecret')).toHaveAttribute('type', 'password')
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
    await page.screenshot({ path: `test-results/bootstrap/esp-${width}.png`, fullPage: true })
    await page.getByRole('button', { name: 'Save and restart device' }).click()
    await expect(page.locator('#status')).toContainText('Saved')
    assert.deepEqual(saved, { ...config, currentDeviceSecret: '' })
    await context.close()
  }
  console.log('PASS: web Copy and firmware Quick Setup at 1440/768/390; intercepted APIs only')
} finally { await browser?.close(); await server.close() }
