import assert from 'node:assert/strict'

const origin = 'https://127.0.0.1:5183'
const password = process.env.POC_SEED_PLATFORM_PASSWORD
let stage = 'TLS and antiforgery'

try {
  assert.ok(password)
  const csrf = await fetch(`${origin}/api/v1/auth/csrf`)
  assert.equal(csrf.status, 200)
  const antiforgery = csrf.headers.getSetCookie().find(value => value.startsWith('tms-poc-csrf='))
  assert.match(antiforgery, /;\s*secure\b/i)
  assert.match(antiforgery, /;\s*httponly\b/i)
  assert.match(antiforgery, /;\s*samesite=strict\b/i)

  stage = 'HTTPS authentication cookie'
  const login = await fetch(`${origin}/api/v1/auth/login`, {
    method: 'POST',
    headers: {
      'Cookie': antiforgery.split(';', 1)[0],
      'X-CSRF-TOKEN': (await csrf.json()).token,
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({ email: 'platform@example.test', password }),
  })
  assert.equal(login.status, 204)
  const auth = login.headers.getSetCookie().find(value => value.startsWith('tms-poc-auth='))
  assert.match(auth, /;\s*secure\b/i)
  assert.match(auth, /;\s*httponly\b/i)
  assert.match(auth, /;\s*samesite=lax\b/i)

  stage = 'production diagnostic exclusion'
  const headers = { Cookie: auth.split(';', 1)[0] }
  const current = await fetch(`${origin}/api/v1/auth/me`, { headers })
  assert.equal(current.status, 200)
  assert.equal((await current.json()).platformRole, 'PlatformSuperAdmin')
  assert.equal((await fetch(`${origin}/api/v1/isolation-records`, { headers })).status, 404)

  stage = 'HTTPS session cleanup'
  const token = await fetch(`${origin}/api/v1/auth/csrf`, { headers })
  assert.equal(token.status, 200)
  const nonce = token.headers.getSetCookie().find(value => value.startsWith('tms-poc-csrf=')) ?? antiforgery
  headers.Cookie += `; ${nonce.split(';', 1)[0]}`
  headers['X-CSRF-TOKEN'] = (await token.json()).token
  assert.equal((await fetch(`${origin}/api/v1/auth/logout`, { method: 'POST', headers })).status, 204)
  console.log('PASS: certificate-verified HTTPS, Secure cookie attributes, and diagnostic route exclusion.')
} catch {
  console.error(`HTTPS verification failed at: ${stage}.`)
  process.exitCode = 1
}
