import { chromium, expect } from '@playwright/test'
import { mkdir } from 'node:fs/promises'
import { join } from 'node:path'

const api = 'http://127.0.0.1:5191'
const job = Number(process.env.MF01_SANDBOX_JOB)
const output = process.env.MF01_SANDBOX_OUTPUT
if (!Number.isSafeInteger(job) || job <= 0 || !output) throw new Error('Specify the sandbox job and output folder.')
const response = await fetch(api + '/api/auth/me', { redirect: 'error' })
if (response.status !== 401 || !/^[0-9a-f]{32}$/.test(response.headers.get('x-smartfarm-test-run') ?? ''))
  throw new Error('Expected the disposable test backend.')
await mkdir(output, { recursive: true })
const browser = await chromium.launch({ channel: 'msedge' })
const path = '/api/installation-jobs/' + job + '/field-work'
const jobUrl = api + '/app/installation-jobs/' + job
async function account(email) {
  const context = await browser.newContext({ serviceWorkers: 'block', viewport: { width: 1440, height: 950 } })
  await context.route('**/*', route => new URL(route.request().url()).origin === api ? route.continue() : route.abort())
  const page = await context.newPage()
  await page.goto(api + '/dang-nhap')
  await page.locator('input[name=email]').fill(email)
  await page.locator('input[name=password]').fill('Test-password-123!')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.waitForURL(api + '/app/dashboard')
  await expect(page.getByText(/MF01 · Dữ liệu thử nghiệm/)).toBeVisible()
  return page
}
async function request(page, url, revision) {
  return page.evaluate(async ({ url, revision }) => {
    const token = JSON.parse(localStorage.getItem('smartfarm.api.session')).accessToken
    const res = await fetch(url, { headers: { Authorization: 'Bearer ' + token, 'Content-Type': 'application/json' },
      ...(revision != null && { method: 'POST', body: JSON.stringify({ expectedRevision: revision }) }) })
    const data = (await res.json()).data
    return { status: res.status, revision: data?.revision, canComplete: data?.canComplete, id: data?.id,
      count: data?.length, report: data?.reports?.[0]?.id }
  }, { url, revision })
}
try {
  const tech = await account('tech@example.test')
  await tech.getByRole('link', { name: 'Mở công việc mẫu' }).click()
  await expect(tech).toHaveURL(jobUrl + '?work=tests')
  const panel = tech.getByRole('region', { name: 'Kiểm thử lắp đặt', exact: true })
  const mock = panel.getByRole('button', { name: 'Tạo dữ liệu mẫu', exact: true })
  await expect(mock).toBeVisible()
  for (const width of [1440, 768, 390]) {
    await tech.setViewportSize({ width, height: 920 })
    await mock.scrollIntoViewIfNeeded()
    await expect(mock).toBeEnabled()
    expect(await panel.evaluate(el => el.scrollWidth <= el.clientWidth + 1)).toBe(true)
    await panel.screenshot({ path: join(output, 'mock-' + width + '.png') })
  }
  const before = await request(tech, path)
  expect(before.canComplete).toBe(false)
  const endpoint = path + '/tests/mock'
  expect((await request(tech, endpoint, before.revision + 1)).status).toBe(409)
  expect((await request(tech, endpoint.replace('/' + job + '/', '/2147483647/'), before.revision)).status).toBe(404)
  const admin = await account('admin@example.com')
  const owner = await account('owner@example.com')
  for (const page of [admin, owner]) expect((await request(page, endpoint, before.revision)).status).toBe(403)
  expect((await request(tech, path + '/tests')).count).toBe(0)
  const received = tech.waitForResponse(api + endpoint)
  await mock.click()
  const result = await received
  expect(result.status()).toBe(200)
  const attempt = (await result.json()).data
  expect(attempt.state).toBe('Synchronized')
  expect(attempt.results).toHaveLength(4)
  expect(attempt.results.every(r => r.status === 'Passed')).toBe(true)
  expect((await request(tech, endpoint, before.revision)).id).toBe(attempt.id)
  expect((await request(tech, path + '/tests')).count).toBe(1)
  expect((await request(tech, path)).canComplete).toBe(true)
  await panel.getByRole('button', { name: 'Chuyển sang báo cáo' }).click()
  const report = tech.getByRole('region', { name: 'Báo cáo theo chuyến', exact: true })
  await expect(report.getByText('Đủ điều kiện báo cáo hoàn thành')).toBeVisible()
  await report.screenshot({ path: join(output, 'report.png') })
  console.log('Verified roles, revision, 4 sensors, replay, and report eligibility.')
  await report.getByRole('button', { name: 'Lập báo cáo hoàn thành', exact: true }).click()
  const form = tech.getByRole('dialog')
  await form.getByLabel('Ghi chú', { exact: true }).fill('Dữ liệu mô phỏng cho thử nghiệm MF01.')
  await form.locator('input[type="file"]').setInputFiles({
    name: 'fixture.png', mimeType: 'image/png',
    buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=', 'base64'),
  })
  await form.getByRole('button', { name: 'Gửi báo cáo', exact: true }).click()
  await expect(form).toBeHidden()
  const { report: id } = await request(tech, path)
  expect(id).toBeGreaterThan(0)
  await admin.goto(api + '/app/installation-reports/' + job + '/' + id)
  const nav = admin.getByRole('navigation', { name: 'Nội dung báo cáo' })
  await nav.getByRole('button', { name: 'Kết quả kiểm thử', exact: true }).click()
  await expect(admin.getByText(/Căn cứ báo cáo.*4\/4 đạt/)).toBeVisible()
  await nav.getByRole('button', { name: 'Báo cáo', exact: true }).click()
  await admin.getByRole('button', { name: 'Duyệt kỹ thuật', exact: true }).click()
  await admin.getByRole('button', { name: 'Xác nhận', exact: true }).click()
  await expect(admin.getByRole('status').filter({ hasText: 'Đã duyệt báo cáo' })).toBeVisible()
  await owner.goto(jobUrl + '/acceptance')
  await expect(owner.getByText('4/4 cảm biến đạt', { exact: true })).toBeVisible()
  await expect(owner.getByText('9/9 thiết bị đã lắp', { exact: true })).toBeVisible()
  await owner.getByRole('button', { name: 'Xác nhận nghiệm thu', exact: true }).click()
  const confirm = owner.getByRole('dialog')
  await confirm.getByRole('checkbox').check()
  await confirm.getByRole('button', { name: 'Xác nhận nghiệm thu', exact: true }).click()
  await expect(owner.getByRole('status').filter({ hasText: 'Đã xác nhận nghiệm thu' })).toBeVisible()
  console.log('Verified technician submission, administrator review and owner acceptance.')
} finally {
  await browser.close()
}
