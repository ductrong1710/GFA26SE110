import { test, expect } from '@playwright/test'
import { vietnamDateTimeInput } from '../src/utils/display.js'

const seed = process.env.E2E_MF03_FIXTURE ? JSON.parse(process.env.E2E_MF03_FIXTURE) : null
const image = { name: 'evidence.png', mimeType: 'image/png', buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') }
test.use({ actionTimeout: 15000 })
let clientErrors = []
test.beforeEach(() => { clientErrors = [] })
test.afterEach(() => { expect(clientErrors).toEqual([]) })
test.beforeEach(() => { if (!seed || process.env.E2E_API_URL !== 'http://127.0.0.1:5189') throw new Error('Run the isolated MF03 browser runner.') })
async function login(browser, id) {
  const context = await browser.newContext()
  const page = await context.newPage()
  page.on('pageerror', error => clientErrors.push(error.message))
  page.on('console', message => { if (message.type() === 'error' && message.text().includes('same key')) clientErrors.push(message.text()) })
  await page.goto('/dang-nhap')
  await page.getByLabel('Email', { exact: true }).fill(seed.accounts[id])
  await page.locator('input[name=password]').fill('Test-password-123!')
  await page.locator('button[type=submit]').click()
  await expect(page).toHaveURL(/\/app/)
  return page
}
async function command(page, path, action, status = 200) {
  const response = page.waitForResponse(r => r.url().includes(path) && ['POST', 'PUT'].includes(r.request().method()))
  await action()
  const result = await response
  expect(result.status(), await result.text()).toBe(status)
  return (await result.json()).data
}
async function open(page, id) {
  await page.goto(`/app/service-jobs?jobId=${id}`)
  await expect(page.getByRole('region', { name: `Công việc dịch vụ #${id}`, exact: true })).toBeVisible()
}
async function evidence(page, label) {
  const group = page.getByRole('group', { name: label, exact: true })
  await group.getByLabel("Thêm ảnh bằng chứng").setInputFiles(image)
  await expect(group.getByAltText("Ảnh bằng chứng 1")).toBeVisible()
}
async function assign(admin, tech, day, create = false) {
  const form = admin.getByRole('form', { name: "Phân công dịch vụ" })
  await form.getByLabel("Lịch hẹn", { exact: true }).fill(vietnamDateTimeInput(new Date(Date.now() + day * 86400000).toISOString()))
  await expect(form.getByRole('combobox', { name: "Kỹ thuật viên", exact: true })).toBeEnabled()
  await expect(form.getByRole('combobox', { name: "Kỹ thuật viên", exact: true }).locator(`option[value="${tech}"]`)).toHaveCount(1)
  await form.getByRole('combobox', { name: "Kỹ thuật viên", exact: true }).selectOption(String(tech))
  await form.getByLabel("Ghi chú phân công").fill('Browser verified assignment')
  return command(admin, create ? '/jobs' : '/assignment', () => form.getByRole('button', { name: create ? "Tạo công việc dịch vụ" : "Lưu phân công", exact: true }).click(), create ? 201 : 200)
}
async function report(tech) {
  const form = tech.getByRole('region', { name: "Báo cáo dịch vụ của kỹ thuật viên" })
  for (const [name, text] of [["Nguyên nhân", 'Controller fault'], ["Công việc đã thực hiện", 'Repair and test'], ["Linh kiện đã sử dụng", 'As approved'], ["Kết quả kiểm tra", 'Stable connection'], ["Ghi chú", 'Evidence reviewed']]) await form.getByLabel(name, { exact: true }).fill(text)
  for (const name of ["Kết nối", "Vận hành"]) await form.getByRole('combobox', { name, exact: true }).selectOption('true')
  await evidence(form, "Biên bản bàn giao dịch vụ đã ký")
  return command(tech, '/reports', () => form.getByRole('button', { name: "Gửi báo cáo dịch vụ" }).click(), 201)
}
for (const [index, mode] of ['maintenance', 'free-rework-reject', 'paid', 'replacement'].entries()) {
  test(`three roles complete ${mode} with real API`, async ({ browser }) => {
    const f = seed.fixture
    const pages = await Promise.all([login(browser, f.AdminId), login(browser, f.OwnerAId), login(browser, f.TechnicianBId), login(browser, f.TechnicianAId)])
    const [admin, owner, tech, rejecting] = pages
    try {
      let job
      if (mode === 'maintenance') {
        await admin.goto('/app/maintenance-schedules')
        await admin.getByRole('button', { name: "Lịch mới" }).click()
        await admin.getByRole('combobox', { name: "Phạm vi lịch", exact: true }).selectOption('DEVICE')
        await admin.getByRole('combobox', { name: "Hợp đồng thuê", exact: true }).selectOption(String(seed.contractId))
        await admin.getByRole('combobox', { name: "Thiết bị thuê", exact: true }).selectOption(String(f.AssignmentId))
        await admin.getByLabel("Chính sách dịch vụ").fill('Browser maintenance policy')
        await admin.getByLabel("Chu kỳ (ngày)").fill('30')
        await admin.getByLabel("Lần bảo trì tiếp theo").fill(vietnamDateTimeInput(new Date(Date.now() + 65000).toISOString()))
        const policy = await command(admin, '/maintenance-schedules', () => admin.getByRole('button', { name: "Tạo lịch", exact: true }).click(), 201)
        await expect(async () => {
          await admin.reload()
          await admin.getByRole('button', { name: `Mở lịch #${policy.id}` }).click()
          await expect(admin.getByRole('region', { name: "Lịch sử công việc bảo trì" }).getByRole('link')).toHaveCount(1)
        }).toPass({ timeout: 90000, intervals: [1000, 2000, 4000] })
        const link = admin.getByRole('region', { name: "Lịch sử công việc bảo trì" }).getByRole('link')
        job = { id: Number(await link.innerText()) }
        await link.click()
        await expect(admin.getByText("Chưa phân công", { exact: true }).first()).toBeVisible()
        await assign(admin, f.TechnicianBId, 15)
      } else {
      await owner.goto('/app/device-incidents')
      await owner.getByRole('combobox', { name: "Hợp đồng thuê", exact: true }).selectOption(String(seed.contractId))
      await owner.getByRole('combobox', { name: "Thiết bị được giao", exact: true }).selectOption(String(f.AssignmentId))
      await owner.getByLabel("Mô tả sự cố").fill(`Browser ${mode}`)
      const incident = await command(owner, '/device-incidents', () => owner.getByRole('button', { name: "Gửi báo cáo sự cố", exact: true }).click(), 201)
      await admin.goto('/app/device-incidents')
      await admin.getByRole('button', { name: `Mở sự cố #${incident.id}`, exact: true }).click()
      job = await assign(admin, mode === 'free-rework-reject' ? f.TechnicianAId : f.TechnicianBId, 15 + index * 3, true)
      }
      if (mode === 'free-rework-reject') {
        await open(rejecting, job.id)
        await rejecting.getByLabel('Lý do / ghi chú').fill('Cannot attend this job')
        await command(rejecting, '/reject', () => rejecting.getByRole('button', { name: 'Từ chối việc', exact: true }).click())
        await open(admin, job.id)
        await assign(admin, f.TechnicianBId, 18)
        await expect(admin.getByRole('combobox', { name: "Kỹ thuật viên", exact: true }).locator(`option[value="${f.TechnicianAId}"]`)).toHaveCount(0)
      }
      if (mode === 'paid') {
        const outsider = await login(browser, f.OwnerBId)
        try {
          const denied = outsider.waitForResponse(r => r.url().endsWith(`/api/service-jobs/${job.id}`))
          await outsider.goto(`/app/service-jobs?jobId=${job.id}`)
          expect((await denied).status()).toBe(403)
          await expect(outsider.getByRole('form', { name: "Chủ nông trại duyệt chi phí" })).toHaveCount(0)
        } finally { await outsider.context().close() }
      }
      await open(tech, job.id)
      await tech.getByLabel('Lý do / ghi chú').fill('Accept planned visit')
      await command(tech, '/accept', () => tech.getByRole('button', { name: 'Nhận việc', exact: true }).click())
      await command(tech, '/start', () => tech.getByRole('button', { name: "Bắt đầu công việc dịch vụ" }).click())
      await tech.getByLabel("Ghi chú phương án dịch vụ").fill(`Work ${mode}`)
      if (mode === 'replacement') await tech.getByRole('combobox', { name: "Thiết bị thay thế", exact: true }).selectOption(seed.replacementCode)
      await command(tech, '/plans', () => tech.getByRole('button', { name: "Gửi phương án dịch vụ" }).click())
      await open(admin, job.id)
      if (mode === 'paid') {
        await admin.getByRole('button', { name: 'Thêm khoản phí' }).click()
        await admin.getByLabel('Nội dung', { exact: true }).fill('Repair labor')
        await admin.getByLabel('Đơn giá VND').fill('100000')
        await admin.getByLabel('Căn cứ tính phí / bảo hành').fill('Outside warranty')
      }
      await admin.getByLabel("Ghi chú duyệt phương án").fill('Contract and warranty checked')
      await command(admin, '/review', () => admin.getByRole('button', { name: "Duyệt phương án dịch vụ" }).click())
      await open(owner, job.id)
      if (mode === 'paid') {
        const stale = await login(browser, f.OwnerAId)
        try {
          await open(stale, job.id)
          await stale.getByLabel("Ghi chú duyệt chi phí").fill('Decision from an older tab')
          await owner.getByLabel("Ghi chú duyệt chi phí").fill('Accept this version and cost')
          await command(owner, '/owner-decision', () => owner.getByRole('button', { name: "Đồng ý chi phí dịch vụ" }).click())
          await command(stale, '/owner-decision', () => stale.getByRole('button', { name: "Từ chối báo giá" }).click(), 409)
          await expect(stale.getByLabel("Ghi chú duyệt chi phí")).toHaveValue('Decision from an older tab')
          await expect(stale.getByRole('button', { name: "Từ chối báo giá" })).toBeDisabled()
        } finally { await stale.context().close() }
      } else await expect(owner.getByRole('form', { name: "Chủ nông trại duyệt chi phí" })).toHaveCount(0)
      await open(tech, job.id)
      if (mode === 'replacement') {
        await tech.getByLabel('Ghi chú vật tư').fill('Request replacement serial')
        await command(tech, '/supply-requests', () => tech.getByRole('button', { name: 'Yêu cầu vật tư theo phương án' }).click())
        await open(admin, job.id)
        await admin.getByLabel('Ghi chú vật tư').fill('Serial verified for issue')
        await command(admin, '/review', () => admin.getByRole('button', { name: 'Duyệt cấp vật tư', exact: true }).click())
        await open(tech, job.id)
        await tech.getByLabel('Ghi chú vật tư').fill('Received replacement')
        await command(tech, '/receive', () => tech.getByRole('button', { name: 'Xác nhận đã nhận đủ' }).click())
      }
      await evidence(tech, "Thỏa thuận dịch vụ đã ký")
      if (mode === 'replacement') { await evidence(tech, "Ảnh số sê-ri thiết bị cũ"); await evidence(tech, "Ảnh số sê-ri thiết bị mới") }
      await command(tech, '/execute', () => tech.getByRole('button', { name: "Ghi nhận thực hiện phương án" }).click())
      let submitted = await report(tech)
      if (mode === 'free-rework-reject') {
        await open(owner, job.id)
        await owner.getByRole('button', { name: `Xem phiên bản báo cáo ${submitted.revision}` }).click()
        await owner.getByLabel("Ghi chú quyết định").fill('Please clarify test evidence')
        await command(owner, '/request-rework', () => owner.getByRole('button', { name: "Yêu cầu làm lại dịch vụ" }).click())
        await open(tech, job.id)
        submitted = await report(tech)
      }
      await open(owner, job.id)
      await owner.getByRole('button', { name: `Xem phiên bản báo cáo ${submitted.revision}` }).click()
      await owner.getByLabel("Ghi chú quyết định").fill('Operation verified')
      await command(owner, '/confirm-operation', () => owner.getByRole('button', { name: "Xác nhận nghiệm thu" }).click())
      await expect(owner.getByRole('button', { name: "Phê duyệt kết quả dịch vụ" })).toHaveCount(0)
      await open(admin, job.id)
      await admin.getByRole('button', { name: `Xem phiên bản báo cáo ${submitted.revision}` }).click()
      await admin.getByLabel("Ghi chú quyết định").fill('Close after Owner confirmation')
      const closed = await command(admin, '/approve', () => admin.getByRole('button', { name: "Phê duyệt kết quả dịch vụ" }).click())
      expect(closed.status).toBe('CLOSED')
      if (mode === 'replacement') expect(closed.currentDeviceCode).toBe(seed.replacementCode)
    } finally { await Promise.all(pages.map(p => p.context().close())) }
  })
}

test('MF02 return visit is proposed by Technician and reviewed by Admin', async ({ browser }) => {
  const f = seed.fixture
  const admin = await login(browser, f.AdminId)
  const tech = await login(browser, f.TechnicianAId)
  const owner = await login(browser, f.OwnerAId)
  const visit = async page => {
    await page.goto('/app/installation-jobs')
    await page.getByRole('button', { name: `Mở công việc #${f.InstallationJobId}`, exact: true }).click()
  }
  try {
    await visit(admin)
    await admin.getByRole('combobox', { name: 'Device 1 for E2E installation UAV' }).selectOption(`uav:${seed.installationUavId}`)
    await admin.getByLabel("Ghi chú cấp thiết bị").fill('Verify allocated serial')
    await command(admin, '/devices', () => admin.getByRole('button', { name: "Lưu thiết bị được cấp" }).click())
    await visit(tech)
    await command(tech, '/start', () => tech.getByRole('button', { name: "Bắt đầu lắp đặt" }).click())
    await tech.getByLabel("Thiết bị thiếu hoặc hỏng và lý do").fill('Missing connector; bring replacement')
    await tech.getByLabel("Thời gian sớm nhất có thể quay lại (giờ Việt Nam)").fill(vietnamDateTimeInput(new Date(Date.now() + 9 * 86400000).toISOString()))
    await evidence(tech, "Bằng chứng thiết bị thiếu hoặc hỏng")
    await command(tech, '/reschedule-requests', () => tech.getByRole('button', { name: "Gửi yêu cầu quay lại" }).click())
    await expect(tech.getByText("Lịch quay lại đang chờ quản trị viên duyệt. Chưa thể báo hoàn tất trước khi được xử lý.")).toBeVisible()
    await visit(admin)
    await admin.getByRole('button', { name: "Gợi ý lịch quay lại" }).click()
    await admin.getByRole('button', { name: /^Chọn lịch gợi ý 1:/ }).click()
    await admin.getByLabel("Lý do duyệt lịch quay lại").fill('Bring missing connector at approved time')
    await command(admin, '/review', () => admin.getByRole('button', { name: "Duyệt lịch quay lại" }).click())
    await visit(tech)
    await expect(tech.getByRole('heading', { name: "Lịch đã duyệt", exact: true })).toBeVisible()
    await command(tech, '/start', () => tech.getByRole('button', { name: "Bắt đầu lắp đặt" }).click())
    await tech.getByRole('button', { name: "Lập báo cáo lắp đặt" }).click()
    await tech.getByLabel(`Vị trí lắp đặt cho ${seed.installationCode}`).fill('Field station')
    for (const name of ["Phụ kiện", "Kết nối", "Vận hành"]) await tech.getByRole('combobox', { name: `${name} for ${seed.installationCode}` }).selectOption('true')
    await tech.getByLabel(`Bằng chứng kiểm tra cho ${seed.installationCode}`).fill('Verified after connector replacement')
    await tech.getByLabel("Ghi chú lắp đặt và bàn giao").fill('Ready for Owner handover')
    await tech.getByLabel("Số hợp đồng giấy").fill('E2E-MF02-RETURN')
    await evidence(tech, "Hợp đồng đã ký")
    await evidence(tech, "Biên bản bàn giao lắp đặt đã ký")
    const submitted = await command(tech, '/reports', () => tech.getByRole('button', { name: "Gửi báo cáo lắp đặt" }).click(), 201)
    await visit(owner)
    await owner.getByRole('button', { name: `Xem phiên bản báo cáo ${submitted.revision}` }).click()
    await owner.getByLabel("Ghi chú quyết định").fill('Verify installation after return visit')
    await command(owner, '/confirm-handover', () => owner.getByRole('button', { name: "Xác nhận bàn giao" }).click())
    await visit(admin)
    await admin.getByRole('button', { name: `Xem phiên bản báo cáo ${submitted.revision}` }).click()
    await admin.getByLabel("Ghi chú quyết định").fill('Approve installation with preserved history')
    const closed = await command(admin, '/approve', () => admin.getByRole('button', { name: "Phê duyệt lắp đặt" }).click())
    expect(closed.status).toBe('APPROVED')
    expect(closed.id).toBe(f.InstallationJobId)
  } finally { await admin.context().close(); await tech.context().close(); await owner.context().close() }
})
