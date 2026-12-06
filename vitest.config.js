import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [react()],
  test: { include: ['tests/**/*.test.jsx'], environment: 'jsdom', pool: 'vmThreads', maxWorkers: 1 },
})
