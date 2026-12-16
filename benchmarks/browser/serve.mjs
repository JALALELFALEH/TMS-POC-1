import { createServer, request } from 'node:http'
import { readFile } from 'node:fs/promises'
import { resolve } from 'node:path'

// Local benchmark only. Serve actual production assets through one origin.
const root = resolve(process.argv[2] ?? 'frontend/dist')
const types = { '.html': 'text/html', '.js': 'application/javascript', '.css': 'text/css' }
createServer(async (req, res) => {
  try {
    const path = new URL(req.url, 'http://127.0.0.1:5990').pathname
    if (/^\/(?:api|health)\//.test(path)) {
      const headers = { ...req.headers, host: '127.0.0.1:5980' }
      const cookie = (req.headers.cookie ?? '').split(';').map(part => part.trim())
        .filter(part => /^tms-p8-(?:auth(?:C\d+)?|csrf)=/.test(part))
        .map(part => part.replace('tms-p8-', 'tms-poc-')).join('; ')
      delete headers.cookie
      if (cookie) headers.cookie = cookie
      const forward = request({ host: '127.0.0.1', port: 5980, path: req.url, method: req.method, headers }, upstream => {
        const response = { ...upstream.headers }
        if (response['set-cookie']) response['set-cookie'] = response['set-cookie']
          .filter(part => /^tms-poc-(?:auth(?:C\d+)?|csrf)=/.test(part))
          .map(part => part.replace(/^tms-poc-/, 'tms-p8-'))
        res.writeHead(upstream.statusCode, response)
        upstream.pipe(res)
      })
      forward.on('error', () => res.writeHead(502).end())
      req.pipe(forward)
      return
    }
    if (!['GET','HEAD'].includes(req.method)) return res.writeHead(405).end()
    if (path !== '/' && !/^\/assets\/[\w.-]+\.(?:js|css)$/.test(path)) return res.writeHead(404).end()
    const file = path === '/' ? 'index.html' : path.slice(1)
    const body = await readFile(resolve(root, file))
    res.writeHead(200, { 'Content-Type': types[file.slice(file.lastIndexOf('.'))], 'Content-Length': body.length,
      'Cache-Control': file === 'index.html' ? 'no-store' : 'public, max-age=31536000, immutable' })
    res.end(req.method === 'HEAD' ? undefined : body)
  } catch {
    res.writeHead(404).end()
  }
}).listen(5990, '127.0.0.1')
