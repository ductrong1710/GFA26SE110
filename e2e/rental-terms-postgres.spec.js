import { createReadStream } from 'node:fs'
import { test, expect } from '@playwright/test'
import { assertIsolatedApi } from './test-isolation.js'
import { edit } from './rental-template.js'

test('Admin downloads a Word template and reviews version history on PostgreSQL', async ({ page, request }, info) => {
  const origin = process.env.E2E_API_URL
  await assertIsolatedApi(origin)
  const login = await request.post(origin + '/api/auth/login', { data: {
    email: process.env.SEED_ADMIN_EMAIL, password: process.env.SEED_ADMIN_PASSWORD,
  } })
  expect(login.ok()).toBe(true)
  const session = (await login.json()).data
  await page.addInitScript(credentials => localStorage.setItem('smartfarm.api.session', JSON.stringify(credentials)), session)
  await page.setViewportSize({ width: 1440, height: 960 })
  await page.goto('/app/system/company')
  await expect(page).toHaveURL(/system\/contract-terms$/)
  await expect(page.getByText('Chưa có mẫu hợp đồng')).toBeVisible()
  const file = info.outputPath('template.docx')
  async function download() {
    const pending = page.waitForEvent('download')
    await page.getByRole('button', { name: 'Tải mẫu Word' }).click()
    const doc = await pending
    expect(doc.suggestedFilename()).toBe('Mau_hop_dong_SmartFarm.docx')
    await doc.saveAs(file)
  }
  await download()
  await page.screenshot({ animations: 'disabled', path: info.outputPath('empty.png') })
  edit(file, { sf_company: 'Nông nghiệp Ánh Dương', sf_address: 'Cần Thơ', sf_tax_id: '1234567890',
    sf_representative: 'Nguyễn An · Giám đốc', sf_contact: 'admin@example.test' })
  const picker = page.locator('input[accept=".docx"]')
  const publish = page.getByRole('button', { name: 'Xác nhận phát hành' })
  const dialog = page.getByRole('dialog')
  await picker.setInputFiles(file)
  await expect(dialog.getByText('Nông nghiệp Ánh Dương')).toBeVisible()
  await expect(publish).toBeEnabled()
  await publish.click()
  await expect(page.getByText('Đã phát hành phiên bản #1.')).toBeVisible()
  await page.reload()
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 940 })
    await expect(page.getByText('Nông nghiệp Ánh Dương')).toBeVisible()
    await expect(page.locator('.rental-terms-section')).toHaveCount(19)
    await page.locator('main').evaluate(main => main.scrollTop = 0)
    await page.screenshot({ animations: 'disabled', path: info.outputPath('current-' + width + '.png') })
    await page.getByRole('button', { name: 'Xem bản #1' }).click()
    const drawer = page.getByRole('dialog')
    await expect(drawer.getByText('Nông nghiệp Ánh Dương')).toBeVisible()
    await drawer.getByRole('button', { name: 'Xem toàn bộ nội dung' }).click()
    await expect(drawer.locator('.rental-terms-document-clause')).toHaveCount(19)
    await page.screenshot({ animations: 'disabled', path: info.outputPath('history-' + width + '.png') })
    await page.keyboard.press('Escape')
    await expect(drawer).not.toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  }
  await download()
  await picker.setInputFiles(file)
  await expect(dialog.getByText('Không có thay đổi so với mẫu hiện hành.')).toBeVisible()
  await expect(publish).toBeDisabled()
  await picker.setInputFiles({ name: 'broken.docx', mimeType: 'application/octet-stream', buffer: Buffer.from('not a zip') })
  await expect(dialog.getByText(/Không đọc được tệp Word/)).toBeVisible()
  await expect(publish).toBeDisabled()
  await page.screenshot({ animations: 'disabled', path: info.outputPath('invalid.png') })
  edit(file, { sf_deposit_rate: '40%', sf_company: 'Hợp tác xã Bình Minh' })
  await picker.setInputFiles(file)
  await expect(dialog.getByText('Hợp tác xã Bình Minh', { exact: false }).first()).toBeVisible()
  await expect(publish).toBeDisabled()
  await dialog.getByRole('textbox').fill('Cập nhật tỷ lệ theo mẫu đã duyệt')
  await expect(publish).toBeEnabled()
  for (const width of [390, 768, 1440]) {
    await page.setViewportSize({ width, height: 940 })
    await expect(dialog.getByText(/30% → 40%/)).toBeVisible()
    await page.screenshot({ animations: 'disabled', path: info.outputPath('preview-' + width + '.png') })
  }
  await publish.click()
  await expect(page.getByText('Đã phát hành phiên bản #2.')).toBeVisible()
  await page.reload()
  await expect(page.locator('.sf-rate')).toContainText('40%')
  await expect(page.locator('.sf-company')).toContainText('Hợp tác xã Bình Minh')
  await page.getByRole('button', { name: 'Xem bản #1' }).click()
  await expect(dialog.locator('.sf-rate')).toContainText('30%')
  await expect(dialog.locator('.sf-company')).toContainText('Nông nghiệp Ánh Dương')
  await page.keyboard.press('Escape')
  await expect(dialog).not.toBeVisible()
  await download()
  edit(file, { sf_company: 'Hợp tác xã Bình Minh mới' })
  const pending = page.waitForResponse(r => r.url().endsWith('/terms/import/preview'))
  await picker.setInputFiles(file)
  const preview = (await (await pending).json()).data
  await expect(publish).toBeEnabled()
  await expect(dialog.getByRole('textbox')).toHaveCount(0)
  // A competing session publishes the same change after this browser preview.
  const other = await request.post(origin + '/api/electronic-rentals/terms/import/publish', {
    headers: { Authorization: 'Bearer ' + session.accessToken },
    multipart: { file: createReadStream(file), sourceSha256: preview.sourceSha256,
      expectedTermsVersionId: String(preview.currentTermsVersionId),
      expectedDepositPolicyVersionId: String(preview.currentDepositPolicyVersionId) },
  })
  expect(other.ok()).toBe(true)
  await publish.click()
  await expect(dialog.getByText(/đã thay đổi.*xem trước lại/i)).toBeVisible()
  await expect(publish).toBeDisabled()
  await dialog.getByRole('button', { name: 'Xem trước lại' }).click()
  await expect(dialog.getByText('Không có thay đổi so với mẫu hiện hành.')).toBeVisible()
  await expect(publish).toBeDisabled()
  await page.goto('/app/service-pricing')
  await expect(page.getByRole('tab', { name: 'Biểu phí kỹ thuật' })).toBeVisible()
  await expect(page.getByRole('tab', { name: /Đặt cọc/ })).toHaveCount(0)
  await page.goto('/app/rental-contracts')
  await expect(page.getByText('Hợp đồng điện tử', { exact: true }).first()).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cấu hình điều khoản' })).toHaveCount(0)
})
