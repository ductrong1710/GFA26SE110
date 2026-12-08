import { expect, test } from '@playwright/test'

test('service job links preserve the list page, incident and maintenance history', async ({ browser, baseURL }, testInfo) => {
  const job = { id: 8, incidentId: 31, farmId: 2, technicianId: 3, deviceCode: 'GW-08', type: 'REPAIR',
    status: 'ASSIGNED', revision: 1, scheduledAt: '2027-01-05T02:00:00Z', history: [], images: [] }
  async function workspace(role) {
    const context = await browser.newContext({ baseURL })
    const user = { id: role === 'Technician' ? 3 : 1, fullName: 'Tài khoản kiểm thử', roles: [role] }
    await context.addInitScript(value => localStorage.setItem('smartfarm.api.session',
      JSON.stringify({ user: value, accessToken: 'fixture', refreshToken: 'fixture' })), user)
    await context.route(url => url.pathname.startsWith('/api/'), async route => {
      const url = new URL(route.request().url())
      const listPage = Number(url.searchParams.get('page') || 1)
      const pagination = { page: listPage, pageSize: 1, totalItems: 2, totalPages: 2 }
      const schedule = { id: 4, revision: 1, policy: 'Bảo dưỡng', intervalDays: 90, enabled: true }
      const responses = {
        '/api/auth/me': user,
        '/api/service-jobs': [listPage === 2 ? job : { ...job, id: 7 }],
        '/api/service-jobs/8': job,
        '/api/device-incidents/31': { id: 31, farmId: 2, serviceJobId: 8, status: 'OPEN', images: [] },
        '/api/maintenance-schedules': [schedule],
        '/api/maintenance-schedules/4': schedule,
        '/api/maintenance-schedules/4/occurrences': [{ id: 5, jobId: 8, deviceCode: 'GW-08' }],
      }
      if (url.pathname === '/api/service-jobs/99') return route.fulfill({ status: 403, json: { success: false, message: 'Bạn không có quyền xem công việc này.' } })
      const pages = {
        '/api/service-jobs': pagination,
        '/api/maintenance-schedules': { ...pagination, totalItems: 1, totalPages: 1 },
        '/api/maintenance-schedules/4/occurrences': pagination,
        '/api/service-jobs/8/reports': { page: 1, pageSize: 20, totalItems: 0, totalPages: 0 },
        '/api/installation-jobs/technicians': { page: 1, pageSize: 100, totalItems: 0, totalPages: 0 },
      }
      return route.fulfill({ json: { success: true, data: responses[url.pathname] ?? [], pagination: pages[url.pathname] } })
    })
    return context
  }
  const technician = await workspace('Technician')
  const admin = await workspace('FarmAdministrator')
  try {
    const page = await technician.newPage()
    const start = page.getByRole('button', { name: 'Bắt đầu công việc dịch vụ' })
    await page.goto('/app/dashboard')
    await page.getByRole('link', { name: 'Công việc dịch vụ', exact: true }).click()
    await page.getByRole('button', { name: 'Trang tiếp theo' }).click()
    await page.getByRole('link', { name: 'Mở công việc dịch vụ #8' }).click()
    await expect(page).toHaveURL(/\/app\/service-jobs\/8\?page=2$/)
    await page.reload()
    await expect(start).toBeVisible()
    for (const width of [1440, 768, 390]) {
      await page.setViewportSize({ width, height: 900 })
      await expect(page.getByRole('link', { name: 'Danh sách công việc dịch vụ' })).toBeVisible()
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      await page.screenshot({ path: testInfo.outputPath('service-job-' + width + '.png'), animations: 'disabled' })
    }
    await page.goBack()
    await expect(page.getByRole('link', { name: 'Mở công việc dịch vụ #8' })).toBeVisible()
    await page.goto('/app/service-jobs/99')
    await expect(page.getByRole('alert').filter({ hasText: 'Bạn không có quyền' }).first()).toBeVisible()
    await expect(start).toHaveCount(0)

    const source = await admin.newPage()
    for (const [url, link, parent] of [
      ['/app/device-incidents/31?page=2', 'Xem công việc dịch vụ #8', 'Sự cố #31'],
      ['/app/maintenance-schedules?scheduleId=4&historyPage=2', '8', 'Lịch bảo trì #4'],
    ]) {
      await source.goto(url)
      await source.getByRole('link', { name: link, exact: true }).click()
      await source.reload()
      const back = source.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: parent })
      await expect(back).toHaveAttribute('href', url)
      await back.click()
      await expect(source.getByRole('link', { name: link, exact: true })).toBeVisible()
    }
  } finally {
    await Promise.all([technician.close(), admin.close()])
  }
})
