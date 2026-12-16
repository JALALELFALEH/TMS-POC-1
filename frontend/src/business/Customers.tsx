import { useState, type FormEvent } from 'react'
import { ApiError } from '../accessApi'
import { businessWrite, query, type Customer, type CustomerInput, type Invoice, type Page, type Scope } from './contracts'
import { Badge, ErrorNotice, Heading, Loading, Pager } from './shared'
import { useAction, useQuery, type Denied } from './requests'
import { mad } from './decimal'

export type Access = { scope: Scope; can: (permission: string) => boolean; denied: Denied; partial: boolean; approval?: object }
type Filter = { search: string; active: string; sort: string }
const defaults: Filter = { search: '', active: '', sort: 'reference' }
const customerFields = [
  { name: 'reference', label: 'Référence', max: 40, required: true },
  { name: 'companyName', label: 'Raison sociale', max: 160, required: true },
  { name: 'email', label: 'E-mail', max: 254, type: 'email' },
  { name: 'phone', label: 'Téléphone', max: 40, type: 'tel' },
  { name: 'billingAddress', label: 'Adresse de facturation', max: 500 },
  { name: 'taxIdentifier', label: 'Identifiant fiscal', max: 80 },
] as const

export function CustomerList({ can, denied }: Access) {
  const [filter, setFilter] = useState(defaults)
  const [page, setPage] = useState(1)
  const { result, reload } = useQuery<Page<Customer>>(query('/clients', { ...filter, page }), denied)
  function search(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    setPage(1)
    setFilter({ search: String(data.get('search')).trim(), active: String(data.get('active')), sort: String(data.get('sort')) })
  }
  return <>
    <Heading context="Clients" title="Portefeuille clients" actions={can('clients.create') && <a className="biz-primary" href="#/clients/new">Nouveau client</a>} />
    <form className="biz-filters" aria-label="Filtres clients" onSubmit={search}>
      <label>Rechercher un client<input name="search" maxLength={160} placeholder="Référence ou raison sociale" /></label>
      <label>Statut<select name="active" aria-label="Statut"><option value="">Tous</option><option value="true">Actifs</option><option value="false">Inactifs</option></select></label>
      <label>Trier par<select name="sort" aria-label="Trier par"><option value="reference">Référence ↑</option><option value="-reference">Référence ↓</option>
        <option value="companyName">Raison sociale ↑</option><option value="-companyName">Raison sociale ↓</option></select></label>
      <button>Rechercher</button>
    </form>
    {!result ? <Loading /> : result.error ? <ErrorNotice error={result.error} reload={reload} /> : result.value && <>
      {result.value.items.length ? <div className="biz-table"><table aria-label="Clients">
        <thead><tr>{['Référence', 'Raison sociale', 'E-mail', 'Téléphone', 'Statut', 'Actions'].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
        <tbody>{result.value.items.map(row => <tr key={row.id}><th scope="row">{row.reference}</th><td>{row.companyName}</td>
          <td>{row.email || '—'}</td><td>{row.phone || '—'}</td><td><CustomerBadge customer={row} /></td>
          <td><a href={`#/clients/${row.id}`} aria-label={`Consulter ${row.reference}`}>Consulter</a></td></tr>)}</tbody>
      </table></div> : <p className="biz-empty">Aucun client ne correspond à ces critères.</p>}
      <Pager page={page} more={result.value.hasMore} onPage={setPage} />
    </>}
  </>
}

function CustomerBadge({ customer }: { customer: Customer }) {
  return <Badge good={customer.isActive}>{customer.isActive ? 'Actif' : 'Inactif'}</Badge>
}

export function CustomerDetails({ access, id }: { access: Access; id: string }) {
  const { result, reload } = useQuery<Customer>(`/clients/${id}`, access.denied)
  if (!result) return <Loading />
  if (!result.value) return <ErrorNotice error={result.error} reload={reload} />
  return <CustomerRecord key={result.value.concurrencyVersion} access={access} customer={result.value} reload={reload} />
}

function CustomerRecord({ access, customer, reload }: { access: Access; customer: Customer; reload: () => void }) {
  const [editing, setEditing] = useState(false)
  const [confirm, setConfirm] = useState(false)
  const action = useAction(access.denied)
  const canToggle = access.can(customer.isActive ? 'clients.deactivate' : 'clients.activate')
  const canEdit = access.can('clients.update')
  function toggle() {
    void action.run(() => businessWrite<Customer>(access.scope, `/clients/${customer.id}/${customer.isActive ? 'deactivate' : 'activate'}`,
      'POST', { concurrencyVersion: customer.concurrencyVersion }), reload)
  }
  return <>
    <a href="#/clients">← Portefeuille clients</a>
    <Heading context={`Client · ${customer.reference}`} title={customer.companyName} actions={<>
      <CustomerBadge customer={customer} />
      {customer.isActive && access.can('invoices.create') &&
        <a className="biz-primary" href={`#/invoices/new?customerId=${customer.id}`}>Nouvelle facture</a>}
      {access.can('payments.create') && access.can('payments.read') && access.can('invoices.read') &&
        <a className="biz-primary" href={`#/payments/new?customerId=${customer.id}`}>Enregistrer un règlement</a>}
    </>} />
    <section aria-label="Coordonnées du client">
      <h2>Coordonnées et facturation</h2>
      {editing && canEdit ? <CustomerForm access={access} customer={customer} done={reload} cancel={() => setEditing(false)} /> :
        <dl className="biz-fields">{customerFields.map(({ name, label }) => <div key={name}><dt>{label}</dt><dd>{customer[name] || '—'}</dd></div>)}</dl>}
      <div className="biz-actions">
        {canEdit && !editing && <button type="button" onClick={() => setEditing(true)}>Modifier le client</button>}
        {canToggle && !confirm && !editing && <button type="button" disabled={action.busy}
          onClick={() => customer.isActive ? setConfirm(true) : toggle()}>{customer.isActive ? 'Désactiver le client' : 'Réactiver le client'}</button>}
      </div>
      {confirm && <div className="biz-notice" role="group" aria-label="Confirmer la désactivation">
        <p>Le client ne pourra plus être sélectionné pour une facture. Son historique sera conservé.</p>
        <button type="button" disabled={action.busy} onClick={toggle}>Confirmer la désactivation</button>{' '}
        <button type="button" disabled={action.busy} onClick={() => setConfirm(false)}>Annuler</button>
      </div>}
      {action.error !== undefined && <ErrorNotice error={action.error} reload={reload} />}
    </section>
    {access.can('invoices.read') && <CustomerHistory id={customer.id} denied={access.denied} />}
  </>
}

function CustomerHistory({ id, denied }: { id: string; denied: Denied }) {
  const { result, reload } = useQuery<Page<Invoice>>(query('/invoices', { customerId: id, pageSize: 5 }), denied)
  return <section aria-labelledby="customer-invoices"><h2 id="customer-invoices">Historique des factures</h2>
    {!result ? <Loading /> : result.error ? <ErrorNotice error={result.error} reload={reload} /> :
      result.value?.items.length ? <ul>{result.value.items.map(row => <li key={row.id}>
        <a href={`#/invoices/${row.id}`}>{row.invoiceNumber ?? 'Brouillon'}</a> · {row.invoiceDate} · {mad(row.totalIncludingTax)}
      </li>)}</ul> : <p>Aucune facture pour ce client.</p>}
    <a href={`#/invoices?customerId=${id}`}>Toutes les factures de ce client</a>
  </section>
}

export function CustomerCreate({ access }: { access: Access }) {
  return <><a href="#/clients">← Portefeuille clients</a><Heading context="Clients" title="Nouveau client" />
    <section><CustomerForm access={access} done={saved => { window.location.hash = access.can('clients.read') ? `#/clients/${saved.id}` : '#/dashboard' }} /></section>
  </>
}

function CustomerForm({ access, customer, done, cancel }: {
  access: Access; customer?: Customer; done: (saved: Customer) => void; cancel?: () => void
}) {
  const action = useAction(access.denied)
  const [invalid, setInvalid] = useState<Partial<Record<keyof CustomerInput, string>>>({})
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const values = Object.fromEntries(customerFields.map(({ name }) => [name, String(form.get(name) ?? '').trim()])) as CustomerInput
    const errors: typeof invalid = {}
    if (!/^[a-zA-Z0-9][a-zA-Z0-9._-]{0,39}$/.test(values.reference)) errors.reference = 'Utilisez 1 à 40 lettres ASCII, chiffres, points, tirets ou tirets bas.'
    if (!values.companyName) errors.companyName = 'La raison sociale est obligatoire.'
    setInvalid(errors)
    if (Object.keys(errors).length) return
    const body = customer ? { ...values, concurrencyVersion: customer.concurrencyVersion } : values
    const path = customer ? `/clients/${customer.id}` : '/clients'
    void action.run(() => businessWrite<Customer>(access.scope, path, customer ? 'PATCH' : 'POST', body), done)
  }
  const server = action.error instanceof ApiError ? action.error : undefined
  return <form className="biz-form" aria-label={customer ? 'Modifier le client' : 'Nouveau client'} onSubmit={submit}>
    {customerFields.map(field => {
      const { name, label, max } = field
      const fieldProblem = server && (name === 'reference' && server.title.toLowerCase().includes('reference') ||
        name === 'email' && server.title.toLowerCase().includes('email') ||
        name === 'companyName' && server.title.toLowerCase().includes('company name') ||
        Object.keys(server.fields ?? {}).some(key => key.toLowerCase() === name.toLowerCase()))
      const error = invalid[name] || (fieldProblem ? 'Vérifiez la valeur de ce champ.' : '')
      const input = { id: `client-${name}`, name, maxLength: max, defaultValue: customer?.[name] ?? '',
        'aria-invalid': !!error, 'aria-describedby': error ? `client-${name}-error` : undefined }
      return <div key={name}><label htmlFor={input.id}>{label}{'required' in field ? ' *' : ''}</label>
        {name === 'billingAddress' ? <textarea {...input} rows={3} /> :
          <input {...input} type={'type' in field ? field.type : 'text'} required={'required' in field} />}
        {error && <p className="biz-field-error" id={`client-${name}-error`}>{error}</p>}</div>
    })}
    <div className="biz-actions"><button className="biz-primary" disabled={action.busy}>{customer ? 'Enregistrer le client' : 'Créer le client'}</button>
      {cancel && <button type="button" disabled={action.busy} onClick={cancel}>Annuler</button>}</div>
    {action.error !== undefined && <ErrorNotice error={action.error} reload={customer && server?.status === 409 ? () => {
      if (window.confirm('Abandonner vos saisies et recharger la fiche du serveur ?')) done(customer)
    } : undefined} />}
  </form>
}
