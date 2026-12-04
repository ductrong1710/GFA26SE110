import { defineConfig } from '@playwright/test'

const browser = process.env.E2E_BROWSER ?? 'msedge'
if (!['msedge', 'chrome', 'firefox'].includes(browser)) throw new Error('E2E_BROWSER must be msedge, chrome or firefox.')
const paidFixture = process.env.E2E_PAID_FIXTURE === '1'
const webPort = paidFixture ? 5192 : 5179
const webUrl = `http://127.0.0.1:${webPort}`

export default defineConfig({
  testDir: './e2e',
  globalSetup: './e2e/test-mailbox.js',
  workers: 1,
  timeout: 180000,
  use: { baseURL: process.env.CONSULTATION_DEV_URL || webUrl, browserName: browser === 'firefox' ? 'firefox' : 'chromium',
    channel: browser === 'firefox' ? undefined : browser,
    launchOptions: { executablePath: process.env.E2E_BROWSER_EXECUTABLE },
    headless: true, screenshot: 'only-on-failure', trace: 'retain-on-failure' },
  webServer: process.env.CONSULTATION_DEV_URL ? undefined : {
    command: paidFixture
      ? `node node_modules/vite/bin/vite.js preview --host 127.0.0.1 --port ${webPort} --strictPort`
      : `node node_modules/vite/bin/vite.js --host 127.0.0.1 --port ${webPort} --strictPort`,
    url: webUrl, reuseExistingServer: false,
  },
})
