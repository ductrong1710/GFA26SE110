import { test, expect } from '@playwright/test'

test('technician, owner and administrator review the same replacement on their service job', async ({ browser, baseURL }, info) => {
  const stamp = '2026-12-09T01:00:00Z'
  const installedDevice = { kind: 'UAV', sku: 'UAV', serial: 'UAV-A', name: 'Thiết bị bay', farmName: 'Vườn phía Đông', rentalContractId: 11 }
  const job = { id: 7, incidentId: 8, farmId: 3, revision: 1, electronicAcceptance: true, type: 'REPAIR', status: 'IN_PROGRESS',
    technicianId: 5, deviceCode: 'UAV-A', scheduledAt: stamp, installedDevice, history: [], images: [], replacements: [] }
  let plan
  let report
  const contexts = []
  async function open(role, id, width) {
    const context = await browser.newContext({ baseURL, viewport: { width, height: 900 } })
    contexts.push(context)
    const user = { id, fullName: 'Người dùng kiểm thử', roles: [role] }
    await context.addInitScript(user => localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await context.route(url => url.pathname.startsWith('/api/'), async route => {
      const req = route.request()
      const url = new URL(req.url())
      const path = url.pathname
      const body = req.method() === 'POST' ? req.postDataJSON() : {}
      const send = (data, paged = false) => route.fulfill({ json: { success: true, data,
        ...(paged && { pagination: { page: 1, pageSize: 20, totalPages: 1, totalItems: data.length } }) } })
      if (path.endsWith('/me')) return send(user)
      if (path === '/api/service-jobs/7') return send(job)
      if (path.endsWith('/replacement-options')) return send([{ materialSerialId: 42, code: 'UAV-B', name: 'Thiết bị bay' }], true)
      if (path.endsWith('/plans')) {
        if (req.method() === 'POST') {
          expect(body.materialSerialId).toBe(42)
          plan = { id: 91, ...body, status: 'PROPOSED', totalVnd: 0, spareCode: 'UAV-B' }
          job.revision++
        }
        return send(plan ? [plan] : [])
      }
      if (path.endsWith('/review')) { plan.status = 'APPROVED'; job.revision++; return send([plan]) }
      if (path.endsWith('/execute')) {
        if (body.replacementStep === 'remove') {
          Object.assign(plan, { removedAt: stamp, removalNote: body.fieldNote })
          job.currentDeviceCode = null
        }
        if (body.replacementStep === 'install') {
          expect(body).toMatchObject({ hardwareCode: 'UAV-B', latitude: 10.5, longitude: 106 })
          Object.assign(plan, { installedAt: stamp, awaitingAck: true })
          job.currentDeviceCode = 'UAV-B'
        }
        if (body.replacementStep === 'verify') Object.assign(plan, { checkedAt: stamp, fieldVerification: body.fieldNote, status: 'EXECUTED' })
        job.revision++
        return send([plan])
      }
      if (path.endsWith('/reports/12')) return send(report)
      if (path.endsWith('/reports')) {
        if (req.method() === 'POST') {
          expect(body).toMatchObject({ connectivityPassed: true, operationPassed: true, components: 'UAV-B' })
          report = { ...body, id: 12, revision: 1, technicianId: 5, createdAt: stamp,
            serialReplacementJson: JSON.stringify({ oldCode: 'UAV-A', spareCode: plan.spareCode, removedAt: plan.removedAt,
              installedAt: plan.installedAt, checkedAt: plan.checkedAt, verifiedById: 5, fieldVerification: plan.fieldVerification }) }
          job.status = 'REPORT_SUBMITTED'
          job.revision++
          return send(report)
        }
        return send(report ? [report] : [], true)
      }
      if (path.endsWith('/confirm-operation') || path.endsWith('/approve')) {
        expect(body.reportId).toBe(12)
        if (path.endsWith('/approve')) { report.approved = true; plan.status = 'APPLIED'; job.status = 'CLOSED' }
        else { report.confirmedAt = stamp; job.status = 'OWNER_CONFIRMED' }
        job.revision++
        return send(job)
      }
      return send([], url.searchParams.has('page'))
    })
    const tab = await context.newPage()
    tab.setDefaultTimeout(12000)
    await tab.goto('/app/service-jobs/7')
    return tab
  }
  async function capture(tab, label, name) {
    await label.scrollIntoViewIfNeeded()
    await expect(label).toBeInViewport()
    expect(await tab.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await tab.screenshot({ path: info.outputPath(name + '.png') })
  }
  try {
    const tech = await open('Technician', 5, 768)
    await tech.getByLabel('Ghi chú phương án dịch vụ').fill('Thay thiết bị tại vườn.')
    await tech.getByRole('combobox', { name: 'Thiết bị thay thế' }).selectOption('UAV-B')
    await tech.getByRole('button', { name: 'Gửi phương án dịch vụ' }).click()
    await expect(tech.getByText('UAV-B', { exact: true })).toBeVisible()
    const admin = await open('FarmAdministrator', 4, 1440)
    await admin.getByLabel('Ghi chú duyệt phương án').fill('Đã kiểm tra SKU và phiếu xuất.')
    await admin.getByRole('button', { name: 'Duyệt phương án dịch vụ' }).click()
    await expect(admin.getByText('Yêu cầu sửa phương án')).toBeVisible()
    await tech.reload()
    const remove = tech.getByRole('button', { name: 'Xác nhận đã tháo UAV-A' })
    await expect(remove).toBeDisabled()
    await tech.getByLabel('Tình trạng, vị trí và người giữ thiết bị tháo').fill('KTV giữ UAV hỏng tại vườn.')
    await remove.click()
    await expect(tech.getByText('Đã tháo thiết bị cũ, đang chờ lắp thiết bị thay thế.')).toBeVisible()
    const install = tech.getByRole('button', { name: 'Xác nhận đã lắp UAV-B' })
    await expect(install).toBeDisabled()
    await tech.getByLabel('Mã phần cứng đã đăng ký').fill('UAV-B')
    await tech.getByText('Điều chỉnh tọa độ nếu điểm lắp thay đổi').click()
    await tech.getByLabel('Vĩ độ').fill('91')
    await install.click()
    expect(await tech.getByLabel('Vĩ độ').evaluate(el => el.validity.rangeOverflow)).toBe(true)
    await tech.getByLabel('Vĩ độ').fill('10.5')
    await install.click()
    expect(await tech.getByLabel('Kinh độ').evaluate(el => el.validity.valueMissing)).toBe(true)
    await tech.getByLabel('Kinh độ').fill('106')
    await install.click()
    await tech.getByLabel('Biên bản kiểm thực địa MF02/KTV').fill('Đã xác minh serial UAV-B tại vườn.')
    await expect(tech.getByText('Thiết bị hiện tại: UAV-B')).toBeVisible()
    await expect(tech.getByRole('button', { name: 'Xác minh kết quả kiểm' })).toBeDisabled()
    await capture(tech, tech.getByRole('button', { name: 'Kiểm tra lại xác nhận gateway' }), 'waiting-ack-768')
    plan.awaitingAck = false
    await tech.getByRole('button', { name: 'Kiểm tra lại xác nhận gateway' }).click()
    await expect(tech.getByRole('button', { name: 'Xác minh kết quả kiểm' })).toBeEnabled()
    await capture(tech, tech.getByRole('button', { name: 'Xác minh kết quả kiểm' }), 'technician-768')
    await tech.getByRole('button', { name: 'Xác minh kết quả kiểm' }).click()
    const form = tech.getByRole('region', { name: 'Báo cáo dịch vụ của kỹ thuật viên' })
    await form.getByLabel('Nguyên nhân').fill('Thiết bị bay bị lỗi.')
    await form.getByLabel('Công việc đã thực hiện').fill('Thay thiết bị tại vườn.')
    await form.getByLabel('Linh kiện đã sử dụng').fill('UAV-B')
    await form.getByLabel('Kết quả kiểm tra').fill('Đã kiểm thực địa.')
    await form.getByLabel('Ghi chú').fill('KTV đã bàn giao.')
    await form.getByRole('combobox', { name: /^Kết nối/ }).selectOption('true')
    const submitReport = form.getByRole('button', { name: 'Gửi báo cáo dịch vụ' })
    await expect(submitReport).toBeDisabled()
    await form.getByRole('combobox', { name: /^Vận hành/ }).selectOption('true')
    await submitReport.click()
    await expect.poll(() => job.status).toBe('REPORT_SUBMITTED')
    const owner = await open('FarmOwner', 6, 390)
    await owner.getByRole('button', { name: 'Xem phiên bản báo cáo 1' }).click()
    await capture(owner, owner.getByRole('region', { name: 'Thay sê-ri điện tử' }), 'owner-390')
    await owner.getByLabel('Ghi chú quyết định').fill('Đã kiểm tra đúng phiên bản.')
    await owner.getByRole('button', { name: 'Xác nhận nghiệm thu' }).click()
    await expect(owner.getByRole('button', { name: 'Xác nhận nghiệm thu' })).toHaveCount(0)
    await admin.reload()
    await admin.getByRole('button', { name: 'Xem phiên bản báo cáo 1' }).click()
    await admin.getByLabel('Ghi chú quyết định').fill('Đồng ý đưa UAV-B vào vận hành.')
    const approve = admin.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })
    await capture(admin, approve, 'admin-1440')
    await approve.click()
    await expect(admin.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })).toHaveCount(0)
    expect(job.status).toBe('CLOSED')
  } finally { await Promise.all(contexts.map(context => context.close())) }
})
