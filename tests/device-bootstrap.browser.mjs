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
import InstallationConnections from '/src/features/installations/components/InstallationConnections.jsx';
import AutomaticSetupStatus from '/src/features/installations/components/AutomaticSetupStatus.jsx';
import '/src/shared/styles/management.css';
import '/src/features/installations/styles/installation-field-workspace.css';
import '/src/shared/styles/app-ui.css';import '/src/shared/styles/operations.css';
const overview = { revision:1, canLinkFarm:true, devices:[
  { serialId:44, deploymentRole:'UAV_GATEWAY', equipmentScope:'FARM', lineId:1, positionConfirmed:true },
  { serialId:22, deploymentRole:'SENSOR_GATEWAY', serial:'SG-22', zoneId:2, positionConfirmed:true }
], wiring:[{gatewaySerialId:22, sensorSerialId:30, pin:'GPIO5'}] }
createRoot(document.getElementById('root')).render(<div className="app-ui">{location.search.includes('overview') ?
  <AutomaticSetupStatus jobId={42} selectedZone="2" view={overview}/> :
  location.search.includes('installation') ? <InstallationConnections jobId={42} revision={1} farmName="Nông trại thử nghiệm" zones={[{id:1,name:'Zone A'},{id:2,name:'Zone B'}]} /> : <DeviceBootstrap nodeId={7}/>}</div>);`
const server = await createServer({ configFile: false, envDir: false, cacheDir: 'node_modules/.vite-bootstrap', plugins: [react(), {
  name: 'bootstrap-fixture', resolveId(id) { if (id === '/__bootstrap_fixture.jsx') return id },
  load(id) { if (id === '/__bootstrap_fixture.jsx') return source },
  configureServer(s) { s.middlewares.use(async (req, res, next) => {
    if (req.url?.split('?')[0] !== '/__bootstrap_fixture') return next()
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
  for (const width of [1440, 768, 390]) {
    const context = await browser.newContext({ viewport: { width, height: 900 }, permissions: ['clipboard-read', 'clipboard-write'] })
    const page = await context.newPage(); const calls = []; const errors = []; let prepared
    let failOverview = false, transferring = false
    page.on('pageerror', e => errors.push(e.message))
    await context.route('**/*', route => {
      const url = new URL(route.request().url())
      if (url.pathname.startsWith('/api/')) {
        if (transferring && url.pathname === '/api/installation-jobs/42/device-setup/22/wireless') {
          assert.equal(route.request().method(), 'POST')
          const { action } = route.request().postDataJSON()
          const data = action === 'start' ? { status:'FOUND', candidates:['ABC123'] } :
            { status:'FAILED', error:'TRANSFER' }
          return route.fulfill({ json: { success:true, data:{ ...data, sessionId:'fixture' } } })
        }
        if (url.pathname === '/api/installation-jobs/42/device-setup/11/prepare') {
          assert.equal(route.request().method(), 'POST')
          prepared = route.request().postDataJSON()
          return route.fulfill({ json: { success: true, data: {} } })
        }
        assert.equal(route.request().method(), 'GET')
        const ok = data => route.fulfill({ json: { success: true, data } })
        if (url.pathname.endsWith('/connections')) return ok({ canEdit: true, revision: 1, configurations: [],
          assets: [
            { serialId: 11, name: 'ESP A', serial: 'SG-A', zoneId: 1, kind: 'SENSOR_GATEWAY', measurements: [] },
            { serialId: 22, name: 'ESP B', serial: 'SG-B', zoneId: 2, kind: 'SENSOR_GATEWAY', measurements: [] },
            { serialId: 33, name: 'Other board', serial: 'SG-C', zoneId: 2, kind: 'SENSOR_GATEWAY', measurements: [] },
            { serialId: 44, name: 'Pi', serial: 'PI', kind: 'UAV_GATEWAY', measurements: [] },
            { serialId: 55, name: 'ESP chưa liên kết', serial: 'SG-D', zoneId: 2, kind: 'SENSOR_GATEWAY', measurements: [] },
          ], bootstrap: [{ serialId: 11, boardType: 'ESP8266', canCopy: true }, { serialId: 22, boardType: 'ESP8266', canCopy: true },
            { serialId: 55, boardType: 'ESP8266', canCopy: false, blockedReason: 'Chưa liên kết Sensor Node' }] })
        if (url.pathname.endsWith('/hardware-catalog')) return ok({
          boards: [{ code: 'BOARD', pins: [4,5].map(n => ({ code: 'GPIO'+n, signal: 'DIGITAL', label: 'GPIO'+n })) }],
          drivers: [{ code: 'DHT11', signal: 'DIGITAL' }] })
        if (url.pathname.includes('/device-setup/')) {
          if (failOverview) {
            failOverview = false
            return route.fulfill({ status: 503, json: { success: false, message: 'Service unavailable' } })
          }
          const serial = Number(url.pathname.split('/').at(-1))
          if (transferring) return ok({ jobId:42, serialId:serial, canEdit:true,
            configuration:{ version:5, configuration:{ commissioningScope:'GROUND_COMMISSIONING', setupSensors:[{ serialId:30 }] } },
            checks:[{ code:'wirelessTransfer', label:'Tái cấp phát sang Raspberry Pi khác', status:'WAITING',
              message:'Đối chiếu sê-ri. Khi ESP8266 đã khởi động, giữ FLASH khoảng 3 giây rồi thả để mở ghép nối. Không nhấn RST.' }] })
          return ok({ jobId:42,serialId:serial,revision:1,farmName:'Nông trại thử nghiệm',zoneName:serial===11?'Zone A':'Zone B',
            serial:'SG-'+serial,name:'ESP-'+serial,canEdit:serial!==55,blockedReason:serial===55?'Chưa liên kết Sensor Node':null,
            boardCode:'BOARD',bootstrapReady:serial!==55 && (serial!==11 || Boolean(prepared)),
            gateways:[{serialId:44,name:'Pi',serial:'PI'}],
            sensors:[{serialId:21,name:'DHT11',serial:'DHT-21',driverCode:'DHT11',definition:{
              requiredPins:['data'],pinConstraints:{data:[4,5]},measurements:[{measurementCode:'TEMPERATURE',defaultChannelCode:'temperature'}],
              configurationSchema:{type:'object',properties:{pin:{type:'integer'}}} }}],checks:[{code:'configuration',label:'ESP8266 áp dụng cấu hình',status:'WAITING'}],
            configuration:serial===11 ? (prepared ? {configuration:prepared} : null) :
              {version:3, configuration:{commissioningScope:'GROUND_COMMISSIONING',setupSensors:[],sensors:[]}} })
        }
        if (url.pathname.includes('/sensor-configurations/')) return ok({ history: [], sensors: [] })
        if (url.pathname.endsWith('/bootstrap')) {
          calls.push(url.pathname)
          const serial = Number(url.pathname.split('/').at(-2))
          assert.ok([11,22].includes(serial))
          return ok({ ...config, deviceCode: 'ESP-' + serial, nodeId: serial + 100, zoneId: serial === 11 ? 1 : 2 })
        }
        return route.abort()
      }
      return url.origin === 'http://127.0.0.1:5183' ? route.continue() : route.abort()
    })
    await page.goto('http://127.0.0.1:5183/__bootstrap_fixture?installation')
    await expect(page.getByRole('heading', { name: 'Cấu hình và kiểm tra IoT' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Thiết lập thiết bị' })).toHaveCount(3)
    assert.deepEqual(calls, [])
    await page.getByRole('region', { name: 'ESP chưa liên kết · Số sê-ri SG-D' }).getByRole('button', {name:'Thiết lập thiết bị'}).click()
    await expect(page.getByRole('button',{name:'Copy cấu hình ESP8266'})).toBeDisabled()
    await expect(page.getByRole('alert')).toContainText('Chưa liên kết Sensor Node')
    await page.keyboard.press('Escape')
    await page.screenshot({ path: `test-results/bootstrap/installation-${width}.png`, fullPage: true })
    for (const [serial, name] of [[11,'ESP A · Số sê-ri SG-A'],[22,'ESP B · Số sê-ri SG-B']]) {
      await page.getByRole('region', { name, exact: true }).getByRole('button', { name: 'Thiết lập thiết bị' }).click()
      if (serial === 11) {
        await page.getByLabel('Kết nối DHT11').check()
        const save = page.getByRole('button',{name:'Lưu và chuẩn bị cấu hình'})
        await expect(save).toBeDisabled()
        await page.getByLabel('Chân GPIO · DHT11').selectOption('GPIO5')
        await page.getByLabel(/Tôi xác nhận đúng serial/).check()
        await page.screenshot({path:`test-results/bootstrap/configure-${width}.png`,fullPage:true})
        await save.click()
        await expect(page.getByRole('button',{name:'2. Kết nối'})).toHaveAttribute('aria-current','step')
        assert.deepEqual(prepared.sensors,[{serialId:21,signalPin:'GPIO5'}])
        assert.equal(prepared.setupSensors[0].configuration.pin,5)
        assert.equal(prepared.uavGatewaySerialId,44)
      }
      await page.getByRole('button', { name: 'Copy cấu hình ESP8266' }).click()
      const dialog = page.getByRole('region', {name:'Cấu hình ESP8266',exact:true})
      await expect(dialog.getByText('ESP-' + serial, { exact: true })).toBeVisible()
      await expect(dialog.getByText(config.deviceSecret, { exact: true })).toHaveCount(0)
      await dialog.getByRole('button', { name: 'Sao chép JSON cấu hình' }).click()
      await expect(dialog.getByText(/Đã sao chép/)).toBeVisible()
      const copied = JSON.parse(await page.evaluate(() => navigator.clipboard.readText()))
      assert.equal(copied.nodeId, serial + 100); assert.equal(copied.zoneId, serial === 11 ? 1 : 2)
      assert.equal(Object.keys(copied).length, 10)
      await dialog.getByRole('button', {name:'Đóng cấu hình',exact:true}).click()
      await page.screenshot({path:`test-results/bootstrap/wizard-${width}-${serial}.png`,fullPage:true})
      await page.keyboard.press('Escape')
    }
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
    assert.deepEqual(calls, [11,22].map(id => `/api/installation-jobs/42/field-work/sensor-gateways/${id}/bootstrap`))
    failOverview = true
    await page.goto('http://127.0.0.1:5183/__bootstrap_fixture?overview')
    await expect(page.getByRole('alert')).toContainText('Chưa tải được trạng thái thiết bị')
    await expect(page.getByRole('button', { name: 'Copy cấu hình ESP8266' })).toHaveCount(0)
    assert.equal(calls.length, 2)
    await page.screenshot({ path: `test-results/bootstrap/overview-error-${width}.png`, fullPage: true })
    await page.getByRole('button', { name: 'Tải lại trạng thái' }).click()
    await expect(page.getByText('SG-22', { exact:true })).toBeVisible()
    await expect(page.getByText('Chờ Raspberry Pi xác nhận đã nhận cấu hình.')).toBeVisible()
    await expect(page.getByText(/Cấu hình v\d+/)).toHaveCount(0)
    const copy = page.getByRole('button', { name:'Copy cấu hình ESP8266' })
    await expect(copy).toBeEnabled()
    assert.equal(calls.length, 2)
    await page.screenshot({ path:`test-results/bootstrap/overview-${width}.png`, fullPage:true })
    await copy.click()
    const setup = page.getByRole('dialog', { name:'Cấu hình ESP8266' })
    await expect(setup.getByText(/Zone B · SG-22/)).toBeVisible()
    await expect(setup.getByText(config.deviceSecret)).toHaveCount(0)
    await setup.getByRole('button', { name:'Sao chép JSON cấu hình' }).click()
    await expect(setup.getByText(/Đã sao chép/)).toBeVisible()
    assert.deepEqual(JSON.parse(await page.evaluate(() => navigator.clipboard.readText())),
      { ...config, deviceCode:'ESP-22', nodeId:122, zoneId:2 })
    assert.deepEqual(calls.slice(2), ['/api/installation-jobs/42/field-work/sensor-gateways/22/bootstrap'])
    await page.keyboard.press('Escape')
    await expect(setup).toHaveCount(0)
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
    transferring = true
    await page.reload()
    const transferButton = page.getByRole('button', { name:'Ghép ESP8266 với Pi mới' })
    await transferButton.click()
    await expect(page.getByRole('button', { name:'Copy cấu hình ESP8266' })).toHaveCount(0)
    await expect(page.getByText(/giữ FLASH khoảng 3 giây/)).toBeVisible()
    await page.getByRole('button', { name:'Chọn ESP8266 ABC123' }).click()
    await expect(page.getByRole('alert')).toContainText('Chưa xác minh được ESP8266')
    await expect(transferButton).toBeEnabled()
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
    assert.equal(calls.length, 3)
    await page.screenshot({ path:'test-results/bootstrap/transfer-' + width + '.png', fullPage:true })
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
  console.log('PASS: admin/installation Copy and firmware Quick Setup at 1440/768/390; intercepted APIs only')
} finally { await browser?.close(); await server.close() }
