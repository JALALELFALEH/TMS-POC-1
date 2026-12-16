import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import StatusPage from './StatusPage'
import { api, ApiError, type Member, type Role, type Session, type Tenant } from './accessApi'
import { PlatformPage, TenantFeatures } from './CommercialPages'
import { BusinessArea } from './business/BusinessArea'
import { businessWrite, withTenantLock } from './business/contracts'
import './commercial.css'
import './integration.css'

const integrated = ['p6', 'p9'].includes(import.meta.env.MODE) || import.meta.env.PROD
const p4c = integrated || ['p4c', 'p5b'].includes(import.meta.env.MODE)

export function AccessApp() {
  const [route, setRoute] = useState(window.location.hash)
  const [session, setSession] = useState<Session | null>(null)
  const [tenants, setTenants] = useState<Tenant[]>([])
  const [initial, setInitial] = useState(true)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [switching, setSwitching] = useState(false)
  const [serviceUnavailable, setServiceUnavailable] = useState(false)
  const [checkingAccess, setCheckingAccess] = useState(false)
  const [accessRevision, setAccessRevision] = useState(0)
  const [expired, setExpired] = useState(false)
  const generation = useRef(0)
  const hadSession = useRef(false)

  const refresh = useCallback(async () => {
    const request = ++generation.current
    if (integrated) setCheckingAccess(true)
    try {
      const options = integrated ? { signal: AbortSignal.timeout(5000) } : undefined
      const current = await api<Session>('/auth/me', 'GET', undefined, options)
      const available = await api<Tenant[]>('/auth/tenants', 'GET', undefined, options)
      if (request === generation.current) {
        hadSession.current = true
        setSession(current)
        setTenants(available)
        setServiceUnavailable(false)
        setExpired(false)
      }
    } catch (error) {
      if (request !== generation.current) return
      const unauthorized = error instanceof ApiError && error.status === 401
      if (integrated && !unauthorized) {
        setServiceUnavailable(true)
      } else {
        setSession(null)
        setTenants([])
        setServiceUnavailable(false)
        if (integrated && hadSession.current) setExpired(true)
        hadSession.current = false
        if (!unauthorized) setMessage('Cannot reach the account service.')
      }
    } finally {
      if (request === generation.current) {
        setInitial(false)
        setCheckingAccess(false)
      }
    }
  }, [])

  useEffect(() => {
    const onRoute = () => {
      const hash = window.location.hash
      setRoute(hash)
      setMessage('')
      if (integrated && hadSession.current && hash && hash !== '#/status') void refresh()
    }
    const onFocus = () => { if (hadSession.current) void refresh() }
    window.addEventListener('hashchange', onRoute)
    if (integrated) window.addEventListener('focus', onFocus)
    queueMicrotask(() => { void refresh() })
    return () => {
      window.removeEventListener('hashchange', onRoute)
      window.removeEventListener('focus', onFocus)
    }
  }, [refresh])

  useEffect(() => {
    if (integrated && route) document.getElementById('app-content')?.focus()
  }, [route])

  const failure = useCallback((error: unknown) => {
    if (error instanceof ApiError && error.status === 401) {
      generation.current++
      hadSession.current = false
      setSession(null)
      setTenants([])
      if (integrated) {
        setExpired(true)
        setCheckingAccess(false)
      }
      window.location.hash = '#/login'
    } else if (error instanceof ApiError && error.status === 403) {
      void refresh()
      window.location.hash = '#/unauthorized'
    } else if (error instanceof ApiError && error.status === 409) {
      setMessage('This change conflicts with an existing account, role, or administrator requirement.')
    } else if (integrated && (!(error instanceof ApiError) || error.status >= 500)) {
      setServiceUnavailable(true)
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
      if (integrated && (!(error instanceof ApiError) || error.status >= 500)) {
        setServiceUnavailable(true)
        return
      }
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
      hadSession.current = false
      setSession(null)
      setTenants([])
      setExpired(false)
      setCheckingAccess(false)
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
  const tenantNavigation = session?.tenant && (!integrated || !switching)
  const current = (name: string) => integrated && (route === name || route.startsWith(`${name}/`)) ? 'page' : undefined
  return <div className={integrated ? 'p6-app' : undefined} lang={integrated ? 'fr' : undefined}>
    {integrated && <a className="p6-skip" href="#app-content" onClick={event => {
      event.preventDefault()
      document.getElementById('app-content')?.focus()
    }}>Aller au contenu</a>}
    <nav className={`access-nav${p4c ? ' biz-nav' : ''}`} aria-label="Application">
      {p4c && <strong className="biz-brand">TMS<span>·</span>PRO</strong>}
      <a href="#/status" aria-current={current('#/status')}>{p4c ? 'État du système' : 'System status'}</a>
      {session && !serviceUnavailable ? <>
        <a href="#/dashboard" aria-current={current('#/dashboard')}>{p4c ? 'Tableau de bord' : 'Dashboard'}</a>
        {p4c && tenantNavigation && (has('clients.read') || has('clients.create')) &&
          <a href={has('clients.read') ? '#/clients' : '#/clients/new'} aria-current={route.startsWith('#/clients') ? 'page' : undefined}>Clients</a>}
        {p4c && tenantNavigation && (has('invoices.read') || has('invoices.create')) &&
          <a href={has('invoices.read') ? '#/invoices' : '#/invoices/new'} aria-current={route.startsWith('#/invoices') ? 'page' : undefined}>Factures</a>}
        {p4c && tenantNavigation && has('payments.read') &&
          <a href="#/payments" aria-current={route.startsWith('#/payments') ? 'page' : undefined}>Règlements</a>}
        {canAdmin && (!integrated || tenantNavigation) && <a href="#/admin" aria-current={current('#/admin')}>{p4c ? 'Administration de l’entreprise' : 'Tenant administration'}</a>}
        {session.platformRole === 'PlatformSuperAdmin' && <a href="#/platform" aria-current={current('#/platform')}>{p4c ? 'Administration plateforme' : 'Platform administration'}</a>}
        <button type="button" disabled={busy} onClick={() => { void logout() }}>{p4c ? 'Déconnexion' : 'Sign out'}</button>
      </> : !serviceUnavailable && <a href="#/login" aria-current={current('#/login')}>{p4c ? 'Connexion' : 'Sign in'}</a>}
    </nav>
    {(!route || route === '#/status') ? <StatusPage /> :
      <main className={`access-page${p4c ? ' biz-shell' : ''}`} id={integrated ? 'app-content' : undefined} tabIndex={integrated ? -1 : undefined}>
        {initial ? <p role="status">{p4c ? 'Vérification de la session…' : 'Checking session…'}</p> :
          serviceUnavailable ? <section className="p6-feedback" aria-labelledby="p6-unavailable">
            <h1 id="p6-unavailable">Service indisponible</h1>
            <p role="alert">Les données de l’entreprise sont masquées tant que la session ne peut pas être vérifiée. Aucune écriture n’est relancée.</p>
            <button type="button" disabled={checkingAccess} onClick={() => { void refresh() }}>Vérifier la connexion</button>
            <a href="#/status">Consulter l’état du système</a>
          </section> :
          !session ? <section>
            <h1>{p4c ? 'Connexion' : 'Sign in'}</h1>
            {integrated && expired && <p role="status">Votre session a expiré. Reconnectez-vous pour continuer.</p>}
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
              {integrated && <button type="button" disabled={checkingAccess || busy}
                onClick={() => { void refresh().then(() => setAccessRevision(value => value + 1)) }}>Actualiser mes accès</button>}
            </header>
            {(integrated || business) && switching ? <p role="status">Changement d’entreprise…</p> :
              business ? <BusinessArea key={`${session.id}:${session.tenant?.id}:${route}`} session={session} route={route} refresh={refresh} onExpired={failure} shellRefresh={integrated} accessRevision={accessRevision} /> :
             route === '#/unauthorized' || (route === '#/admin' && !canAdmin) ||
             (route.startsWith('#/platform') && session.platformRole !== 'PlatformSuperAdmin')
              ? <section><h1>Access denied</h1><p>You do not have permission to view this page.</p><a href="#/dashboard">Return to dashboard</a></section>
              : route.startsWith('#/platform')
                ? <PlatformPage key={route} route={route} onFailure={failure} />
              : route === '#/admin'
                 ? <AdminPanel key={`${session.id}:${session.tenant?.id}:${session.permissions.join(',')}`} session={session} onFailure={failure} />
                 : <section><h1>{p4c ? 'Tableau de bord' : 'Dashboard'}</h1><p>{p4c ? session.tenant ? 'Votre session entreprise est active.' : 'Aucune entreprise active.' : session.tenant ? 'Your enterprise session is active.' : 'No active enterprise session.'}</p>
                    {session.tenant && <TenantFeatures key={session.tenant.id} onFailure={failure} />}
                  </section>}
          </>}
        {message && <p role="alert">{message}</p>}
      </main>}
  </div>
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
      if (integrated && session.tenant) await businessWrite({ actor: session.id, tenant: session.tenant.id }, path, method, body)
      else await api(path, method, body)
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
