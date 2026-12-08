import { completeFixtureAccount } from './account-mail.js'
import { expect, test } from '@playwright/test'

test('FarmOwner submits and revisits a new garden while Admin and AE keep their own workspace', async ({ page, browser, request }) => {
  const origin = process.env.E2E_API_URL
  if (origin !== 'http://127.0.0.1:5189' || !/^Host=127\.0\.0\.1;Port=(?!5432;)[1-9]\d+;Database=postgres;Username=auth_test;/.test(process.env.TEST_POSTGRES_CONNECTION ?? '')) {
    throw new Error('Run this spec with the disposable PostgreSQL browser runner')
  }
  const base = new URL(page.url() === 'about:blank' ? 'http://127.0.0.1:5179' : page.url()).origin
  const password = 'Garden-Browser-123!'
  const prefix = '/api/consultations/my'
  async function call(method, path, data, headers) {
    const response = await request.fetch(origin + path, { method, data, headers })
    expect(response.ok(), path).toBe(true)
    return response.json()
  }
  const login = async (email, password) => (await call('POST', '/api/auth/login', { email, password })).data
  const auth = account => ({ Authorization: 'Bearer ' + account.accessToken })
  const admin = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  async function account(email, fullName, role) {
    const id = (await call('POST', '/api/users', { email, fullName, roles: [role] }, auth(admin))).data.id
    await completeFixtureAccount(email, password)
    return { id, session: await login(email, password) }
  }
  const owner = await account('garden-owner@example.test', 'Chủ vườn kiểm thử', 'FarmOwner')
  const other = await account('garden-other@example.test', 'Chủ vườn khác', 'FarmOwner')
  const engineer = await account('garden-ae@example.test', 'AE kiểm thử', 'FarmEngineer')
  async function openAs(session, path, viewport = { width: 1440, height: 900 }) {
    const view = await browser.newPage({ baseURL: base, viewport })
    await view.addInitScript(session => {
      if (!localStorage.getItem('smartfarm.api.session')) localStorage.setItem('smartfarm.api.session', JSON.stringify(session))
    }, session)
    await view.goto(path)
    return view
  }
  const formPath = '/app/my-consultations/new'
  const view = await openAs(owner.session, '/app/my-consultations', { width: 390, height: 844 })
  await expect(view.getByText('Bạn chưa gửi yêu cầu tư vấn nào')).toBeVisible()
  await view.getByRole('link', { name: 'Tạo yêu cầu tư vấn cho vườn mới' }).click()
  await expect(view).toHaveURL(new RegExp(formPath + '$'))
  await expect(view.getByLabel('Họ tên')).toHaveValue('Chủ vườn kiểm thử')
  await expect(view.getByLabel('Email')).toHaveValue('garden-owner@example.test')
  await expect(view.getByLabel('Số điện thoại')).toHaveValue('')
  async function submit(farm, phone) {
    for (const [label, value] of [
      ['Vị trí vườn', farm], ['Diện tích (ha)', '2'], ['Cây trồng', 'Xoài'],
      ['Dịch vụ cần tư vấn', 'Theo dõi độ ẩm'], ['Mô tả nhu cầu', 'Khảo sát vị trí đặt cảm biến'],
    ]) await view.getByLabel(label, { exact: true }).fill(value)
    await view.getByLabel('Hình thức tư vấn').selectOption('ON_SITE')
    await view.getByLabel('Số điện thoại').fill(phone)
    const submission = view.waitForResponse(r => r.url().endsWith(prefix + '/new-garden') && r.request().method() === 'POST')
    await view.getByRole('button', { name: 'Gửi yêu cầu' }).click()
    const response = await submission
    expect(response.status()).toBe(201)
    const id = (await response.json()).data.id
    await expect(view.getByRole('heading', { name: 'Yêu cầu #' + id })).toBeVisible()
    await expect(view.getByText(farm, { exact: true })).toBeVisible()
    return id
  }
  const first = await submit('Vườn phía đông', '0901234567')
  await view.goto(formPath)
  await expect(view.getByLabel('Số điện thoại')).toHaveValue('0901234567')
  const second = await submit('Vườn phía tây', '0912345678')
  const adminHeaders = auth(admin)
  expect((await call('GET', '/api/consultations/' + first, undefined, adminHeaders)).data.phone).toBe('0901234567')
  const details = (await call('GET', '/api/consultations/' + second, undefined, adminHeaders)).data
  expect({ owner: details.ownerId, farm: details.farmId, phone: details.phone })
    .toEqual({ owner: owner.id, farm: null, phone: '0912345678' })
  expect((await request.get(origin + prefix + '/' + second, { headers: auth(other.session) })).status()).toBe(404)
  for (let index = 0; index < 19; index++) {
    await call('POST', prefix + '/new-garden', { farmLocation: 'Vườn phân trang ' + index, farmArea: 1, cropType: 'Xoài',
      serviceNeed: 'Tư vấn', content: 'Kiểm tra phân trang', preferredChannel: 'ONLINE', phone: '0912345678' }, auth(owner.session))
  }
  await view.goto('/app/my-consultations')
  await expect(view.getByRole('link', { name: '#' + first, exact: true })).toHaveCount(0)
  const navigation = view.getByRole('navigation', { name: 'Phân trang yêu cầu tư vấn' })
  await navigation.getByRole('button', { name: 'Trang 2', exact: true }).click()
  await expect(view.getByRole('link', { name: '#' + first, exact: true })).toBeVisible()
  expect(await view.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)

  const guest = await browser.newPage({ baseURL: base })
  await guest.goto('/tu-van')
  await expect(guest.getByRole('form', { name: 'Yêu cầu tư vấn' })).toBeVisible()
  const adminView = await openAs(admin, '/app/consultations')
  await adminView.getByRole('tab', { name: /^Chờ phân công/ }).click()
  await adminView.getByLabel('Tìm kiếm mã yêu cầu, tên khách hàng, địa chỉ hoặc nhu cầu').fill('#' + second)
  await adminView.getByRole('button', { name: 'Tìm kiếm', exact: true }).click()
  const results = adminView.getByRole('table', { name: 'Yêu cầu tư vấn', exact: true })
  await expect(results.locator('tbody tr')).toHaveCount(1)
  const requestedGarden = results.getByRole('row').filter({ has: adminView.getByRole('cell', { name: '#' + second, exact: true }) })
  await expect(requestedGarden.getByText('Khách hàng hiện hữu', { exact: true })).toBeVisible()
  await requestedGarden.getByRole('link', { name: 'Chi tiết', exact: true }).click()
  await expect(adminView.getByRole('button', { name: 'Phân công AE', exact: true })).toBeVisible()
  await adminView.getByRole('button', { name: 'Tổng quan hồ sơ', exact: true }).click()
  await expect(adminView.getByRole('button', { name: 'Tổng quan hồ sơ', exact: true })).toHaveAttribute('aria-pressed', 'true')
  await expect(adminView.getByRole('definition').filter({ hasText: /^Vườn phía tây$/ })).toBeVisible()
  await call('POST', '/api/consultations/' + second + '/assign', { engineerId: engineer.id }, adminHeaders)
  const ae = await openAs(engineer.session, '/app/consultations/' + second)
  await expect(ae.getByRole('heading', { name: 'Phản hồi công việc' })).toBeVisible()
  await ae.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
  await expect(ae.getByRole('button', { name: 'Khảo sát và báo cáo' })).toBeVisible()
  await ae.goto('/app/my-consultations')
  await expect(ae.getByRole('heading', { name: 'Yêu cầu tư vấn', exact: true })).toHaveCount(0)
  await Promise.all([view.close(), guest.close(), adminView.close(), ae.close()])
})
