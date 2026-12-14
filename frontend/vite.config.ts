import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

const test = process.env.TMS_POC_TEST_PROXY === '1'
const api = test ? 'http://127.0.0.1:5182' : 'http://127.0.0.1:5180'

export default defineConfig({
  plugins: [react()],
  server: {
    host: '127.0.0.1',
    port: test ? 5174 : 5173,
    strictPort: true,
    proxy: {
      '/api': api,
      '/health': api,
    },
  },
  preview: {
    host: '127.0.0.1',
  },
})
