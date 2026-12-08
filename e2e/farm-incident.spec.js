import { test, expect } from '@playwright/test'
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { postFixtureAccount } from './account-mail.js'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'

test('an owner without a rental reports a farm incident and an administrator reads the open record', async ({ browser, page, request, baseURL }, testInfo) => {
  const origin = process.env.E2E_API_URL
  await assertIsolatedApi(origin)
  const proxy = await request.get(baseURL + '/api/public-contacts')
  expect(proxy.headers()['x-smartfarm-test-run']).toBe(process.env.SMARTFARM_TEST_RUN_ID)
  const cluster = dirname(process.env.E2E_MAILBOX)
  expect(cluster).toMatch(/postgres-[a-f0-9]{32}$/)
  const port = readFileSync(join(cluster, 'data', 'postmaster.pid'), 'utf8').split(/\r?\n/)[3]
  expect(process.env.TEST_POSTGRES_CONNECTION?.startsWith(`Host=127.0.0.1;Port=${port};Database=postgres;Username=auth_test;`)).toBe(true)

  await restrictBrowserApi(page.context(), baseURL, origin)
  page.setDefaultTimeout(10000)
  const password = process.env.SEED_ADMIN_PASSWORD
  async function signIn(email) {
    const response = await request.post(origin + '/api/auth/login', { data: { email, password } })
    expect(response.ok(), 'Sign in to the isolated API').toBe(true)
    return (await response.json()).data
  }
  const admin = await signIn(process.env.SEED_ADMIN_EMAIL)
  const headers = { Authorization: 'Bearer ' + admin.accessToken }
  const email = 'farm-incident-owner@example.test'
  const created = await postFixtureAccount(request, origin + '/api/users', { headers, data: { email, password, fullName: 'Incident Owner', roles: ['FarmOwner'] } })
  expect(created.status()).toBe(201)
  const owner = await signIn(email)
  const route = '/app/device-incidents'
  async function openAs(tab, session) {
    await tab.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
    await tab.goto(route)
  }
  async function capture(tab, name) {
    expect(await tab.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await tab.screenshot({ path: testInfo.outputPath(name + '.png'), animations: 'disabled' })
  }
  const source = page.getByLabel('Cách báo sự cố')
  const farmField = page.getByRole('combobox', { name: /^Nông trại/ })
  const submit = page.getByRole('button', { name: 'Report incident', exact: true })
  await openAs(page, owner)
  await expect(page.getByText('Không có hợp đồng đủ điều kiện báo sự cố.')).toBeVisible()
  const farmRequest = Promise.withResolvers()
  await page.route(url => url.origin === baseURL && url.pathname === '/api/farms', route => farmRequest.resolve(route), { times: 1 })
  await source.selectOption('farm')
  const intercepted = await farmRequest.promise
  await expect(page.getByText('Đang tải…', { exact: true })).toBeVisible()
  await expect(submit).toBeDisabled()
  await intercepted.fulfill({ status: 503, json: { success: false } })
  await expect(page.getByText('Không tải được danh sách nông trại.')).toBeVisible()
  await page.getByRole('button', { name: 'Thử lại' }).click()
  await expect(page.getByText('Bạn chưa có nông trại đang hoạt động để báo sự cố.')).toBeVisible()
  await expect(submit).toBeDisabled()

  const farmResponse = await request.post(origin + '/api/farms', { headers, data: { name: 'Vườn kiểm thử' } })
  expect(farmResponse.status()).toBe(201)
  const farm = (await farmResponse.json()).data
  const userId = (await created.json()).data.id
  const membersUrl = origin + '/api/farms/' + farm.id + '/members'
  const member = await request.post(membersUrl, { headers, data: { userId } })
  expect(member.ok()).toBe(true)
  const adminContext = await browser.newContext({ baseURL })
  try {
    await restrictBrowserApi(adminContext, baseURL, origin)
    const adminPage = await adminContext.newPage()
    adminPage.setDefaultTimeout(10000)
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 900 })
      await adminPage.setViewportSize({ width, height: 900 })
      await source.selectOption('device')
      await source.selectOption('farm')
      await farmField.selectOption(String(farm.id))
      const description = page.getByLabel('Incident description')
      await description.fill('   ')
      await submit.click()
      await expect(page.getByText('Hãy nhập mô tả sự cố.')).toBeVisible()
      const message = 'Vườn mất dữ liệu cảm biến ' + width
      await description.fill(message)
      if (width === 1440) {
        await page.getByLabel('Add evidence images').setInputFiles({
          name: 'sensor.png', mimeType: 'image/png',
          buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jCfoAAAAASUVORK5CYII=', 'base64'),
        })
        await expect(page.getByRole('form', { name: 'Report device incident' }).getByAltText('Evidence image 1')).toBeVisible()
      }
      await farmField.scrollIntoViewIfNeeded()
      await capture(page, 'owner-farm-' + width)
      const saved = page.waitForResponse(response => response.request().method() === 'POST' && response.url().endsWith('/api/device-incidents'))
      await submit.click()
      const response = await saved
      expect(response.status()).toBe(201)
      const { id } = (await response.json()).data
      const receipt = page.getByText('Đã gửi báo cáo sự cố #' + id + '.')
      await expect(receipt).toBeVisible()
      if (width === 390) {
        await receipt.scrollIntoViewIfNeeded()
        await capture(page, 'owner-receipt-390')
      }

      if (width === 1440) await openAs(adminPage, admin)
      else await adminPage.reload()
      await expect(adminPage.getByLabel('Cách báo sự cố')).toHaveCount(0)
      await adminPage.getByRole('button', { name: 'Open incident #' + id, exact: true }).click()
      const heading = adminPage.getByRole('heading', { name: 'Device incident #' + id, exact: true })
      await expect(heading).toBeVisible()
      const detail = adminPage.getByRole('region', { name: 'Device incident #' + id, exact: true })
      await expect(detail.locator('[data-status="OPEN"]')).toBeVisible()
      await expect(detail.getByText('Chưa xác định thiết bị', { exact: true })).toBeVisible()
      await expect(detail.getByText(message, { exact: true })).toBeVisible()
      if (width === 1440) await expect(detail.getByAltText('Evidence image 1')).toBeVisible()
      await heading.scrollIntoViewIfNeeded()
      await capture(adminPage, 'admin-open-' + width)
    }
    const remove = await request.delete(membersUrl + '/' + userId, { headers })
    expect(remove.ok()).toBe(true)
    await page.getByLabel('Incident description').fill('Chưa gửi do mất quyền')
    await submit.click()
    await expect(page.getByText('Bạn không có quyền báo sự cố tại nông trại này.')).toBeVisible()
    await expect(page.getByText('Bạn chưa có nông trại đang hoạt động để báo sự cố.')).toBeVisible()
    await expect(submit).toBeDisabled()
    await expect(page.getByLabel('Incident description')).toHaveValue('Chưa gửi do mất quyền')
    await adminPage.goto('/app/dashboard')
    await adminPage.goBack()
    await expect(adminPage.getByRole('button', { name: /Open incident/ })).toHaveCount(3)
  } finally {
    await adminContext.close()
  }
})
