export type Tenant = { id: string; name: string }
export type Session = {
  id: string
  email: string
  platformRole: string | null
  tenant: Tenant | null
  permissions: string[]
}
export type Member = {
  id: string
  email: string
  displayName: string
  isActive: boolean
  accountActive: boolean
  roleIds: string[]
}
export type Role = {
  id: string; name: string; isAdministrator: boolean; permissions: string[]; unavailablePermissions: string[]
}

export class ApiError extends Error {
  readonly status: number
  readonly title: string
  readonly fields: Record<string, string[]>

  constructor(status: number, title = '', fields: Record<string, string[]> = {}) {
    super(`Request failed (${status}).`)
    this.status = status
    this.title = title
    this.fields = fields
  }
}

export async function api<T>(path: string, method = 'GET', body?: unknown,
  options: { signal?: AbortSignal; key?: string } = {}): Promise<T> {
  const headers = new Headers()
  if (method !== 'GET') {
    const { token } = await api<{ token: string }>('/auth/csrf', 'GET', undefined, { signal: options.signal })
    headers.set('X-CSRF-TOKEN', token)
  }
  if (options.key) headers.set('Idempotency-Key', options.key)
  if (body !== undefined) headers.set('Content-Type', 'application/json')
  const response = await fetch(`/api/v1${path}`, {
    method, headers, cache: 'no-store', credentials: 'same-origin', signal: options.signal,
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  if (!response.ok) {
    const problem = response.status < 500 && response.headers.get('Content-Type')?.includes('json')
      ? await response.json().catch(() => null) : null
    throw new ApiError(response.status, typeof problem?.title === 'string' ? problem.title : '', problem?.errors)
  }
  return response.status === 204 ? undefined as T : await response.json() as T
}
