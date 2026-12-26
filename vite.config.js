import react from '@vitejs/plugin-react'
import basicSsl from '@vitejs/plugin-basic-ssl'
import tailwindcss from '@tailwindcss/vite'
import { defineConfig, loadEnv } from 'vite'

// https://vite.dev/config/
export default defineConfig(({ command, mode }) => {
  const testing = process.env.SMARTFARM_AUTOMATED_TEST === '1'
  if (mode === 'installation-sandbox' && (!testing || command !== 'build' ||
      process.env.SMARTFARM_DISPOSABLE_POSTGRES_RUN !== '1' || process.env.E2E_API_URL !== 'http://127.0.0.1:5191')) {
    throw new Error('Use Test-Postgres.ps1 -InstallationSandbox.')
  }
  const env = testing ? {} : loadEnv(mode, process.cwd(), '')
  const apiTarget = testing ? process.env.E2E_API_URL : env.VITE_API_PROXY_TARGET || 'https://localhost:7043'
  if (testing && (!['http://127.0.0.1:5189', 'http://127.0.0.1:5191'].includes(apiTarget) ||
      process.env.VITE_API_BASE_URL || process.env.VITE_API_PROXY_TARGET !== apiTarget)) {
    throw new Error('Vite tests require the disposable loopback API.')
  }

  return {
    ...(testing && { envDir: false }),
    plugins: [
      react(),
      tailwindcss(),
      command === 'serve' && (mode === 'local-https' || process.env.VITE_LOCAL_HTTPS === 'true') && basicSsl(),
    ],
    ...(command === 'serve' && {
      server: {
        port: 5173,
        strictPort: true,
        proxy: {
          '/api': {
            target: apiTarget,
            changeOrigin: true,
            // ASP.NET Core's local development certificate is not trusted by Node by default.
            secure: false,
          },
        },
      },
    }),
  }
})
