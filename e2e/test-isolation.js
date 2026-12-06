export async function assertIsolatedApi(origin = process.env.E2E_API_URL) {
  const { SMARTFARM_AUTOMATED_TEST: testing, SMARTFARM_TEST_RUN_ID: runId, E2E_PAID_FIXTURE: paid } = process.env
  const expected = paid === '1' ? 'http://127.0.0.1:5191' : 'http://127.0.0.1:5189'
  if (testing !== '1' || !/^[a-f0-9]{32}$/.test(runId ?? '') || origin !== expected ||
      process.env.E2E_API_URL !== expected || process.env.VITE_API_BASE_URL ||
      process.env.VITE_API_PROXY_TARGET !== expected) {
    throw new Error('Use the disposable browser harness.')
  }
  const response = await fetch(expected, { redirect: 'manual', signal: AbortSignal.timeout(5000) })
  if (response.headers.get('X-SmartFarm-Test-Run') !== runId) {
    throw new Error('The API does not belong to this isolated test run.')
  }
}

export async function restrictBrowserApi(context, frontend, backend) {
  await context.route(url => (url.pathname === '/api' || url.pathname.startsWith('/api/')) &&
    url.origin !== frontend && url.origin !== backend, route => route.abort('blockedbyclient'))
}

export default async function setup() {
  await assertIsolatedApi()
}
