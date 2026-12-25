export async function openCropPage(page, name) {
  const nav = page.getByRole('navigation', { name: 'Điều hướng chính', exact: true })
  await nav.waitFor()
  const group = nav.locator('details:not([open]) > summary').getByText('Cây trồng', { exact: true })
  if (await group.isVisible()) await group.click()
  await nav.getByRole('link', { name, exact: true }).click()
}
