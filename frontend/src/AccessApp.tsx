import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import StatusPage from './StatusPage'
import { api, ApiError, type Member, type Role, type Session, type Tenant } from './accessApi'
import { PlatformPage, TenantFeatures } from './CommercialPages'
import { BusinessArea } from './business/BusinessArea'
import { withTenantLock } from './business/contracts'
import './commercial.css'

const p4c = ['p4c', 'p5b'].includes(import.meta.env.MODE) || import.meta.env.PROD

export function AccessApp() {
  const [route, setRoute] = useState(window.location.hash)
  const [session, setSession] = useState<Session | null>(null)
  const [tenants, setTenants] = useState<Tenant[]>([])
  const [initial, setInitial] = useState(true)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [switching, setSwitching] = useState(false)
  const generation = useRef(0)

  const refresh = useCallback(async () => {
    const request = ++generation.current
    try {
      const current = await api<Session>('/auth/me')
      const available = await api<Tenant[]>('/auth/tenants')
      if (request === generation.current) {
        setSession(current)
        setTenants(available)
      }
    } catch (error) {
      if (request !== generation.current) return
      setSession(null)
      setTenants([])
      if (!(error instanceof ApiError && error.status === 401)) setMessage('Cannot reach the account service.')
    } finally {
      if (request === generation.current) setInitial(false)
    }
  }, [])

  useEffect(() => {
    const onRoute = () => { setRoute(window.location.hash); setMessage('') }
    window.addEventListener('hashchange', onRoute)
    queueMicrotask(() => { void refresh() })
    return () => window.removeEventListener('hashchange', onRoute)
  }, [refresh])

  const failure = useCallback((error: unknown) => {
    if (error instanceof ApiError && error.status === 401) {
      generation.current++
      setSession(null)
      setTenants([])
      window.location.hash = '#/login'
    } else if (error instanceof ApiError && error.status === 403) {
      void refresh()
      window.location.hash = '#/unauthorized'
    } else if (error instanceof ApiError && error.status === 409) {
      setMessage('This change conflicts with an existing account, role, or administrator requirement.')
    } else {
      setMessage('The request could not be completed. Check your input and try again.')
    }
  }, [refresh])

  async function login(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    setBusy(true)
    setMessage('')
    try {
      await api('/auth/login', 'POST', { email: data.get('email'), password: data.get('password') })
      form.reset()
      await refresh()
      window.location.hash = '#/dashboard'
    } catch (error) {
      form.querySelector<HTMLInputElement>('input[type=password]')?.select()
      setMessage(error instanceof ApiError && error.status === 429
        ? 'Too many attempts. Try again later.' : 'Unable to sign in with those credentials.')
    } finally {
      setBusy(false)
    }
  }

  async function selectTenant(tenantId: string) {
    setBusy(true)
    setSwitching(true)
    generation.current++
    setMessage('')
    try {
      if (p4c) await withTenantLock(() => api('/auth/select-tenant', 'POST', { tenantId }))
      else await api('/auth/select-tenant', 'POST', { tenantId })
      await refresh()
    } catch (error) {
      failure(error)
    } finally {
      setSwitching(false)
      setBusy(false)
    }
  }

  async function logout() {
    setBusy(true)
    try {
      await api('/auth/logout', 'POST')
      generation.current++
      setSession(null)
      setTenants([])
      window.location.hash = '#/login'
    } catch (error) {
      failure(error)
    } finally {
      setBusy(false)
    }
  }

  const canAdmin = session?.permissions.some(code => code.startsWith('users.') || code.startsWith('roles.')) ?? false
  const business = p4c && /^#\/(?:clients|invoices|payments)(?:[/?]|$)/.test(route)
  const has = (code: string) => session?.permissions.includes(code)
  return <>
    <nav className={`access-nav${p4c ? ' biz-nav' : ''}`} aria-label="Application">
      {p4c && <strong className="biz-brand">TMS<span>·</span>PRO</strong>}
      <a href="#/status">{p4c ? 'État du système' : 'System status'}</a>
      {session ? <>
        <a href="#/dashboard">{p4c ? 'Tableau de bord' : 'Dashboard'}</a>
        {p4c && session.tenant && (has('clients.read') || has('clients.create')) &&
          <a href={has('clients.read') ? '#/clients' : '#/clients/new'} aria-current={route.startsWith('#/clients') ? 'page' : undefined}>Clients</a>}
        {p4c && session.tenant && (has('invoices.read') || has('invoices.create')) &&
          <a href={has('invoices.read') ? '#/invoices' : '#/invoices/new'} aria-current={route.startsWith('#/invoices') ? 'page' : undefined}>Factures</a>}
        {p4c && session.tenant && has('payments.read') &&
          <a href="#/payments" aria-current={route.startsWith('#/payments') ? 'page' : undefined}>Règlements</a>}
        {canAdmin && <a href="#/admin">{p4c ? 'Administration de l’entreprise' : 'Tenant administration'}</a>}
        {session.platformRole === 'PlatformSuperAdmin' && <a href="#/platform">{p4c ? 'Administration plateforme' : 'Platform administration'}</a>}
        <button type="button" disabled={busy} onClick={() => { void logout() }}>{p4c ? 'Déconnexion' : 'Sign out'}</button>
      </> : <a href="#/login">{p4c ? 'Connexion' : 'Sign in'}</a>}
    </nav>
    {(!route || route === '#/status') ? <StatusPage /> :
      <main className={`access-page${p4c ? ' biz-shell' : ''}`}>
        {initial ? <p role="status">{p4c ? 'Vérification de la session…' : 'Checking session…'}</p> :
          !session ? <section>
            <h1>{p4c ? 'Connexion' : 'Sign in'}</h1>
            {route !== '#/login' && <p>{p4c ? 'Connectez-vous pour continuer.' : 'Sign in to continue.'}</p>}
            <form onSubmit={event => { void login(event) }}>
              <label>Email <input name="email" type="email" autoComplete="username" required maxLength={256} /></label>
              <label>{p4c ? 'Mot de passe' : 'Password'} <input name="password" type="password" autoComplete="current-password" required maxLength={256} /></label>
              <button disabled={busy}>{p4c ? busy ? 'Connexion…' : 'Se connecter' : busy ? 'Signing in…' : 'Sign in'}</button>
            </form>
          </section> : <>
            <header className="session-summary">
              <p>{p4c ? 'Compte : ' : 'Signed in as '}<strong>{session.email}</strong></p>
              <p>{p4c ? 'Entreprise : ' : 'Current enterprise: '}<strong>{session.tenant?.name ?? (p4c ? 'Aucune sélection' : 'None selected')}</strong></p>
              {(tenants.length > 1 || (tenants.length === 1 && !session.tenant)) && <div>
                <label htmlFor="active-enterprise">{p4c ? 'Entreprise active' : 'Enterprise'}</label>
                <select id="active-enterprise" disabled={busy} value={session.tenant?.id ?? ''}
                  onChange={event => { void selectTenant(event.target.value) }}>
                  <option value="" disabled>{p4c ? 'Sélectionner une entreprise' : 'Select an enterprise'}</option>
                  {tenants.map(tenant => <option key={tenant.id} value={tenant.id}>{tenant.name}</option>)}
                </select>
              </div>}
            </header>
            {business ? switching ? <p role="status">Changement d’entreprise…</p> :
              <BusinessArea key={`${session.id}:${session.tenant?.id}:${route}`} session={session} route={route} refresh={refresh} onExpired={failure} /> :
             route === '#/unauthorized' || (route === '#/admin' && !canAdmin) ||
             (route.startsWith('#/platform') && session.platformRole !== 'PlatformSuperAdmin')
              ? <section><h1>Access denied</h1><p>You do not have permission to view this page.</p><a href="#/dashboard">Return to dashboard</a></section>
              : route.startsWith('#/platform')
                ? <PlatformPage key={route} route={route} onFailure={failure} />
              : route === '#/admin'
                ? <AdminPanel key={`${session.tenant?.id}:${session.permissions.join(',')}`} session={session} onFailure={failure} />
                 : <section><h1>{p4c ? 'Tableau de bord' : 'Dashboard'}</h1><p>{p4c ? session.tenant ? 'Votre session entreprise est active.' : 'Aucune entreprise active.' : session.tenant ? 'Your enterprise session is active.' : 'No active enterprise session.'}</p>
                    {session.tenant && <TenantFeatures key={session.tenant.id} onFailure={failure} />}
                  </section>}
          </>}
        {message && <p role="alert">{message}</p>}
      </main>}
  </>
}

function AdminPanel({ session, onFailure }: { session: Session; onFailure: (error: unknown) => void }) {
  const [members, setMembers] = useState<Member[]>([])
  const [roles, setRoles] = useState<Role[]>([])
  const [permissions, setPermissions] = useState<string[]>([])
  const [saving, setSaving] = useState(false)
  const [loading, setLoading] = useState(true)
  const readUsers = session.permissions.includes('users.read')
  const readRoles = session.permissions.includes('roles.read')
  const load = useCallback(async () => {
    const [users, roleList, codes] = await Promise.all([
      readUsers ? api<Member[]>('/users') : [],
      readRoles ? api<Role[]>('/roles') : [],
      readRoles ? api<string[]>('/permissions') : [],
    ])
    setMembers(users)
    setRoles(roleList)
    setPermissions(codes)
    setLoading(false)
  }, [readUsers, readRoles])

  useEffect(() => {
    if (session.tenant) queueMicrotask(() => { void load().catch(onFailure) })
  }, [load, onFailure, session.tenant])

  async function mutate(path: string, method: string, body?: unknown, form?: HTMLFormElement) {
    setSaving(true)
    try {
      await api(path, method, body)
      form?.reset()
      await load()
    } catch (error) {
      onFailure(error)
    } finally {
      setSaving(false)
    }
  }

  if (!session.tenant) return <section><h1>Tenant administration</h1><p>Select an enterprise first.</p></section>
  return <section>
    <h1>Tenant administration</h1>
    {loading && <p role="status">Loading tenant settings…</p>}
    {readUsers && <section>
      <h2>Users</h2>
      <ul>{members.map(member => <li key={member.id}>
        <strong>{member.displayName}</strong> · {member.email} · {member.isActive && member.accountActive ? 'Active' : 'Disabled'}
        {member.isActive && session.permissions.includes('users.disable') &&
          <button disabled={saving} type="button"
            onClick={() => { void mutate(`/users/${member.id}/disable`, 'POST') }}>Disable membership</button>}
        {member.id !== session.id && member.isActive && readRoles && session.permissions.includes('roles.assign') &&
          <form key={member.roleIds.join(',')} aria-label={`Roles for ${member.displayName}`} onSubmit={event => {
            event.preventDefault()
            void mutate(`/users/${member.id}/roles`, 'PUT', { roleIds: new FormData(event.currentTarget).getAll('role') })
          }}>
            <label>Assigned roles<select multiple name="role" defaultValue={member.roleIds}>
              {roles.map(role => <option key={role.id} value={role.id}
                disabled={role.unavailablePermissions.length > 0 && !member.roleIds.includes(role.id)}>{role.name}</option>)}
            </select></label>
            <button disabled={saving}>Save roles</button>
          </form>}
      </li>)}</ul>
    </section>}
    {session.permissions.includes('users.create') && <section>
      <h2>Create user</h2>
      <form onSubmit={event => {
        event.preventDefault()
        const data = new FormData(event.currentTarget)
        void mutate('/users', 'POST', Object.fromEntries(data), event.currentTarget)
      }}>
        <label>Display name<input name="displayName" required maxLength={120} /></label>
        <label>Email<input name="email" type="email" required maxLength={256} /></label>
        <label>Initial password<input name="password" type="password" autoComplete="new-password" required minLength={12} maxLength={256} /></label>
        <button disabled={saving}>Create user</button>
      </form>
    </section>}
    {readRoles && <section>
      <h2>Roles</h2>
      {roles.map(role => <section key={role.id}>
        <h3>{role.name}</h3>
        {!role.isAdministrator && session.permissions.includes('roles.update')
          ? <form key={`${role.permissions.join(',')}:${role.unavailablePermissions.join(',')}`} aria-label={`Permissions for ${role.name}`} onSubmit={event => {
            event.preventDefault()
            const permissions = new FormData(event.currentTarget).getAll('permission')
            void mutate(`/roles/${role.id}/permissions`, 'PUT', { permissions: [...permissions, ...role.unavailablePermissions] })
          }}>
            <fieldset>
              <legend>Delegable permissions</legend>
              {permissions.map(permission => <label key={permission}>
                <input type="checkbox" name="permission" value={permission} defaultChecked={role.permissions.includes(permission)} />
                {permission}
              </label>)}
            </fieldset>
            {role.unavailablePermissions.length > 0 &&
              <p>Stored but unavailable: {role.unavailablePermissions.join(', ')}</p>}
            <button disabled={saving}>Save permissions</button>
          </form> : <p>{role.permissions.join(', ') || 'No delegable permissions'}</p>}
      </section>)}
    </section>}
    {session.permissions.includes('roles.create') && <section>
      <h2>Create custom role</h2>
      <form onSubmit={event => {
        event.preventDefault()
        void mutate('/roles', 'POST', Object.fromEntries(new FormData(event.currentTarget)), event.currentTarget)
      }}>
        <label>Role name<input name="name" required maxLength={100} /></label>
        <button disabled={saving}>Create role</button>
      </form>
    </section>}
  </section>
}
