import { expect, test } from '@playwright/test'

test('office form layout and skip link remain usable after saving', async ({ page }) => {
  const rows = []
  const url = 'https://maps.app.goo.gl/TestPin'
  await page.addInitScript(() => {
    const user = { id: 1, fullName: 'Quản trị viên', email: 'admin@example.test', roles: ['FarmAdministrator'] }
    localStorage.setItem('smartfarm.api.session', JSON.stringify({ user, accessToken: 'test-access', refreshToken: 'test-refresh' }))
  })
  await page.route(/^https?:\/\/[^/]+\/api\//, async route => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    let data = []
    if (path === '/api/auth/me') data = { id: 1, fullName: 'Quản trị viên', email: 'admin@example.test', roles: ['FarmAdministrator'] }
    if (['/api/farms', '/api/notifications'].includes(path))
      return route.fulfill({ json: { success: true, data: [], pagination: { totalPages: 1, totalItems: 0 } } })
    if (path === '/api/site-visit-offices') {
      if (request.method() === 'POST') {
        const body = request.postDataJSON()
        data = { code: 'office-1', id: 1, label: body.name, mapsUrl: body.mapsUrl }
        rows.push(data)
      } else data = rows
    }
    await route.fulfill({ json: { success: true, data } })
  })
  await page.setViewportSize({ width: 1280, height: 850 })
  await page.goto('/app/site-visit-offices')
  const form = page.getByRole('region', { name: 'Quản lý trụ sở' })
  await expect(form).toBeVisible()
  const skip = page.getByRole('link', { name: 'Skip to content' })
  await expect(skip).not.toBeInViewport()
  await page.keyboard.press('Tab')
  await expect(skip).toBeFocused()
  await expect(skip).toBeInViewport()

  const linkInput = form.getByRole('textbox', { name: /Link Google Maps/ })
  const paste = form.getByRole('button', { name: 'Dán link' })
  for (const width of [1280, 768, 390]) {
    await page.setViewportSize({ width, height: 850 })
    const inputBox = await linkInput.boundingBox()
    const pasteBox = await paste.boundingBox()
    expect(Math.abs(inputBox.y - pasteBox.y)).toBeLessThan(2)
    expect(inputBox.height).toBe(pasteBox.height)
    expect(pasteBox.x + pasteBox.width).toBeLessThanOrEqual(width)
  }
  await page.setViewportSize({ width: 1280, height: 850 })
  await form.getByRole('textbox', { name: /Tên trụ sở/ }).fill('Nhà văn hóa')
  await linkInput.fill(url)
  await form.getByRole('button', { name: 'Thêm trụ sở' }).click()
  await expect(page.getByText('Thêm trụ sở thành công')).toBeVisible()
  await expect(linkInput).toHaveValue('')
  await expect(skip).not.toBeInViewport()
  await expect(page.getByRole('cell', { name: 'Nhà văn hóa' })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('cell', { name: 'Nhà văn hóa' })).toBeVisible()
})
