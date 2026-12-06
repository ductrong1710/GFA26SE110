import { build, preview } from 'vite'
import { assertIsolatedApi } from './test-isolation.js'

await assertIsolatedApi()
const outDir = '.local/browser-dist-' + process.env.SMARTFARM_TEST_RUN_ID
const port = process.env.E2E_PAID_FIXTURE === '1' ? 5192 : 5179

await build({ build: { outDir } })
const server = await preview({
  build: { outDir },
  preview: { host: '127.0.0.1', port, strictPort: true },
})
server.printUrls()
