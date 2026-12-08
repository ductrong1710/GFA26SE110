import { build, preview } from 'vite'
import { resolve } from 'node:path'
import { assertIsolatedApi } from './test-isolation.js'

await assertIsolatedApi()
const stage = process.env.E2E_UPGRADE_STAGE
const legacy = ['baseline', 'old-client', 'rollback'].includes(stage)
const root = legacy ? resolve(process.env.E2E_UPGRADE_BASELINE, 'frontend') : process.cwd()
const outDir = resolve('.local/browser-dist-' + process.env.SMARTFARM_TEST_RUN_ID + (legacy ? '-legacy' : ''))
const port = process.env.E2E_PAID_FIXTURE === '1' ? 5192 : 5179

if (!legacy || stage === 'baseline') await build({ root, build: { outDir } })
const server = await preview({
  root,
  build: { outDir },
  preview: { host: '127.0.0.1', port, strictPort: true },
})
server.printUrls()
