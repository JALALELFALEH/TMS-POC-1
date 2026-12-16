import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { api, ApiError } from './accessApi'

type Company = { id: string; code: string; name: string; isActive: boolean; updatedAtUtc: string }
type Definition = {
  code: string; name: string; description: string; isActive: boolean; isImplemented: boolean
  configurationSchemaVersion: number | null; dependencies: string[]; permissions: string[]
}
type Configuration = { schemaVersion: number; limit?: number; approvalThresholdMad?: string }
type CommercialFeature = {
  definition: Definition; configured: boolean; effective: boolean; blockedBy: string[]; tenantActive: boolean
  configuration: Configuration | null; version: number; updatedAtUtc: string | null; updatedByUserId: string | null
}
type Change = {
  id: string; actorId: string | null; actor: string | null; featureCode: string | null
  action: string; occurredAt: string; previousValue: string | null; newValue: string | null; outcome: string
}
type Dashboard = { totalCompanies: number; activeCompanies: number; inactiveCompanies: number; availableFeatures: number; recent: Change[] }
type OwnFeature = { code: string; name: string; effective: boolean; isImplemented: boolean; canExecute: boolean; configuration: Configuration | null }
type Notice = { text: string; error: boolean }
type Failure = (error: unknown) => void

const pocCode = 'POC_CONFIGURABLE_ACTION'
const date = (value: string) => new Date(value).toLocaleString()

export function PlatformPage({ route, onFailure }: { route: string; onFailure: Failure }) {
  const companyId = /^#\/platform\/companies\/([0-9a-f-]+)$/i.exec(route)?.[1]
  return <div className="commercial">
    <nav className="commercial-nav" aria-label="Platform administration">
      <a href="#/platform">Platform overview</a>
      <a href="#/platform/companies">Companies</a>
      <a href="#/platform/catalogue">Feature catalogue</a>
    </nav>
    {companyId ? <CompanyDetails id={companyId} onFailure={onFailure} /> :
      route === '#/platform/companies' ? <Companies onFailure={onFailure} /> :
      route === '#/platform/catalogue' ? <Catalogue onFailure={onFailure} /> :
      <PlatformDashboard onFailure={onFailure} />}
  </div>
}

function noticeFor(error: unknown): Notice {
  const status = error instanceof ApiError ? error.status : 0
  return { error: true, text: status === 409 ? 'This configuration changed. The latest values have been loaded; try again.'
    : status === 400 ? 'The input is invalid. Check the fields and try again.'
      : 'The request could not be completed.' }
}

function NoticeText({ notice }: { notice: Notice | null }) {
  return notice && <p role={notice.error ? 'alert' : 'status'}>{notice.text}</p>
}

function History({ changes }: { changes: Change[] }) {
  if (!changes.length) return <p>No commercial changes recorded.</p>
  return <div className="commercial-table"><table>
    <thead><tr><th>Date</th><th>Administrator</th><th>Feature / action</th><th>Before</th><th>After</th></tr></thead>
    <tbody>{changes.map(row => <tr key={row.id}>
      <td>{date(row.occurredAt)}</td><td>{row.actor ?? row.actorId ?? 'System'}</td>
      <td>{row.featureCode ?? 'Company'}<br /><small>{row.action} · {row.outcome}</small></td>
      <td><code>{row.previousValue ?? '—'}</code></td><td><code>{row.newValue ?? '—'}</code></td>
    </tr>)}</tbody>
  </table></div>
}

function PlatformDashboard({ onFailure }: { onFailure: Failure }) {
  const [data, setData] = useState<Dashboard>()
  const [notice, setNotice] = useState<Notice | null>(null)
  useEffect(() => {
    void api<Dashboard>('/admin/dashboard').then(setData).catch((error: unknown) => {
      if (error instanceof ApiError && [401, 403].includes(error.status)) onFailure(error)
      else setNotice(noticeFor(error))
    })
  }, [onFailure])
  return <section><h1>Platform overview</h1><NoticeText notice={notice} />
    {!data && !notice && <p role="status">Loading platform overview…</p>}
    {data && <>
      <dl className="commercial-stats">
        <div><dt>Total companies</dt><dd>{data.totalCompanies}</dd></div>
        <div><dt>Active companies</dt><dd>{data.activeCompanies}</dd></div>
        <div><dt>Inactive companies</dt><dd>{data.inactiveCompanies}</dd></div>
        <div><dt>Available feature definitions</dt><dd>{data.availableFeatures}</dd></div>
      </dl>
      <h2>Recent commercial changes</h2><History changes={data.recent} />
    </>}
  </section>
}

function Companies({ onFailure }: { onFailure: Failure }) {
  const [companies, setCompanies] = useState<Company[]>()
  const [search, setSearch] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<Notice | null>(null)
  const load = useCallback(async (term: string) => {
    try { setCompanies(await api<Company[]>(`/admin/tenants?search=${encodeURIComponent(term)}`)) }
    catch (error) {
      if (error instanceof ApiError && [401, 403].includes(error.status)) onFailure(error)
      else setNotice(noticeFor(error))
    }
  }, [onFailure])
  useEffect(() => { queueMicrotask(() => { void load('') }) }, [load])

  async function create(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    if (!window.confirm('Create this company and grant its initial administrator access?')) return
    setBusy(true)
    try {
      const company = await api<Company>('/admin/tenants', 'POST', Object.fromEntries(new FormData(form)))
      window.location.hash = `#/platform/companies/${company.id}`
    } catch (error) {
      if (error instanceof ApiError && [401, 403].includes(error.status)) onFailure(error)
      else setNotice(noticeFor(error))
    } finally { setBusy(false) }
  }

  return <section><h1>Companies</h1><NoticeText notice={notice} />
    <form onSubmit={event => { event.preventDefault(); void load(search) }}>
      <label>Search companies<input value={search} onChange={event => setSearch(event.target.value)} /></label>
      <button>Search</button>
    </form>
    {!companies && !notice && <p role="status">Loading companies…</p>}
    {companies?.length === 0 && <p>No matching companies.</p>}
    {companies && <ul>{companies.map(company => <li key={company.id}>
      <a href={`#/platform/companies/${company.id}`}>{company.name}</a> · {company.code} · {company.isActive ? 'Active' : 'Inactive'}
    </li>)}</ul>}
    <h2>Create company</h2>
    <form onSubmit={event => { void create(event) }}>
      <label>Company code<input name="code" required maxLength={40} /></label>
      <label>Company name<input name="name" required maxLength={200} /></label>
      <label>Existing administrator email<input type="email" name="initialAdminEmail" required maxLength={256} /></label>
      <button disabled={busy}>Create company</button>
    </form>
  </section>
}

function Catalogue({ onFailure }: { onFailure: Failure }) {
  const [catalogue, setCatalogue] = useState<Definition[]>()
  const [notice, setNotice] = useState<Notice | null>(null)
  const [busy, setBusy] = useState(false)
  const load = useCallback(async () => setCatalogue(await api<Definition[]>('/admin/features')), [])
  const failure = useCallback((error: unknown) => {
    if (error instanceof ApiError && [401, 403].includes(error.status)) onFailure(error)
    else setNotice(noticeFor(error))
  }, [onFailure])
  useEffect(() => { queueMicrotask(() => { void load().catch(failure) }) }, [load, failure])
  async function change(row: Definition) {
    if (!window.confirm(row.isActive ? 'Disable this definition for all companies?' :
      'Reactivate this definition? Stored grants and eligible permissions may become effective again.')) return
    setBusy(true)
    try {
      await api(`/admin/features/${row.code}`, 'PATCH', { isActive: !row.isActive })
      await load()
      setNotice({ text: 'Feature availability updated.', error: false })
    } catch (error) { failure(error) }
    finally { setBusy(false) }
  }
  return <section><h1>Feature catalogue</h1><NoticeText notice={notice} />
    {!catalogue && !notice && <p role="status">Loading feature catalogue…</p>}
    {catalogue?.length === 0 && <p>No feature definitions.</p>}
    {catalogue?.map(row => <section key={row.code}>
      <h2>{row.name}</h2><p>{row.description}</p><p>{row.isActive ? 'Active definition' : 'Inactive definition'}</p>
      <p>Requires: {row.dependencies.join(', ') || 'None'}</p>
      <button disabled={busy} type="button" onClick={() => { void change(row) }}>
        {row.isActive ? 'Disable definition' : 'Reactivate definition'}
      </button>
    </section>)}
  </section>
}

function CompanyDetails({ id, onFailure }: { id: string; onFailure: Failure }) {
  const [company, setCompany] = useState<Company>()
  const [features, setFeatures] = useState<CommercialFeature[]>([])
  const [history, setHistory] = useState<Change[]>([])
  const [notice, setNotice] = useState<Notice | null>(null)
  const [busy, setBusy] = useState(false)
  const path = `/admin/tenants/${id}`
  const load = useCallback(async () => {
    const [metadata, rows, entries] = await Promise.all([
      api<Company>(path), api<CommercialFeature[]>(`${path}/features`), api<Change[]>(`${path}/configuration-history`),
    ])
    setCompany(metadata)
    setFeatures(rows)
    setHistory(entries)
  }, [path])
  const failure = useCallback((error: unknown) => {
    if (error instanceof ApiError && [401, 403].includes(error.status)) onFailure(error)
    else setNotice(noticeFor(error))
  }, [onFailure])
  useEffect(() => { queueMicrotask(() => { void load().catch(failure) }) }, [load, failure])

  async function mutate(suffix: string, method: string, body?: unknown) {
    setBusy(true)
    setNotice(null)
    try {
      await api(`${path}${suffix}`, method, body)
      await load()
      setNotice({ text: 'Changes saved.', error: false })
    } catch (error) {
      if (error instanceof ApiError && error.status === 409) await load().catch(failure)
      failure(error)
    } finally { setBusy(false) }
  }

  if (!company) return <section><h1>Company details</h1><NoticeText notice={notice} />
    {!notice && <p role="status">Loading company…</p>}</section>
  return <section><h1>{company.name}</h1><p>{company.isActive ? 'Active' : 'Inactive'} · {company.code}</p><NoticeText notice={notice} />
    <form key={company.updatedAtUtc} aria-label="Company metadata" onSubmit={event => {
      event.preventDefault()
      void mutate('', 'PATCH', Object.fromEntries(new FormData(event.currentTarget)))
    }}>
      <label>Company code<input name="code" defaultValue={company.code} required maxLength={40} /></label>
      <label>Company name<input name="name" defaultValue={company.name} required maxLength={200} /></label>
      <button disabled={busy}>Save company details</button>
    </form>
    <button disabled={busy} type="button" onClick={() => {
      if (window.confirm(company.isActive ? 'Deactivate this company? New tenant activity will be blocked.' :
        'Activate this company and restore eligible access?')) void mutate(company.isActive ? '/deactivate' : '/activate', 'POST')
    }}>{company.isActive ? 'Deactivate company' : 'Activate company'}</button>
    <h2>Company features</h2>
    {!features.length && <p>No feature definitions.</p>}
    {features.map(row => <section key={row.definition.code} aria-label={row.definition.name}>
      <h3>{row.definition.name}</h3><p>{row.definition.description}</p>
      <p>Configured: {row.configured ? 'Enabled' : 'Disabled'} · Effective: {row.effective ? 'Available' : 'Unavailable'}</p>
      <p>Requires: {row.definition.dependencies.join(', ') || 'None'}</p>
      {row.blockedBy.length > 0 && <p>Blocked by: {row.blockedBy.join(', ')}</p>}
      {!row.definition.isActive && <p>This definition is inactive.</p>}
      {row.definition.permissions.length > 0 && <p>Permissions: {row.definition.permissions.join(', ')}</p>}
      {row.updatedAtUtc && <p>Last change: {date(row.updatedAtUtc)} · {row.updatedByUserId}</p>}
      <button disabled={busy || (row.definition.code === 'INVOICE_APPROVAL' && !row.configured && !row.configuration?.approvalThresholdMad)} type="button" onClick={() => {
        const prompt = row.configured ? 'Revoke this feature? Existing records and assignments are preserved.'
          : 'Enable this feature? Stored assignments may become effective again if all conditions are met.'
        if (window.confirm(prompt)) void mutate(`/features/${row.definition.code}`, 'PUT', { enabled: !row.configured, version: row.version })
      }}>{row.configured ? 'Revoke feature' : 'Enable feature'}</button>
      {row.definition.code === 'INVOICE_APPROVAL' && <form key={`approval-${row.version}`} lang="fr" aria-label="Configuration de l’approbation" onSubmit={event => {
        event.preventDefault()
        const approvalThresholdMad = String(new FormData(event.currentTarget).get('threshold')).trim().replace(',', '.')
        void mutate(`/features/${row.definition.code}/configuration`, 'PUT',
          { schemaVersion: row.definition.configurationSchemaVersion, approvalThresholdMad, version: row.version })
      }}>
        <label>Seuil TTC d’approbation (MAD)<input name="threshold" inputMode="decimal" required
          pattern="[0-9]{1,17}([.,][0-9]{1,2})?" maxLength={20} defaultValue={row.configuration?.approvalThresholdMad} /></label>
        <button disabled={busy}>Enregistrer le seuil</button>
      </form>}
      {row.configuration?.limit !== undefined && <form key={row.version} aria-label="Feature configuration" onSubmit={event => {
        event.preventDefault()
        const limit = Number(new FormData(event.currentTarget).get('limit'))
        if (window.confirm('Save this limit for subsequent requests?')) void mutate(
          `/features/${row.definition.code}/configuration`, 'PUT', { schemaVersion: row.configuration?.schemaVersion, limit, version: row.version })
      }}>
        <label>Quantity limit<input name="limit" type="number" min={1} max={10000} required defaultValue={row.configuration.limit} /></label>
        <button disabled={busy}>Save limit</button>
      </form>}
    </section>)}
    <h2>Configuration history</h2><History changes={history} />
  </section>
}

export function TenantFeatures({ onFailure }: { onFailure: Failure }) {
  const [features, setFeatures] = useState<OwnFeature[]>()
  const [notice, setNotice] = useState<Notice | null>(null)
  const [busy, setBusy] = useState(false)
  const load = useCallback(async () => {
    try { setFeatures(await api<OwnFeature[]>('/tenant/features')) }
    catch (error) {
      if (error instanceof ApiError && [401, 403].includes(error.status)) onFailure(error)
      else setNotice(noticeFor(error))
    }
  }, [onFailure])
  useEffect(() => { queueMicrotask(() => { void load() }) }, [load])
  const action = features?.find(feature => feature.code === pocCode)

  async function execute(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const quantity = Number(new FormData(event.currentTarget).get('quantity'))
    setBusy(true)
    try {
      const result = await api<{ quantity: number; limit: number }>('/tenant/configurable-action', 'POST', { quantity })
      setNotice({ text: `Quantity ${result.quantity} accepted (limit ${result.limit}).`, error: false })
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) onFailure(error)
      else setNotice({ text: error instanceof ApiError && error.status === 403
        ? 'This feature is unavailable or you no longer have permission.' : 'The quantity is outside the permitted limit or the request failed.', error: true })
    } finally {
      await load()
      setBusy(false)
    }
  }
  return <section aria-label="Commercial features">
    <h2>Commercial features</h2>
    <button type="button" disabled={busy} onClick={() => { void load() }}>Refresh features</button>
    <NoticeText notice={notice} />
    {!features && !notice && <p role="status">Loading effective features…</p>}
    {features && !action?.canExecute && <p>The configurable test action is unavailable.</p>}
    {action?.canExecute && action.configuration && <form onSubmit={event => { void execute(event) }}>
      <p>Current quantity limit: {action.configuration.limit}</p>
      <label>Quantity<input name="quantity" type="number" min={1} required /></label>
      <button disabled={busy}>Execute test action</button>
    </form>}
  </section>
}
