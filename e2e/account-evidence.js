import { expect } from '@playwright/test'
import { mkdirSync } from 'node:fs'
import { join } from 'node:path'

export async function captureAccountScreen(page, name, widths = [1440, 768, 390]) {
  const directory = process.env.E2E_ACCOUNT_EVIDENCE_DIR
  if (!directory) return
  const original = page.viewportSize()
  mkdirSync(directory, { recursive: true })
  try {
    for (const width of widths) {
      await page.setViewportSize({ width, height: 900 })
      await page.evaluate(async () => {
        await document.fonts.ready
        window.scrollTo({ top: 0, left: 0, behavior: 'instant' })
      })
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
      const home = page.getByRole('link', { name: 'Quay về trang chủ', exact: true })
      if (await home.isVisible()) {
        const [button, heading] = await Promise.all([
          home.boundingBox(), page.getByRole('main').getByRole('heading', { level: 1 }).boundingBox(),
        ])
        expect(button.y).toBeGreaterThanOrEqual(0)
        expect(button.y + button.height).toBeLessThanOrEqual(heading.y)
      }
      await page.screenshot({ path: join(directory, `${name}-${width}.png`), animations: 'disabled' })
    }
  } finally {
    if (original) await page.setViewportSize(original)
  }
}
