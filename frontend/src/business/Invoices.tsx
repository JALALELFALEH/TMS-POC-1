import { useEffect, useState, type FormEvent } from 'react'
import { api, ApiError } from '../accessApi'
import { businessWrite, query, type Customer, type Invoice, type InvoiceDetail, type Line, type Page, type Party, type Totals } from './contracts'
import type { Access } from './Customers'
import { Badge, ErrorNotice, Heading, Loading, Pager } from './shared'
import { useAction, useQuery } from './requests'
import { decimalInput, mad, type DecimalField } from './decimal'
import { pendingOperation, recoverableBody, RecoveryMismatch, sendInvoice } from './recovery'
import { InvoicePayments } from './Payments'

type Approval = {
  revision: number; policyVersion: string | null; thresholdMad: string | null; required: boolean
  state: 'Required' | 'Pending' | 'Approved' | 'NotRequired' | 'Validated'
  canSubmit: boolean; canApprove: boolean; canValidate: boolean
  latest: { revision: number; approved: boolean } | null
}
const approvalLabels = { Required: 'Approbation requise', Pending: 'En attente d’approbation', Approved: 'Approbation accordée',
  NotRequired: 'Approbation non requise', Validated: 'Facture validée' }

const invoiceLabel = (row: Invoice) => row.invoiceNumber ?? 'Brouillon'
const dateLabel = (date: string) => date.split('-').reverse().join('/')
const currentDate = () => new Intl.DateTimeFormat('sv-SE').format(new Date())
const idFormat = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i

export function InvoiceList({ access, customerId }: { access: Access; customerId: string }) {
  const [customer, setCustomer] = useState(customerId)
  const [filters, setFilters] = useState({ customerId, status: '', invoiceNumber: '', fromDate: '', throughDate: '' })
  const [page, setPage] = useState(1)
  const { result, reload } = useQuery<Page<Invoice>>(query('/invoices', { ...filters, page }), access.denied)
  const rows = result?.value?.items
  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    setPage(1)
    setFilters({ customerId: customer, status: String(data.get('status')), invoiceNumber: String(data.get('invoiceNumber')).trim(),
      fromDate: String(data.get('fromDate')), throughDate: String(data.get('throughDate')) })
  }
  return <>
    <Heading context="Facturation" title="Factures" actions={<>
      <a href="#/invoices/recovery">Reprise de facture</a>
      {access.can('invoices.create') && <a className="biz-primary" href="#/invoices/new">Nouvelle facture</a>}
    </>} />
    <form className="biz-filters" aria-label="Filtres des factures" onSubmit={filter}>
      <CustomerPicker access={access} value={customer} onChange={setCustomer} />
      <label>Statut<select name="status" aria-label="Statut"><option value="">Tous</option><option value="Draft">Brouillon</option><option value="Validated">Validée</option></select></label>
      <label>Numéro de facture<input name="invoiceNumber" maxLength={15} minLength={15} placeholder="FAC-2026-000001" /></label>
      <label>Du<input type="date" name="fromDate" /></label><label>Au<input type="date" name="throughDate" /></label>
      <button>Filtrer les factures</button>
    </form>
    <p className="biz-muted">Tri du serveur : date de facture décroissante.</p>
    {!result ? <Loading /> : result.error ? <ErrorNotice error={result.error} reload={reload} /> : rows && <>
      {rows.length ? <InvoiceTable access={access} rows={rows} /> : <p className="biz-empty">Aucune facture ne correspond à ces critères.</p>}
      <Pager page={page} more={!!result.value?.hasMore} onPage={setPage} />
    </>}
  </>
}

function InvoiceTable({ access, rows }: { access: Access; rows: Invoice[] }) {
  const [names, setNames] = useState<{ rows: Invoice[]; values: Record<string, string> }>()
  const readCustomers = access.can('clients.read')
  useEffect(() => {
    if (!readCustomers) return
    const signal = new AbortController()
    const ids = [...new Set(rows.map(row => row.customerId))]
    async function load() {
      const values: Record<string, string> = {}
      for (let offset = 0; offset < ids.length && !signal.signal.aborted; offset += 4) {
        await Promise.all(ids.slice(offset, offset + 4).map(async id => {
          try { values[id] = (await api<Customer>(`/clients/${id}`, 'GET', undefined, { signal: signal.signal })).companyName } catch { /* The invoice remains readable without the customer directory. */ }
        }))
      }
      if (!signal.signal.aborted) setNames({ rows, values })
    }
    void load()
    return () => signal.abort()
  }, [rows, readCustomers])
  return <div className="biz-table"><table aria-label="Liste des factures">
    <thead><tr>{['Numéro', 'Client', 'Date', 'Statut', 'Total HT', 'TVA', 'Total TTC', 'Actions'].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
    <tbody>{rows.map(row => <tr key={row.id}><th scope="row">{row.invoiceNumber ?? '—'}</th>
      <td>{readCustomers && names?.rows === rows && names.values[row.customerId] || <span title={row.customerId}>{row.customerId.slice(0, 8)}</span>}</td>
      <td>{dateLabel(row.invoiceDate)}</td><td><InvoiceBadge invoice={row} /></td>
      <td>{mad(row.totalExcludingTax)}</td><td>{mad(row.totalTax)}</td><td>{mad(row.totalIncludingTax)}</td>
      <td><a href={`#/invoices/${row.id}`} aria-label={`Consulter ${invoiceLabel(row)} ${row.id.slice(0, 8)}`}>Consulter</a></td>
    </tr>)}</tbody>
  </table></div>
}

function InvoiceBadge({ invoice }: { invoice: Invoice }) {
  return <Badge good={invoice.status === 'Validated'}>{invoice.status === 'Draft' ? 'Brouillon' : 'Validée'}</Badge>
}

function CustomerPicker({ access, activeOnly, value, onChange }: {
  access: Access; activeOnly?: boolean; value: string; onChange: (value: string) => void
}) {
  const [typed, setTyped] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const read = access.can('clients.read')
  const { result } = useQuery<Page<Customer>>(read ? query('/clients', { search, active: activeOnly ? 'true' : '', page, pageSize: 10 }) : null)
  const { result: selected } = useQuery<Customer>(read && idFormat.test(value) ? `/clients/${value}` : null)
  if (!read) return <label>Identifiant du client<input value={value} required={activeOnly}
    pattern="[0-9a-fA-F-]{36}" onChange={event => onChange(event.target.value)} /></label>
  const all = result?.value?.items ?? []
  const options = selected?.value && !all.some(item => item.id === value) ? [selected.value, ...all] : all
  return <div className="biz-picker">
    <label>Recherche client<input value={typed} maxLength={160} placeholder="Référence ou raison sociale" onChange={event => setTyped(event.target.value)} /></label>
    <button type="button" onClick={() => { setSearch(typed.trim()); setPage(1) }}>Chercher un client</button>
    <label>Client<select aria-label="Client" value={value} required={activeOnly} onChange={event => onChange(event.target.value)}>
      <option value="">{activeOnly ? 'Sélectionner un client actif' : 'Tous les clients'}</option>
      {value && !options.some(customer => customer.id === value) && <option value={value}>{value.slice(0, 8)}</option>}
      {options.map(customer => <option key={customer.id} value={customer.id} disabled={activeOnly && !customer.isActive}>
        {customer.reference} · {customer.companyName}{customer.isActive ? '' : ' (inactif)'}
      </option>)}
    </select></label>
    {!result && <small role="status">Chargement des clients…</small>}
    {result?.error !== undefined && <small role="alert">Le répertoire client est indisponible.</small>}
    {(page > 1 || result?.value?.hasMore) && <div className="biz-actions">
      <button type="button" disabled={page === 1} onClick={() => setPage(page - 1)}>Clients précédents</button>
      <button type="button" disabled={!result?.value?.hasMore} onClick={() => setPage(page + 1)}>Clients suivants</button>
    </div>}
  </div>
}

function InvoiceTotals({ totals }: { totals: Totals }) {
  return <dl className="biz-totals" aria-label="Totaux confirmés par le serveur">
    <div><dt>Total HT</dt><dd>{mad(totals.totalExcludingTax)}</dd></div>
    <div><dt>Total TVA</dt><dd>{mad(totals.totalTax)}</dd></div>
    <div><dt>Total TTC</dt><dd>{mad(totals.totalIncludingTax)}</dd></div>
  </dl>
}

export function InvoiceDetails({ access, id }: { access: Access; id: string }) {
  const { result, reload } = useQuery<InvoiceDetail>(`/invoices/${id}`, access.denied)
  if (!result) return <Loading />
  if (!result.value) return <ErrorNotice error={result.error} reload={reload} />
  return <InvoiceRecord key={result.value.invoice.concurrencyVersion} detail={result.value} access={access} reload={reload} />
}

function InvoiceRecord({ access, detail, reload }: { access: Access; detail: InvoiceDetail; reload: () => void }) {
  const { invoice, lines, customerBillingSnapshot } = detail
  const [edit, setEdit] = useState(false)
  const [confirm, setConfirm] = useState(false)
  const action = useAction(access.denied)
  const approvalAction = useAction(access.denied)
  const isDraft = invoice.status === 'Draft'
  const approvalPath = `/invoices/${invoice.id}/approval`
  const { result: approval, reload: reloadApproval } = useQuery<Approval>(access.approval ? approvalPath : null, access.denied)
  useEffect(() => {
    if (access.approval) queueMicrotask(reloadApproval)
  }, [access.approval, reloadApproval])
  const approvalState = approval?.value
  const canValidate = access.can('invoices.validate') && (!access.approval || approvalState?.canValidate === true)
  function changeApproval(step: 'submit' | 'approve') {
    if (!approvalState?.policyVersion) return
    void approvalAction.run(() => businessWrite<Approval>(access.scope, `${approvalPath}/${step}`, 'POST',
      { concurrencyVersion: approvalState.revision, policyVersion: approvalState.policyVersion }), reloadApproval)
  }
  const { result: customer } = useQuery<Customer>(isDraft && access.can('clients.read') ? `/clients/${invoice.customerId}` : null)
  const billing = customerBillingSnapshot ?? customer?.value
  const party = billing?.companyName ?? invoice.customerId
  const customerActive = !customer?.value || customer.value.isActive
  return <>
    <a href="#/invoices">← Factures</a>
    <Heading context={`Facturation · ${dateLabel(invoice.invoiceDate)}`} title={invoice.invoiceNumber ?? 'Facture brouillon'}
      actions={<InvoiceBadge invoice={invoice} />} />
    <section aria-label="Client de la facture"><h2>{isDraft ? 'Client' : 'Données de facturation figées'}</h2>
      <p><strong>{party}</strong></p>{billing && <Billing party={billing} />}
      {isDraft && !customerActive && <p>Le client est inactif. Choisissez un client actif avant validation.</p>}
    </section>
    {edit && isDraft && access.can('invoices.update') ?
      <section><InvoiceForm access={access} detail={detail} done={reload} cancel={() => setEdit(false)} /></section> :
      <section aria-label="Lignes enregistrées"><h2>Lignes de facture</h2>
        <div className="biz-table"><table aria-label="Lignes enregistrées"><thead><tr>
          {['Description', 'Quantité', 'Prix HT', 'TVA', 'Total HT', 'Total TTC'].map(label => <th scope="col" key={label}>{label}</th>)}
        </tr></thead><tbody>{lines.map(line => <tr key={line.id}><th scope="row">{line.description}</th>
          <td>{line.quantity.replace('.', ',')}</td><td>{line.unitPriceExcludingTax.replace('.', ',')} MAD</td>
          <td>{line.taxRate.replace('.', ',')} %</td><td>{mad(line.lineTotalExcludingTax)}</td><td>{mad(line.lineTotalIncludingTax)}</td>
        </tr>)}</tbody></table></div><InvoiceTotals totals={invoice} />
      </section>}
    {access.approval && (approval?.error !== undefined ? <ErrorNotice error={approval.error} reload={reloadApproval} /> :
      !approvalState ? isDraft && <p role="status">Vérification de l’approbation…</p> :
      (approvalState.required || approvalState.latest) && <section aria-label="Approbation de la facture">
        <h2>Approbation de la facture</h2>
        {isDraft && <p role="status">{approvalLabels[approvalState.state]}</p>}
        {approvalState.required && approvalState.thresholdMad && <p>Seuil TTC : {mad(approvalState.thresholdMad)}</p>}
        {approvalState.latest && <p>Dernier événement : {approvalState.latest.approved ? 'approbation' : 'soumission'} ·
          révision {approvalState.latest.revision}</p>}
        {!edit && approvalState.canSubmit && <button disabled={approvalAction.busy} type="button"
          onClick={() => changeApproval('submit')}>Soumettre pour approbation</button>}
        {!edit && approvalState.canApprove && <button disabled={approvalAction.busy} type="button"
          onClick={() => changeApproval('approve')}>Approuver la facture</button>}
        {approvalAction.error !== undefined && <ErrorNotice error={approvalAction.error} reload={reloadApproval} />}
      </section>)}
    {isDraft && !edit && (!confirm || !canValidate) && <div className="biz-actions">
      {access.can('invoices.update') && <button type="button" onClick={() => setEdit(true)}>Modifier le brouillon</button>}
      {canValidate && customerActive &&
        <button className="biz-primary" type="button" onClick={() => setConfirm(true)}>Valider la facture</button>}
    </div>}
    {isDraft && confirm && canValidate && <section aria-labelledby="confirm-invoice"><h2 id="confirm-invoice">Confirmer la validation</h2>
      <p>{party} · {dateLabel(invoice.invoiceDate)}</p><InvoiceTotals totals={invoice} />
      <p>La validation attribue un numéro définitif. La facture et ses lignes ne pourront plus être modifiées.</p>
      <div className="biz-actions">
        <button className="biz-primary" type="button" disabled={action.busy || action.error !== undefined} onClick={() =>
          void action.run(() => sendInvoice(access.scope, `/invoices/${invoice.id}/validate`,
            { concurrencyVersion: invoice.concurrencyVersion }, invoice.concurrencyVersion), reload)}>Confirmer la validation</button>
        <button type="button" disabled={action.busy} onClick={() => setConfirm(false)}>Annuler</button>
      </div>
    </section>}
    {action.error !== undefined && <WriteError error={action.error} reload={reload} />}
    {!isDraft && <InvoicePayments access={access} invoice={invoice} />}
  </>
}

function Billing({ party }: { party: Party }) {
  return <dl className="biz-fields">
    <div><dt>Référence</dt><dd>{party.reference}</dd></div>
    <div><dt>Adresse de facturation</dt><dd>{party.billingAddress || '—'}</dd></div>
    <div><dt>Identifiant fiscal</dt><dd>{party.taxIdentifier || '—'}</dd></div>
  </dl>
}

export function InvoiceCreate({ access, customerId }: { access: Access; customerId: string }) {
  const [receipt, setReceipt] = useState<Invoice | null>(null)
  let pending = false
  try { pending = pendingOperation(access.scope) !== null } catch { pending = true }
  return <><a href="#/invoices">← Factures</a><Heading context="Facturation" title="Nouvelle facture" />
    {pending && <p className="biz-notice">Une opération est en attente. <a href="#/invoices/recovery">Vérifier la reprise de la facture</a>.</p>}
    <section>{receipt ? <><p role="status">Brouillon enregistré.</p><InvoiceTotals totals={receipt} /></> :
      <InvoiceForm access={access} initialCustomer={customerId} done={row => {
        if (access.can('invoices.read')) window.location.hash = `#/invoices/${row.id}`
        else setReceipt(row)
      }} />}</section>
  </>
}

type EditorLine = Line & { editorId: string }
const emptyLine = (): EditorLine => ({ editorId: crypto.randomUUID(), description: '', quantity: '1', unitPriceExcludingTax: '', taxRate: '0' })
const numericFields: [DecimalField, string][] = [['quantity', 'Quantité'], ['unitPriceExcludingTax', 'Prix unitaire HT'], ['taxRate', 'Taux de TVA (%)']]

function InvoiceForm({ access, detail, initialCustomer, done, cancel }: {
  access: Access; detail?: InvoiceDetail; initialCustomer?: string; done: (row: Invoice) => void; cancel?: () => void
}) {
  const existing = detail?.invoice
  const [customer, setCustomer] = useState(existing?.customerId ?? initialCustomer ?? '')
  const [date, setDate] = useState(existing?.invoiceDate ?? currentDate)
  const [lines, setLines] = useState<EditorLine[]>(() => detail?.lines.map(row => ({
    editorId: row.id, description: row.description, quantity: row.quantity, unitPriceExcludingTax: row.unitPriceExcludingTax,
    taxRate: row.taxRate,
  })) ?? [emptyLine()])
  const [errors, setErrors] = useState<Record<string, string>>({})
  const action = useAction(access.denied)
  const uncertain = action.error !== undefined && (!(action.error instanceof ApiError) || action.error.status >= 500 || action.error.status === 408)
  const superseded = action.error instanceof ApiError && action.error.status === 409
  const mustReload = !!existing && (uncertain || superseded)

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (mustReload) return
    const invalid: Record<string, string> = {}
    if (!idFormat.test(customer)) invalid.customer = 'Sélectionnez un client actif.'
    if (!date || date < '2000-01-01' || date > '2099-12-31') invalid.date = 'Choisissez une date entre 2000 et 2099.'
    const inputs = lines.map(({ editorId, description, ...amounts }) => {
      const text = description.trim()
      if (!text || text.length > 500 || /[\p{Cc}]/u.test(text)) invalid[`${editorId}-description`] = 'Saisissez une description de 1 à 500 caractères.'
      const input: Line = { description: text, ...amounts }
      for (const [field] of numericFields) {
        const parsed = decimalInput(field, input[field])
        if (parsed.error) invalid[`${editorId}-${field}`] = parsed.error
        else if (parsed.value !== undefined) input[field] = parsed.value
      }
      return input
    })
    setErrors(invalid)
    if (Object.keys(invalid).length) return
    const body = { customerId: customer, invoiceDate: date, lines: inputs }
    if (existing) {
      void action.run(() => businessWrite<InvoiceDetail>(access.scope, `/invoices/${existing.id}`, 'PATCH',
        { ...body, concurrencyVersion: existing.concurrencyVersion }), saved => done(saved.invoice))
    } else {
      void action.run(() => sendInvoice(access.scope, '/invoices', { ...body, currency: 'MAD' }), done)
    }
  }
  function change(index: number, key: keyof Line, value: string) {
    setLines(current => current.map((row, i) => i === index ? { ...row, [key]: value } : row))
  }
  return <form className="biz-invoice-form" aria-label="Saisie de la facture" onSubmit={submit} noValidate>
    <fieldset disabled={action.busy}><legend>Informations de facturation</legend>
      <div className="biz-filters"><CustomerPicker access={access} activeOnly value={customer} onChange={setCustomer} />
        <label>Date de facture<input type="date" required min="2000-01-01" max="2099-12-31" value={date}
          aria-invalid={!!errors.date} onChange={event => setDate(event.target.value)} /></label>
        <p>Devise : <strong>MAD</strong></p></div>
      {errors.customer && <p role="alert">{errors.customer}</p>}{errors.date && <p role="alert">{errors.date}</p>}
      <h2>Lignes de facture</h2>
      {lines.map((line, index) => <fieldset key={line.editorId} className="biz-line"><legend>Ligne {index + 1}</legend>
        {([['description', 'Description'], ...numericFields] as [keyof Line, string][]).map(([field, label]) => {
          const id = `${line.editorId}-${field}`
          return <div key={field}><label htmlFor={id}>{label}</label><input id={id} value={line[field]} required
            maxLength={field === 'description' ? 500 : 18} inputMode={field === 'description' ? 'text' : 'decimal'}
            aria-invalid={!!errors[id]} aria-describedby={errors[id] ? `${id}-error` : undefined}
            onChange={event => change(index, field, event.target.value)} />
          {errors[id] && <p className="biz-field-error" role="alert" id={`${id}-error`}>{errors[id]}</p>}</div>
        })}
        <button type="button" disabled={lines.length <= 1} aria-label={`Supprimer la ligne ${index + 1}`}
          onClick={() => setLines(current => current.filter(item => item.editorId !== line.editorId))}>Supprimer</button>
      </fieldset>)}
      <button type="button" disabled={lines.length >= 100} onClick={() => setLines(current => [...current, emptyLine()])}>Ajouter une ligne</button>
    </fieldset>
    <p className="biz-muted">Les totaux seront calculés par le serveur après enregistrement.</p>
    <div className="biz-actions"><button className="biz-primary" disabled={action.busy || mustReload}>{existing ? 'Enregistrer les modifications' : 'Créer le brouillon'}</button>
      {cancel && <button type="button" disabled={action.busy} onClick={() => {
        if (mustReload && existing) done(existing)
        else cancel()
      }}>Annuler</button>}</div>
    {existing && uncertain && <p role="status">Résultat non confirmé. Rechargez le brouillon du serveur pour vérifier l’enregistrement avant toute nouvelle modification.</p>}
    {action.error !== undefined && <WriteError error={action.error} reload={existing ? () => {
      if (window.confirm('Abandonner vos saisies et recharger le brouillon du serveur ?')) done(existing)
    } : undefined} draftUpdate={!!existing} />}
  </form>
}

function WriteError({ error, reload, draftUpdate }: { error: unknown; reload?: () => void; draftUpdate?: boolean }) {
  return <>{error instanceof RecoveryMismatch ?
    <p role="alert">Une opération est en attente. La nouvelle saisie ne correspond pas à cette demande.</p> :
    <ErrorNotice error={error} reload={draftUpdate && (!(error instanceof ApiError) || [408, 409].includes(error.status) || error.status >= 500) ? reload : undefined} />}
  {!draftUpdate && <p><a href="#/invoices/recovery">Ouvrir la reprise de facture</a></p>}</>
}

export function InvoiceRecovery({ access }: { access: Access }) {
  const action = useAction(access.denied)
  const [completed, setCompleted] = useState<Invoice | null>(null)
  let pending
  let body: unknown
  try {
    pending = pendingOperation(access.scope)
    body = pending ? recoverableBody(access.scope, pending) : undefined
  } catch {
    return <><Heading context="Facturation" title="Reprise de facture" />
      <p role="alert">Les informations de reprise sont indisponibles. Vérifiez l’historique avec un opérateur autorisé avant toute nouvelle demande.</p></>
  }
  const creation = pending?.path === '/invoices'
  const allowed = pending && access.can(creation ? 'invoices.create' : 'invoices.validate')
  return <><a href="#/invoices">← Factures</a><Heading context="Facturation" title="Reprise de facture" />
    {pending ? <section><p role="status">Résultat non confirmé. La demande d’origine peut avoir été enregistrée.</p>
      <p>{creation ? 'Création du brouillon' : 'Validation de la facture'} · La reprise conserve la même clé et les mêmes données.</p>
      {!allowed && <p>Vos droits ou l’accès à la facturation ne permettent pas de reprendre cette opération.</p>}
      {body === undefined && <p>La saisie d’origine n’est plus disponible dans cet onglet. <a href="#/invoices/new">Ressaisissez exactement la demande</a> : une demande différente sera refusée.</p>}
      {allowed && body !== undefined && <button className="biz-primary" disabled={action.busy} type="button" onClick={() =>
        void action.run(() => sendInvoice(access.scope, pending.path, body, pending.version), row => {
          if (access.can('invoices.read')) window.location.hash = `#/invoices/${row.id}`
          else setCompleted(row)
        })}>Reprendre la même demande</button>}
      {action.error !== undefined && <ErrorNotice error={action.error} />}
    </section> : completed ? <section><p role="status">Opération confirmée.</p><InvoiceTotals totals={completed} /></section> :
      <p>Aucune opération en attente pour cette entreprise et ce compte.</p>}
  </>
}
