export async function openSidebarPage(page, name) {
  const nav = page.getByRole('navigation', { name: 'Điều hướng chính', exact: true })
  const label = page.getByText(name, { exact: true })
  await nav.locator('a').filter({ has: label }).waitFor({ state: 'attached' })
  const group = nav.locator('details:not([open])').filter({ has: label }).locator('summary')
  if (await group.isVisible()) await group.click()
  await nav.getByRole('link', { name, exact: true }).click()
}

export { openSidebarPage as openCropPage }
