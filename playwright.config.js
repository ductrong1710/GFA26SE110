import { defineConfig } from '@playwright/test'

const browser = process.env.E2E_BROWSER ?? 'msedge'
if (!['msedge', 'chrome', 'firefox'].includes(browser)) throw new Error('E2E_BROWSER must be msedge, chrome or firefox.')
const suite = process.env.E2E_SUITE
if (suite && !['mock', 'standard', 'paid'].includes(suite)) throw new Error('Unknown E2E_SUITE.')
const paidFixture = process.env.E2E_PAID_FIXTURE === '1'
const previewBuild = paidFixture || process.env.E2E_BUILD_PREVIEW === '1'
const webPort = paidFixture ? 5192 : 5179
const webUrl = `http://127.0.0.1:${webPort}`
if (process.env.CONSULTATION_DEV_URL) throw new Error('Use the disposable browser harness without a development URL override.')

export default defineConfig({
  testDir: './e2e',
  // report-crop-flex contains both fixtures; each case belongs to exactly one CI group.
  grepInvert: suite === 'mock' ? /supplemental CropFlex confirms two Zones once and reopens Approved on PostgreSQL/
    : suite === 'standard' ? /CropFlex selection, draft restore and policy comparison in the existing Zone dialog/ : undefined,
  globalSetup: './e2e/test-isolation.js',
  workers: 1,
  timeout: 180000,
  use: { baseURL: webUrl, browserName: browser === 'firefox' ? 'firefox' : 'chromium',
    actionTimeout: 15000, navigationTimeout: 30000,
    channel: browser === 'firefox' ? undefined : browser,
    launchOptions: { executablePath: process.env.E2E_BROWSER_EXECUTABLE },
    headless: true, screenshot: 'only-on-failure', trace: 'retain-on-failure' },
  webServer: {
    command: previewBuild ? 'node e2e/paid-browser-web.js'
      : `node node_modules/vite/bin/vite.js --host 127.0.0.1 --port ${webPort} --strictPort`,
    env: { VITE_CONSULTATION_GEOCODER_URL: '/__e2e__/geocoder' },
    timeout: previewBuild ? 120000 : 60000,
    url: webUrl, reuseExistingServer: false,
  },
})
