import react from '@vitejs/plugin-react'
import { defineConfig, type ProxyOptions } from 'vite'

const test = process.env.TMS_POC_TEST_PROXY === '1'
const api = test ? 'http://127.0.0.1:5182' : 'http://127.0.0.1:5180'

function tenantProxy(target: string, namespace: string): ProxyOptions {
  return {
    target,
    changeOrigin: true,
    configure(proxy) {
      proxy.on('proxyReq', (outgoing, incoming) => {
        const cookies = (incoming.headers.cookie ?? '').split(';').map(cookie => cookie.trim())
          .filter(cookie => new RegExp(`^tms-${namespace}-(?:auth(?:C\\d+)?|csrf)=`).test(cookie))
          .map(cookie => cookie.replace(`tms-${namespace}-`, 'tms-poc-'))
        if (cookies.length) outgoing.setHeader('Cookie', cookies.join('; '))
        else outgoing.removeHeader('Cookie')
      })
      proxy.on('proxyRes', response => {
        if (response.headers['set-cookie']) {
          response.headers['set-cookie'] = response.headers['set-cookie']
            .filter(cookie => /^tms-poc-(?:auth(?:C\d+)?|csrf)=/.test(cookie))
            .map(cookie => cookie.replace(/^tms-poc-/, `tms-${namespace}-`))
        }
      })
    },
  }
}
const p4cProxy = tenantProxy('http://127.0.0.1:5481', 'p4c')
const p5bProxy = tenantProxy('http://127.0.0.1:5680', 'p5b')
const p6Proxy = tenantProxy('http://127.0.0.1:5780', 'p6')
const p9Proxy = tenantProxy('http://127.0.0.1:6080', 'p9')

export default defineConfig(({ mode }) => ({
  plugins: [react()],
  server: {
    host: '127.0.0.1',
    port: mode === 'p9' ? 6090 : mode === 'p6' ? 5790 : mode === 'p4c' ? 5490 : mode === 'p5b' ? 5690 : test ? 5174 : 5173,
    strictPort: true,
    proxy: {
      '/api': mode === 'p9' ? p9Proxy : mode === 'p6' ? p6Proxy : mode === 'p4c' ? p4cProxy : mode === 'p5b' ? p5bProxy : api,
      '/health': mode === 'p9' ? p9Proxy : mode === 'p6' ? p6Proxy : mode === 'p4c' ? p4cProxy : mode === 'p5b' ? p5bProxy : api,
    },
  },
  preview: {
    host: '127.0.0.1',
  },
}))
