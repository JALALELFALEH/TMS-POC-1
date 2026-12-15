import react from '@vitejs/plugin-react'
import { defineConfig, type ProxyOptions } from 'vite'

const test = process.env.TMS_POC_TEST_PROXY === '1'
const api = test ? 'http://127.0.0.1:5182' : 'http://127.0.0.1:5180'

const p4cProxy: ProxyOptions = {
  target: 'http://127.0.0.1:5481',
  changeOrigin: true,
  configure(proxy) {
    proxy.on('proxyReq', (outgoing, incoming) => {
      const cookies = (incoming.headers.cookie ?? '').split(';').map(cookie => cookie.trim())
        .filter(cookie => /^tms-p4c-(?:auth(?:C\d+)?|csrf)=/.test(cookie))
        .map(cookie => cookie.replace(/^tms-p4c-/, 'tms-poc-'))
      if (cookies.length) outgoing.setHeader('Cookie', cookies.join('; '))
      else outgoing.removeHeader('Cookie')
    })
    proxy.on('proxyRes', response => {
      if (response.headers['set-cookie']) {
        response.headers['set-cookie'] = response.headers['set-cookie']
          .filter(cookie => /^tms-poc-(?:auth(?:C\d+)?|csrf)=/.test(cookie))
          .map(cookie => cookie.replace(/^tms-poc-/, 'tms-p4c-'))
      }
    })
  },
}

export default defineConfig(({ mode }) => ({
  plugins: [react()],
  server: {
    host: '127.0.0.1',
    port: mode === 'p4c' ? 5490 : test ? 5174 : 5173,
    strictPort: true,
    proxy: {
      '/api': mode === 'p4c' ? p4cProxy : api,
      '/health': mode === 'p4c' ? p4cProxy : api,
    },
  },
  preview: {
    host: '127.0.0.1',
  },
}))
