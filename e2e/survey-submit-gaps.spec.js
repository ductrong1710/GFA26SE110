import { expect, test } from '@playwright/test'

const policy = {
  policyVersionId: 1, policyVersionCode: 'CROPFLEX-1',
  basic: { packageRateBps: 500, supportRateBps: 2000, supportMultiplier: 2 },
  standard: { packageRateBps: 1000, supportRateBps: 5000, supportMultiplier: 3 },
  premium: { packageRateBps: 1500, supportRateBps: 10000, supportMultiplier: 3 },
}
const device = { publicContentId: 9, quantity: 1, monthlyRentVnd: 25000 }
const farmProducts = [
  { id: 91, title: 'UAV kiểm thử', sku: 'UAV-TEST', deploymentRole: 'UAV', revision: 1,
    estimatedMonthlyRentVnd: 100000, availableQuantity: 2 },
  { id: 92, title: 'Bộ thu trên thiết bị bay kiểm thử', sku: 'UAV-GATEWAY-TEST', deploymentRole: 'UAV_GATEWAY', revision: 1,
    estimatedMonthlyRentVnd: 50000, availableQuantity: 2 },
]
const farmDevices = { devices: farmProducts.map(product => ({ publicContentId: product.id, productName: product.title,
  sku: product.sku, deploymentRole: product.deploymentRole, quantity: 1,
  priceRevision: product.revision, monthlyRentVnd: product.estimatedMonthlyRentVnd })), landingPoints: [], gatewayMounts: [] }
const completeZone = { crop: 'Lúa', growth: 'Đẻ nhánh', description: 'Khu canh tác',
  cropCondition: 'Bình thường', notes: 'Không có', declaredAreaHa: 1, verification: 'UNVERIFIED',
  power: 'UNKNOWN', rentalMonths: 6, deviceRecommendations: [device], cropFlex: { packageCode: 'NONE' } }
const zone = (id, fields = {}) => ({ ...completeZone, name: 'Zone ' + id,
  key: '91928cf7-a0d0-41fa-94ba-cb65c7fd576' + id, ...fields })

async function setup(page, baseURL, zones, { farm = {}, rejection } = {}) {
  const origin = new URL(baseURL).origin
  const user = { id: 4, fullName: 'AE kiểm thử', roles: ['FarmEngineer'] }
  const posts = []
  await page.addInitScript(account => localStorage.setItem('smartfarm.api.session',
    JSON.stringify({ user: account, accessToken: 'test', refreshToken: 'test' })), user)
  await page.route(url => url.origin !== origin, route => route.abort())
  await page.route(url => url.origin === origin && url.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (route.request().method() !== 'GET') {
      posts.push(path)
      if (path.endsWith('/submit') && rejection)
        return route.fulfill({ status: rejection.status, json: { success: false, message: rejection.message } })
      return route.abort()
    }
    const data = path === '/api/auth/me' ? user
      : path === '/api/consultations/946' ? { id: 946, engineerId: 4, status: 'IN_PROGRESS', processingChannel: 'ONLINE', history: [] }
      : path.endsWith('/site-visit') ? { channel: 'ONLINE' }
      : path.endsWith('/crop-flex-policy') ? policy
      : path.endsWith('/rental-catalog') ? [{ id: 9, title: 'DHT11', availableQuantity: 10, estimatedMonthlyRentVnd: 25000 }, ...farmProducts]
      : path.endsWith('/online-report') ? [{ id: 151, revision: 1, version: 1, status: 'Draft', content: {
        farmName: 'Vườn kiểm thử', address: 'Cần Thơ', areaUnit: 'ha', verification: 'CUSTOMER', draftStep: 2,
        rentalPlanVersion: 1, declaredArea: 3, crop: 'Lúa', description: 'Đất bằng', monitoringNeeds: 'Độ ẩm',
        requestedInstallationAt: new Date(Date.now() + 86400000).toISOString(),
        boundary: { type: 'Polygon', coordinates: [[[106, 10], [106.1, 10], [106, 10.1], [106, 10]]] },
        zones, farmDevices, ...farm,
      } }] : []
    return route.fulfill({ json: { success: true, data } })
  })
  await page.goto('/app/consultations/946/survey/edit')
  return posts
}

for (const width of [1440, 390]) {
  test('Zone error navigation and responsive validation at ' + width, async ({ page, baseURL }) => {
    await page.setViewportSize({ width, height: 844 })
    const posts = await setup(page, baseURL, [
      zone(1, { deviceRecommendations: [], cropCondition: '' }),
      zone(2, { rentalMonths: null }),
      zone(3, { deviceRecommendations: [], cropFlex: { packageCode: 'STANDARD', policyVersionId: 1,
        policyVersionCode: 'CROPFLEX-1', previewTerms: policy.standard } }),
    ], { farm: { monitoringNeeds: '', description: '', requestedInstallationAt: null } })
    const send = page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt', exact: true })
    const errors = page.getByRole('alert').filter({ hasText: 'Báo cáo chưa đủ điều kiện gửi' })
    await send.click()
    await expect(errors.locator('li')).toHaveCount(8)
    expect(await errors.evaluate(panel => {
      const viewport = document.documentElement
      return viewport.scrollWidth <= viewport.clientWidth + 1 && panel.scrollWidth <= panel.clientWidth + 1 &&
        [...panel.querySelectorAll('li')].every(row => {
          const [content, action] = row.children
          return content.getBoundingClientRect().right <= action.getBoundingClientRect().left
        })
    })).toBe(true)
    await expect(errors.locator('li').last().getByRole('button')).toBeVisible()
    await errors.locator('li').last().scrollIntoViewIfNeeded()
    await expect(send).toBeEnabled()

    const popup = page.getByRole('dialog', { name: 'Chỉnh sửa thông tin khu vực' })
    async function edit(id, message, field) {
      await errors.locator('li').filter({ hasText: 'Zone ' + id }).filter({ hasText: message }).getByRole('button').click()
      await expect(popup.getByRole('textbox', { name: 'Tên khu vực', exact: true })).toHaveValue('Zone ' + id)
      const target = popup.locator('[data-report-field="' + field + '"]')
      await expect(target).toBeFocused()
      await expect(target).toBeInViewport()
      expect(await target.evaluate(el => el.getBoundingClientRect().top < el.closest('dialog').getBoundingClientRect().bottom)).toBe(true)
    }
    const summary = () => page.getByRole('button', { name: '3. Tổng hợp và gửi báo cáo' }).click()
    const cancel = () => popup.getByRole('button', { name: 'Hủy', exact: true }).click()
    await edit(1, 'Chưa chọn thiết bị', 'devices')
    await cancel()
    await summary()
    await edit(2, 'Chọn thời hạn thuê', 'rentalMonths')
    await expect(popup.getByLabel('Số lượng DHT11')).toHaveValue('1')
    await popup.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
    await cancel()
    await page.getByRole('button', { name: 'Hủy chỉnh sửa', exact: true }).click()
    await summary()
    await edit(2, 'Chọn thời hạn thuê', 'rentalMonths')
    await expect(popup.getByLabel('Thời hạn thuê dự kiến (tháng)')).toHaveValue('')
    await popup.getByLabel('Thời hạn thuê dự kiến (tháng)').fill('6')
    await popup.getByRole('button', { name: 'Lưu khu vực', exact: true }).click()
    await summary()
    await expect(errors.locator('li').filter({ hasText: 'Zone 2' })).toHaveCount(0)
    await expect(errors).toContainText('Chưa nhập nhu cầu giám sát')
    await edit(3, 'chưa đủ điều kiện tính phí', 'cropFlex')
    await expect(popup.getByRole('radio', { name: /^CropFlex Standard/ })).toBeChecked()
    await cancel()
    expect(posts).toEqual([])
  })
}

for (const failure of [
  { status: 401, message: 'Phiên đăng nhập đã hết hạn' },
  { status: 403, message: 'Bạn không có quyền' },
  { status: 409, message: 'Hồ sơ chưa sẵn sàng lập báo cáo.' },
  { status: 409, message: 'Báo cáo đã thay đổi. Hãy tải lại.' },
]) {
  test('responds once when submit returns ' + failure.status + ' ' + failure.message, async ({ page, baseURL }) => {
    const posts = await setup(page, baseURL, [zone(1)], { rejection: failure })
    await page.getByRole('button', { name: 'Gửi quản trị viên phê duyệt', exact: true }).click()
    await page.getByRole('button', { name: 'Xác nhận gửi báo cáo' }).click()
    if (failure.status === 401) {
      await expect(page).toHaveURL(/\/dang-nhap(?:[?#]|$)/)
      await expect(page.getByRole('button', { name: 'Đăng nhập', exact: true })).toBeVisible()
      expect(await page.evaluate(() => localStorage.getItem('smartfarm.api.session'))).toBeNull()
    } else await expect(page.getByText(failure.message, { exact: false }).first()).toBeVisible()
    await expect(page.getByText('Gửi báo cáo thành công')).toHaveCount(0)
    expect(posts).toEqual(['/api/consultations/946/online-report/submit'])
    if (failure.status === 409) await expect(page.getByText('Dữ liệu đã nhập vẫn được giữ nguyên.')).toBeVisible()
  })
}
