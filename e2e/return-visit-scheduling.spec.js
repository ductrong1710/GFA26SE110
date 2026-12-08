import { expect, test } from '@playwright/test'
import { verifyReturnVisitSchedule } from './installation-return-visit.js'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'

test('reschedules the approved report and confirms its return trip in the browser', async ({ page, request, baseURL }, testInfo) => {
  const api = process.env.E2E_API_URL
  const jobId = process.env.MF03_RETURN_JOB
  test.skip(!jobId, 'Requires the isolated return visit fixture.')
  await assertIsolatedApi(api)
  expect(process.env.E2E_TEST_DATABASE).toMatch(/^farm_auth_tests_[a-f0-9]{16}$/)
  expect((await request.get(baseURL + '/api/auth/me')).headers()['x-smartfarm-test-run']).toBe(process.env.SMARTFARM_TEST_RUN_ID)
  await restrictBrowserApi(page.context(), baseURL, api)
  async function login(email, password) {
    const response = await request.post(api + '/api/auth/login', { data: { email, password } })
    expect(response.ok()).toBe(true)
    return (await response.json()).data
  }
  const adminAccount = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  const technician = await login(process.env.MF03_RETURN_TECHNICIAN, 'Test-password-123!')
  await page.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), adminAccount)
  await verifyReturnVisitSchedule({ api, request, admin: page, adminAccount, technician,
    field: '/installation-jobs/' + jobId + '/field-work', testInfo })
})
