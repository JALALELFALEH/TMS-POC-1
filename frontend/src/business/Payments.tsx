import { useEffect, useState, type FormEvent } from 'react'
import { api, ApiError } from '../accessApi'
import type { Access } from './Customers'
import { query, type Customer, type Invoice, type InvoiceDetail, type Page } from './contracts'
import { mad } from './decimal'
import { cents, paymentAmount, validPaymentDate } from './paymentDecimal'
import { pendingPayment, PaymentPendingConflict, sendPayment } from './paymentRecovery'
import { useAction, useQuery } from './requests'
import { Badge, ErrorNotice, Heading, Loading, Pager } from './shared'

export type PaymentInput = {
  amount: string; currency: 'MAD'; paymentDate: string
  paymentMethod: string; externalReference: string | null; notes: string | null
}
export type Payment = PaymentInput & {
  id: string; invoiceId: string; createdAtUtc: string; createdByUserId: string
}
export type PaymentSummary = {
  invoiceId: string; currency: 'MAD'; invoiceTotal: string; totalPaid: string
  outstandingBalance: string; paymentStatus: 'Unpaid' | 'PartiallyPaid' | 'Paid'
}
const methods = [
  ['Cash', 'Espèces'], ['BankTransfer', 'Virement bancaire'], ['Cheque', 'Chèque'],
  ['Card', 'Carte'], ['Other', 'Autre'],
] as const
const methodName = (code: string) => methods.find(([id]) => id === code)?.[1] ?? code
const dateLabel = (date: string) => date.split('-').reverse().join('/')
const statusName = { Unpaid: 'Non réglée', PartiallyPaid: 'Partiellement réglée', Paid: 'Réglée' }
const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
const today = () => new Intl.DateTimeFormat('sv-SE').format(new Date())
const clean = (text: string) => text.trim() || null
function invalidText(text: string, max: number) { return text.length > max || /[\p{Cc}]/u.test(text) }
function paymentError(error: unknown) {
  if (error instanceof PaymentPendingConflict) return 'Un règlement est en attente. Vérifiez sa reprise avant de saisir une nouvelle opération.'
  if (error instanceof ApiError && error.status === 409) {
    if (error.title.toLowerCase().includes('idempotency key')) return 'Cette clé correspond à un règlement différent. Vérifiez l’historique avec un opérateur.'
    return 'Le solde ou la facture a changé. Aucun montant n’a été ajusté automatiquement : actualisez le solde avant de confirmer une nouvelle demande.'
  }
  return null
}
function PaymentError({ error, reload }: { error: unknown; reload?: () => void }) {
  const specific = paymentError(error)
  return specific ? <p role="alert" className="biz-notice">{specific}{reload && <> <button type="button" onClick={reload}>Actualiser le solde</button></>}</p> :
    <ErrorNotice error={error} reload={reload} />
}
function PaymentTotals({ summary }: { summary: PaymentSummary }) {
  return <><dl className="biz-totals" aria-label="Solde confirmé par le serveur">
    <div><dt>Total TTC</dt><dd>{mad(summary.invoiceTotal)}</dd></div>
    <div><dt>Total réglé</dt><dd>{mad(summary.totalPaid)}</dd></div>
    <div><dt>Reste à payer</dt><dd>{mad(summary.outstandingBalance)}</dd></div>
  </dl><p>Statut de règlement : <Badge good={summary.paymentStatus === 'Paid'}>{statusName[summary.paymentStatus]}</Badge></p></>
}

function PaymentRows({ rows, access }: { rows: Payment[]; access: Access }) {
  const [labels, setLabels] = useState<{ rows: Payment[]; invoices: Record<string, string>; customers: Record<string, string> }>()
  const invoiceRead = access.can('invoices.read')
  const customerRead = access.can('clients.read')
  useEffect(() => {
    if (!invoiceRead) return
    const abort = new AbortController()
    async function load() {
      const invoices: Record<string, string> = {}
      const customers: Record<string, string> = {}
      const ids = [...new Set(rows.map(row => row.invoiceId))]
      for (let i = 0; i < ids.length && !abort.signal.aborted; i += 4) {
        await Promise.all(ids.slice(i, i + 4).map(async id => {
          try {
            const detail = await api<InvoiceDetail>(`/invoices/${id}`, 'GET', undefined, { signal: abort.signal })
            invoices[id] = detail.invoice.invoiceNumber ?? 'Brouillon'
            if (customerRead) {
              try {
                customers[id] = (await api<Customer>(`/clients/${detail.invoice.customerId}`, 'GET', undefined,
                  { signal: abort.signal })).companyName
              } catch { /* Read privilege may have changed; don't display a cached name. */ }
            }
          } catch { /* Payment history itself remains readable without invoice access. */ }
        }))
      }
      if (!abort.signal.aborted) setLabels({ rows, invoices, customers })
    }
    void load()
    return () => abort.abort()
  }, [rows, invoiceRead, customerRead])
  return <div className="biz-table"><table aria-label="Règlements"><thead><tr>
    {['Date du règlement', 'Numéro de facture', 'Client', 'Mode de règlement', 'Référence externe', 'Montant', 'Actions']
      .map(label => <th key={label} scope="col">{label}</th>)}
  </tr></thead><tbody>{rows.map(row => <tr key={row.id}>
    <td>{dateLabel(row.paymentDate)}</td>
    <td>{labels?.rows === rows && labels.invoices[row.invoiceId] || 'Accès restreint'}</td>
    <td>{labels?.rows === rows && labels.customers[row.invoiceId] || '—'}</td>
    <td>{methodName(row.paymentMethod)}</td><td>{row.externalReference ?? '—'}</td><td>{mad(row.amount)}</td>
    <td><a href={`#/payments/${row.id}`}>Consulter</a></td>
  </tr>)}</tbody></table></div>
}

export function PaymentList({ access }: { access: Access }) {
  const [page, setPage] = useState(1)
  const [filters, setFilters] = useState({ paymentMethod: '', fromDate: '', throughDate: '' })
  const { result, reload } = useQuery<Page<Payment>>(query('/payments', { ...filters, page, pageSize: 25 }), access.denied)
  const rows = result?.value?.items
  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    setPage(1)
    setFilters({
      paymentMethod: String(values.get('paymentMethod')), fromDate: String(values.get('fromDate')),
      throughDate: String(values.get('throughDate')),
    })
  }
  return <><Heading context="Trésorerie" title="Règlements" actions={<>
    <a href="#/payments/recovery">Reprise de règlement</a>
    {access.can('payments.create') && access.can('invoices.read') &&
      <a className="biz-primary" href="#/payments/new">Enregistrer un règlement</a>}
  </>} />
    <form className="biz-filters" aria-label="Filtres des règlements" onSubmit={filter}>
      <label>Mode de règlement<select name="paymentMethod"><option value="">Tous</option>
        {methods.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
      </select></label>
      <label>Du<input name="fromDate" type="date" /></label>
      <label>Au<input name="throughDate" type="date" /></label><button>Filtrer les règlements</button>
    </form><p className="biz-muted">Tri du serveur : date du règlement décroissante, puis identifiant.</p>
    {!result ? <Loading /> : result.error ? <ErrorNotice error={result.error} reload={reload} /> : rows && <>
      {rows.length ? <PaymentRows rows={rows} access={access} /> :
        <p className="biz-empty">Aucun règlement ne correspond à ces critères.</p>}
      <Pager page={page} more={!!result.value?.hasMore} onPage={setPage} />
    </>}
  </>
}

export function PaymentDetails({ access, id }: { access: Access; id: string }) {
  const { result, reload } = useQuery<Payment>(uuid.test(id) ? `/payments/${id}` : null, access.denied)
  if (!uuid.test(id)) return <p role="alert">Identifiant de règlement invalide.</p>
  if (!result) return <Loading />
  if (!result.value) return <ErrorNotice error={result.error} reload={reload} />
  const payment = result.value
  return <><a href="#/payments">← Règlements</a>
    <Heading context="Trésorerie" title="Règlement enregistré" />
    <section><dl className="biz-fields">
      <div><dt>Date du règlement</dt><dd>{dateLabel(payment.paymentDate)}</dd></div>
      <div><dt>Montant</dt><dd>{mad(payment.amount)}</dd></div>
      <div><dt>Mode de règlement</dt><dd>{methodName(payment.paymentMethod)}</dd></div>
      <div><dt>Référence externe</dt><dd>{payment.externalReference ?? '—'}</dd></div>
      <div><dt>Notes</dt><dd>{payment.notes ?? '—'}</dd></div>
      <div><dt>Enregistré le (UTC)</dt><dd>{payment.createdAtUtc}</dd></div>
    </dl>
      {access.can('invoices.read') && <p><a href={`#/invoices/${payment.invoiceId}`}>Voir la facture</a></p>}
      <p>Ce règlement est définitif. Aucune modification ni suppression n’est disponible.</p>
    </section>
  </>
}

export function InvoicePayments({ access, invoice }: { access: Access; invoice: Invoice }) {
  const [page, setPage] = useState(1)
  const { result: summary, reload: reloadSummary } = useQuery<PaymentSummary>(
    access.can('payments.read') && invoice.status === 'Validated' ? `/invoices/${invoice.id}/payment-summary` : null, access.denied)
  const { result: history, reload: reloadHistory } = useQuery<Page<Payment>>(
    access.can('payments.read') && invoice.status === 'Validated' ? query(`/invoices/${invoice.id}/payments`, { page, pageSize: 10 }) : null, access.denied)
  if (invoice.status !== 'Validated' || !access.can('payments.read')) return null
  return <section aria-label="Règlements de la facture"><h2>Règlements de la facture</h2>
    {!summary ? <Loading /> : summary.error ? <ErrorNotice error={summary.error} reload={reloadSummary} /> :
      summary.value && <><PaymentTotals summary={summary.value} />
        {access.can('payments.create') && cents(summary.value.outstandingBalance)! > 0n &&
          <p><a className="biz-primary" href={`#/payments/new?invoiceId=${invoice.id}`}>Enregistrer un règlement</a></p>}
      </>}
    <h3>Historique des règlements</h3>
    {!history ? <Loading /> : history.error ? <ErrorNotice error={history.error} reload={reloadHistory} /> :
      history.value && <>{history.value.items.length ? <PaymentRows rows={history.value.items} access={access} /> :
        <p className="biz-empty">Aucun règlement enregistré.</p>}
      <Pager page={page} more={history.value.hasMore} onPage={setPage} /></>}
  </section>
}

function InvoiceSelector({ access, customerId, selected, choose }: {
  access: Access; customerId: string; selected: string; choose: (value: string) => void
}) {
  const [page, setPage] = useState(1)
  const { result, reload } = useQuery<Page<Invoice>>(access.can('invoices.read') ?
    query('/invoices', { status: 'Validated', customerId, page, pageSize: 20 }) : null, access.denied)
  const { result: explicit } = useQuery<InvoiceDetail>(selected && uuid.test(selected) && access.can('invoices.read') ?
    `/invoices/${selected}` : null, access.denied)
  const options = result?.value?.items ?? []
  const current = explicit?.value?.invoice
  return <><label>Facture validée<select required value={selected} onChange={event => choose(event.target.value)}>
    <option value="">Sélectionner une facture validée</option>
    {current?.status === 'Validated' && (!customerId || current.customerId === customerId) &&
      !options.some(item => item.id === selected) &&
      <option value={current.id}>{current.invoiceNumber}</option>}
    {options.map(row => <option key={row.id} value={row.id}>{row.invoiceNumber} · {mad(row.totalIncludingTax)}</option>)}
  </select></label>
    {!result && <Loading />}
    {result?.error !== undefined && <ErrorNotice error={result.error} reload={reload} />}
    {(page > 1 || result?.value?.hasMore) && <Pager page={page} more={!!result?.value?.hasMore} onPage={setPage} />}
  </>
}

export function PaymentForm({ access, invoiceId, customerId }: { access: Access; invoiceId: string; customerId: string }) {
  const [selected, setSelected] = useState(invoiceId)
  const [amount, setAmount] = useState('')
  const [date, setDate] = useState(today)
  const [method, setMethod] = useState('BankTransfer')
  const [reference, setReference] = useState('')
  const [notes, setNotes] = useState('')
  const [invalid, setInvalid] = useState<Record<string, string>>({})
  const [confirmation, setConfirmation] = useState<{ body: PaymentInput; balance: string; number: string }>()
  const [receipt, setReceipt] = useState<Payment>()
  const [checking, setChecking] = useState(false)
  const action = useAction(access.denied)
  const { result: detail } = useQuery<InvoiceDetail>(uuid.test(selected) && access.can('invoices.read') ? `/invoices/${selected}` : null, access.denied)
  const invoice = detail?.value?.invoice
  const { result: summary, reload } = useQuery<PaymentSummary>(
    invoice?.status === 'Validated' && access.can('payments.read') ? `/invoices/${invoice.id}/payment-summary` : null, access.denied)
  let pending = false
  try { pending = pendingPayment(access.scope) !== null } catch { pending = true }
  const available = access.can('payments.create') && access.can('payments.read') && access.can('invoices.read')
  function checkInput(balance: string): PaymentInput | null {
    const errors: Record<string, string> = {}
    const parsed = paymentAmount(amount)
    const due = cents(balance)
    if (parsed.error) errors.amount = parsed.error
    else if (!due || parsed.minor! > due) errors.amount = 'Montant supérieur au reste à payer confirmé.'
    else if (!access.partial && parsed.minor! !== due) errors.amount = 'Seul le règlement du solde total est autorisé.'
    if (!invoice || invoice.status !== 'Validated' || (customerId && invoice.customerId !== customerId))
      errors.invoice = 'Sélectionnez une facture validée de ce client.'
    if (!invoice || !validPaymentDate(date, invoice.invoiceDate)) errors.date = 'Date invalide : du jour de facture au 31/12/2099.'
    if (invalidText(reference, 100)) errors.reference = 'Référence : 100 caractères maximum, sans caractère de contrôle.'
    if (invalidText(notes, 500)) errors.notes = 'Notes : 500 caractères maximum, sans caractère de contrôle.'
    setInvalid(errors)
    return Object.keys(errors).length ? null : {
      amount: parsed.value!, currency: 'MAD', paymentDate: date, paymentMethod: method,
      externalReference: clean(reference), notes: clean(notes),
    }
  }
  async function prepare(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending || checking || action.busy || !invoice || !available) return
    setChecking(true)
    try {
      const fresh = await api<PaymentSummary>(`/invoices/${invoice.id}/payment-summary`)
      const body = checkInput(fresh.outstandingBalance)
      reload()
      if (body) setConfirmation({ body, balance: fresh.outstandingBalance, number: invoice.invoiceNumber ?? '' })
    } catch (error) {
      setInvalid({ server: error instanceof ApiError && error.status === 409 ?
        'La facture a changé. Actualisez le solde.' : 'Impossible de vérifier le solde. Réessayez après rétablissement.' })
    } finally { setChecking(false) }
  }
  if (!available) return <><Heading context="Trésorerie" title="Enregistrer un règlement" />
    <p role="alert">La saisie dans le navigateur exige la lecture des factures et des règlements ainsi que le droit de création et l’accès commercial effectif. Aucun règlement à l’aveugle n’est proposé.</p></>
  return <><a href={invoice ? `#/invoices/${invoice.id}` : '#/payments'}>← Factures et règlements</a>
    <Heading context="Trésorerie" title="Enregistrer un règlement" />
    {pending && <p role="alert" className="biz-notice">Une demande de règlement est en attente.
      <a href="#/payments/recovery"> Vérifier la reprise avec la même clé</a> avant une nouvelle saisie.</p>}
    {receipt ? <section><p role="status">Règlement confirmé par le serveur : {mad(receipt.amount)}.</p>
      {access.can('payments.read') && <a href={`#/payments/${receipt.id}`}>Consulter le règlement</a>}
      {invoice && <a href={`#/invoices/${invoice.id}`}> Revoir le solde et l’historique</a>}</section> :
      <section><form className="biz-form" aria-label="Saisie du règlement" onSubmit={event => { void prepare(event) }} noValidate>
        <InvoiceSelector access={access} customerId={uuid.test(customerId) ? customerId : ''} selected={selected}
          choose={value => { setSelected(value); setConfirmation(undefined); setAmount('') }} />
        {invalid.invoice && <p role="alert">{invalid.invoice}</p>}
        {detail?.error !== undefined && <ErrorNotice error={detail.error} />}
        {invoice?.status === 'Draft' && <p role="alert">Un brouillon ne peut pas recevoir de règlement.</p>}
        {!summary && invoice?.status === 'Validated' && <Loading />}
        {summary?.error !== undefined && <ErrorNotice error={summary.error} reload={reload} />}
        {summary?.value && <div className="biz-wide"><PaymentTotals summary={summary.value} /></div>}
        {invoice?.status === 'Validated' && <p className="biz-wide">Facture : {invoice.invoiceNumber}</p>}
        <label>Montant (MAD) *<input name="amount" inputMode="decimal" maxLength={22} value={amount}
          aria-invalid={!!invalid.amount} onChange={event => { setAmount(event.target.value); setConfirmation(undefined) }} /></label>
        <label>Devise<input value="MAD" readOnly aria-label="Devise" /></label>
        <label>Date du règlement *<input type="date" min={invoice?.invoiceDate ?? '2000-01-01'} max="2099-12-31"
          value={date} onChange={event => { setDate(event.target.value); setConfirmation(undefined) }} /></label>
        <label>Mode de règlement<select value={method} onChange={event => { setMethod(event.target.value); setConfirmation(undefined) }}>
          {methods.map(([code, label]) => <option value={code} key={code}>{label}</option>)}</select></label>
        <label>Référence externe<input value={reference} maxLength={100}
          onChange={event => { setReference(event.target.value); setConfirmation(undefined) }} /></label>
        <label>Notes<textarea value={notes} maxLength={500} rows={3}
          onChange={event => { setNotes(event.target.value); setConfirmation(undefined) }} /></label>
        {Object.entries(invalid).map(([field, error]) => <p role="alert" className="biz-field-error" key={field}>{error}</p>)}
        <div className="biz-actions biz-wide">
          {summary?.value && cents(summary.value.outstandingBalance)! > 0n && <button type="button"
            disabled={pending || !access.can('payments.create')} onClick={() => { setAmount(summary.value!.outstandingBalance.replace('.', ',')); setConfirmation(undefined) }}>
            Régler le solde total</button>}
          <button className="biz-primary" disabled={pending || checking || action.busy || !summary?.value ||
            invoice?.status !== 'Validated' || cents(summary?.value.outstandingBalance ?? '') === 0n}>
            {checking ? 'Vérification du solde…' : 'Vérifier et confirmer'}
          </button>
        </div>
      </form>
      {confirmation && <div role="group" aria-label="Confirmer le règlement" className="biz-notice">
        <h2>Confirmer le règlement</h2>
        <p>Facture {confirmation.number} · {mad(confirmation.body.amount)} · MAD · {methodName(confirmation.body.paymentMethod)}</p>
        <p>Reste à payer confirmé : {mad(confirmation.balance)}.</p>
        <p>Ce règlement est définitif : il ne pourra être ni modifié ni supprimé.</p>
        <button className="biz-primary" type="button" disabled={action.busy || pending || !access.can('payments.create')}
          onClick={() => {
            const body = confirmation.body
            setConfirmation(undefined)
            void action.run(() => sendPayment(access.scope, selected, body), payment => {
              setReceipt(payment)
              reload()
            })
          }}>Enregistrer définitivement</button>{' '}
        <button type="button" disabled={action.busy} onClick={() => setConfirmation(undefined)}>Annuler</button>
      </div>}
      {action.error !== undefined && <><PaymentError error={action.error} reload={reload} />
        {(pending || action.error instanceof PaymentPendingConflict) &&
          <p><a href="#/payments/recovery">Vérifier le règlement incertain</a></p>}</>}
    </section>}
  </>
}

export function PaymentRecovery({ access }: { access: Access }) {
  const action = useAction(access.denied)
  const [resolved, setResolved] = useState<Payment>()
  let pending: ReturnType<typeof pendingPayment> = null
  let corrupt = false
  try { pending = pendingPayment(access.scope) } catch { corrupt = true }
  const body = pending?.body
  const allowed = access.can('payments.create') && access.can('payments.read') && access.can('invoices.read')
  const { result: summary, reload } = useQuery<PaymentSummary>(pending && allowed ?
    `/invoices/${pending.invoiceId}/payment-summary` : null, access.denied)
  const { result: invoice } = useQuery<InvoiceDetail>(pending && allowed ? `/invoices/${pending.invoiceId}` : null, access.denied)
  if (corrupt) return <><Heading context="Trésorerie" title="Reprise de règlement" />
    <p role="alert">Données de reprise invalides. Faites vérifier l’historique par un opérateur ; n’enregistrez pas une nouvelle demande.</p></>
  return <><a href="#/payments">← Règlements</a><Heading context="Trésorerie" title="Reprise de règlement" />
    {pending ? <section><p role="status">Résultat non confirmé : la demande a pu être enregistrée. Aucune nouvelle clé ne sera créée.</p>
      {invoice?.value && <p>Facture {invoice.value.invoice.invoiceNumber}</p>}
      {allowed && body && <p>Demande initiale : {mad(body.amount)} · {methodName(body.paymentMethod)} · {dateLabel(body.paymentDate)}.</p>}
      {!allowed && <p role="alert">Vos droits ou fonctionnalités ne permettent pas de reprendre ce règlement. Contactez un opérateur autorisé.</p>}
      {allowed && !body && <p role="alert">La demande initiale n’est pas disponible dans cet onglet. Faites vérifier l’historique par un opérateur ; n’enregistrez pas une nouvelle demande.</p>}
      {allowed && (!summary ? <Loading /> : summary.error ? <ErrorNotice error={summary.error} reload={reload} /> :
        summary.value && <PaymentTotals summary={summary.value} />)}
      {allowed && body && summary?.value && invoice?.value && <button className="biz-primary" type="button" disabled={action.busy}
        onClick={() => void action.run(() => sendPayment(access.scope, pending.invoiceId, body, true), payment => {
          setResolved(payment)
          reload()
        })}>Reprendre explicitement avec la clé d’origine</button>}
      {action.error !== undefined && <PaymentError error={action.error} reload={reload} />}
    </section> : resolved ? <section><p role="status">Règlement confirmé : {mad(resolved.amount)}.</p>
      <a href={`#/payments/${resolved.id}`}>Voir le règlement</a></section> :
      <p>Aucun règlement en attente pour cette entreprise et ce compte.</p>}
  </>
}
