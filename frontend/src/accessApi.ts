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

  constructor(status: number) {
    super(`Request failed (${status}).`)
    this.status = status
  }
}

export async function api<T>(path: string, method = 'GET', body?: unknown): Promise<T> {
  const headers = new Headers()
  if (method !== 'GET') {
    const { token } = await api<{ token: string }>('/auth/csrf')
    headers.set('X-CSRF-TOKEN', token)
  }
  if (body !== undefined) headers.set('Content-Type', 'application/json')
  const response = await fetch(`/api/v1${path}`, {
    method, headers, cache: 'no-store', credentials: 'same-origin',
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  if (!response.ok) throw new ApiError(response.status)
  return response.status === 204 ? undefined as T : await response.json() as T
}
