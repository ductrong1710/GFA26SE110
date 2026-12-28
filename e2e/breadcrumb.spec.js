import { expect, test } from '@playwright/test'

const consultation = { id: 42, customerName: 'Khách thử', status: 'IN_PROGRESS', engineerId: 5, history: [] }
const payment = { orderCode: 11, consultationId: 42, rentalProposalId: 7,
  customerName: consultation.customerName, paymentType: 'RENTAL_DEPOSIT', status: 'EXPIRED', amountVnd: 66000 }

async function mockWorkspace(page, role) {
  const user = { id: 5, fullName: 'Tài khoản kiểm thử', roles: [role] }
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'fixture', refreshToken: 'fixture' })), user)
  const requests = []
  await page.route(url => url.pathname.startsWith('/api/'), route => {
    const path = new URL(route.request().url()).pathname
    requests.push(path)
    expect(route.request().method()).toBe('GET')
    const data = {
      '/api/auth/me': user,
      '/api/payments/payos': [payment],
      '/api/consultations/42': consultation,
      '/api/consultations/42/site-visit': { channel: 'ONLINE', revision: 0, history: [] },
      '/api/consultations/42/proposals/7': { id: 7, consultationId: 42, status: 'WAITING_DEPOSIT', zones: [] },
      '/api/consultations/42/proposals/7/deposit-payment/details': { holds: [], transactions: [payment], depositOverview: {} },
      '/api/public-devices/7': { id: 7, title: 'Cảm biến DHT11 ' + 'đo nhiệt độ và độ ẩm '.repeat(8), measurements: [] },
    }[path] ?? []
    const pagination = path === '/api/payments/payos' || path === '/api/notifications' || new URL(route.request().url()).searchParams.has('page')
      ? { page: 1, totalItems: 1, totalPages: 1, pageSize: 10 } : undefined
    return route.fulfill({ json: { success: true, data, pagination } })
  })
  return requests
}

test('Breadcrumb thanh toán giữ URL cấp cha và tên động sau F5', async ({ page }) => {
  await mockWorkspace(page, 'FarmAdministrator')
  const header = page.locator('.app-topbar')
  const trail = page.getByRole('navigation', { name: 'Đường dẫn' })
  const moduleTitle = header.getByRole('heading', { name: 'Quản lý thanh toán', exact: true })
  const list = '/app/payments?search=Kh%C3%A1ch&status=EXPIRED&page=2'
  await page.goto(list, { waitUntil: 'domcontentloaded' })
  await expect(moduleTitle).toBeVisible()
  await expect(trail).toHaveCount(0)
  await page.getByRole('link', { name: 'Chi tiết', exact: true }).click()
  await expect(trail.locator('[aria-current="page"]')).toHaveText('Chi tiết thanh toán đặt cọc #7')
  await expect(moduleTitle).toBeVisible()
  await page.reload({ waitUntil: 'domcontentloaded' })
  await expect(trail.locator('[aria-current="page"]')).toHaveText('Chi tiết thanh toán đặt cọc #7')
  await expect(trail.getByRole('link')).toHaveAttribute('href', list)
  await expect(page.getByRole('link', { name: 'Xem hồ sơ tư vấn' })).toBeVisible()
  await trail.getByRole('link').click()
  await expect(page).toHaveURL(url => url.pathname + url.search === list)
  await page.goto('/app/payments/rental-deposits/42/7', { waitUntil: 'domcontentloaded' })
  await expect(trail.locator('[aria-current="page"]')).toHaveText('Chi tiết thanh toán đặt cọc #7')
  await expect(trail.getByRole('link')).toHaveAttribute('href', '/app/payments')
  for (const width of [390, 768, 1440]) {
    await page.setViewportSize({ width, height: 850 })
    await expect(header.getByRole('button', { name: 'Tài khoản Tài khoản kiểm thử, Quản trị viên', exact: true })).toBeVisible()
    await expect(header.locator('.app-current-page-icon')).toBeVisible()
    await expect(header.getByRole('navigation', { name: 'Đường dẫn' })).toHaveCount(0)
    const bounds = await page.locator('.app-workspace').evaluate(workspace => {
      const header = workspace.querySelector('.app-topbar').getBoundingClientRect()
      const trail = workspace.querySelector('.smartfarm-breadcrumb').getBoundingClientRect()
      const main = workspace.querySelector('#app-main')
      const contentLeft = main.getBoundingClientRect().left + parseFloat(getComputedStyle(main).paddingLeft)
      return { below: trail.top >= header.bottom, above: trail.bottom <= main.getBoundingClientRect().top, aligned: trail.left === contentLeft }
    })
    expect(bounds).toEqual({ below: true, above: true, aligned: true })
    expect(await header.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true)
    await trail.screenshot({ path: test.info().outputPath(`breadcrumb-${width}.png`) })
  }
})

test('Header giữ tiêu đề Tư vấn trên trang hồ sơ và báo cáo khảo sát', async ({ page }) => {
  await mockWorkspace(page, 'FarmAdministrator')
  const header = page.locator('.app-topbar')
  const trail = page.getByRole('navigation', { name: 'Đường dẫn' })
  await page.goto('/app/consultations/42/survey/7', { waitUntil: 'domcontentloaded' })
  await expect(header.getByRole('heading', { name: 'Tư vấn', exact: true })).toBeVisible()
  await expect(trail.locator('[aria-current="page"]')).toContainText('Báo cáo khảo sát')
  const back = trail.getByRole('link', { name: /Chi tiết tư vấn #42/ })
  await expect(back).toHaveAttribute('href', '/app/consultations/42?section=survey')
  await back.click()
  await expect(trail.locator('[aria-current="page"]')).toHaveText('Chi tiết tư vấn #42')
  await expect(header.getByRole('heading', { name: 'Tư vấn', exact: true })).toBeVisible()
  await trail.getByRole('link', { name: 'Tư vấn', exact: true }).click()
  await expect(page).toHaveURL(/\/app\/consultations$/)
  await expect(trail).toHaveCount(0)
})

test('Breadcrumb công khai dùng tên thiết bị và liên kết Trang chủ, Thiết bị', async ({ page }) => {
  await mockWorkspace(page, 'FarmOwner')
  await page.setViewportSize({ width: 390, height: 850 })
  await page.goto('/thiet-bi/7', { waitUntil: 'domcontentloaded' })
  const trail = page.getByRole('navigation', { name: 'Đường dẫn' })
  await expect(trail.locator('[aria-current="page"]')).toContainText('Cảm biến DHT11')
  await expect(trail.getByRole('link', { name: 'Trang chủ' })).toHaveAttribute('href', '/')
  await trail.getByRole('link', { name: 'Thiết bị', exact: true }).click()
  await expect(trail.locator('[aria-current="page"]')).toHaveText('Thiết bị')
})

for (const role of ['FarmEngineer', 'Technician', 'FarmOwner']) {
  test(`Breadcrumb không cấp quyền thanh toán cho ${role}`, async ({ page }) => {
    const requests = await mockWorkspace(page, role)
    await page.goto('/app/payments/rental-deposits/42/7', { waitUntil: 'domcontentloaded' })
    await expect(page.locator('#app-main')).toContainText(/access denied|không có quyền/i)
    await expect(page.getByRole('navigation', { name: 'Đường dẫn' })).toHaveCount(0)
    expect(requests.filter(path => path.includes('/deposit-payment/'))).toHaveLength(0)
  })
}

test('Admin sidebar preserves scroll and batch codes stay aligned', async ({ page }, info) => {
  await mockWorkspace(page, 'FarmAdministrator')
  await page.route('**/api/admin/inventory/batches*', route => route.fulfill({ json: {
    success: true, pagination: { totalItems: 2, totalPages: 1 },
    data: ['123', 'DEMO-20261207'].map(batchKey => ({ productId: 1, sku: 'PILOT-UAV-01', batchKey,
      receipts: 1, quantity: 1, onShelf: 1, issued: 0, damaged: 0, waitingRepair: 0, retired: 0,
      firstDate: '2026-12-07', lastDate: '2026-12-07' })),
  } }))
  await page.setViewportSize({ width: 1440, height: 720 })
  await page.goto('/app/payments')
  const nav = page.locator('.app-sidebar-nav')
  await nav.locator('summary').filter({ hasText: 'Quản trị' }).click()
  const before = await nav.evaluate(el => { el.scrollTop = el.scrollHeight; return el.scrollTop })
  expect(before).toBeGreaterThan(0)
  await nav.getByRole('link', { name: 'Quản lý kho' }).click()
  await page.getByRole('button', { name: 'Lô hàng', exact: true }).click()
  const codes = page.locator('.inventory-batch-code')
  await expect(codes).toHaveCount(2)
  expect(await nav.evaluate(el => el.scrollTop)).toBe(before)
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 720 })
    const sizes = await codes.evaluateAll(nodes => nodes.map(el => [el.offsetWidth, el.offsetHeight]))
    expect(sizes[0]).toEqual(sizes[1])
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width + 1)
    await page.screenshot({ animations: 'disabled', path: info.outputPath('inventory-batches-' + width + '.png') })
  }
  await codes.last().click()
  await expect(page.getByRole('heading', { name: 'PILOT-UAV-01 · DEMO-20261207' })).toBeVisible()
})
