import { useCallback, useEffect, useState } from 'react'
import type { Session } from '../accessApi'
import { CustomerCreate, CustomerDetails, CustomerList, type Access } from './Customers'
import { InvoiceCreate, InvoiceDetails, InvoiceList, InvoiceRecovery } from './Invoices'
import { PaymentDetails, PaymentForm, PaymentList, PaymentRecovery } from './Payments'
import type { Feature } from './contracts'
import { ErrorNotice } from './shared'
import { useQuery, type Denied } from './requests'
import './business.css'

export function BusinessArea({ session, route, refresh, onExpired, shellRefresh, accessRevision }: {
  session: Session; route: string; refresh: () => Promise<void>; onExpired: Denied; shellRefresh: boolean; accessRevision: number
}) {
  const { result, reload, revalidate } = useQuery<Feature[]>(session.tenant ? '/tenant/features' : null)
  const [revoked, setRevoked] = useState(false)
  const denied = useCallback<Denied>(error => {
    if (error.status === 401) { onExpired(error); return }
    setRevoked(true)
    reload()
    void refresh()
  }, [onExpired, refresh, reload])
  useEffect(() => {
    function check() { revalidate(); if (!shellRefresh) void refresh() }
    window.addEventListener('focus', check)
    return () => window.removeEventListener('focus', check)
  }, [revalidate, refresh, shellRefresh])
  useEffect(() => { if (accessRevision) revalidate() }, [accessRevision, revalidate])
  if (!session.tenant) return <section className="biz"><h1>Accès aux données de l’entreprise</h1><p>Sélectionnez une entreprise autorisée.</p></section>
  const invoicing = result?.value?.some(feature => feature.code === 'INVOICING' && feature.effective && feature.isImplemented) ?? false
  const payments = result?.value?.some(feature => feature.code === 'PAYMENTS' && feature.effective && feature.isImplemented) ?? false
  const partial = result?.value?.some(feature => feature.code === 'PARTIAL_PAYMENTS' && feature.effective && feature.isImplemented) ?? false
  function can(permission: string) {
    return session.permissions.includes(permission) &&
      (!['invoices.create', 'invoices.update', 'invoices.validate'].includes(permission) || invoicing) &&
      (permission !== 'payments.create' || payments)
  }
  const access: Access = { scope: { actor: session.id, tenant: session.tenant.id }, can, denied, partial,
    approval: result?.value?.find(feature => feature.code === 'INVOICE_APPROVAL' && feature.isImplemented) }
  const [path, search = ''] = route.split('?')
  const [, , id] = path.split('/')
  const customerId = new URLSearchParams(search).get('customerId') ?? ''
  const restricted = <section><h1>Accès refusé</h1><p>Vous ne disposez pas des droits nécessaires pour cette action.</p></section>
  let view
  if (path.startsWith('#/payments')) {
    if (id === 'recovery') view = <PaymentRecovery access={access} />
    else if (id === 'new') view = !result && session.permissions.includes('payments.create') ?
      <p role="status">Vérification de l’accès aux règlements…</p> :
      can('payments.create') ? <PaymentForm access={access} invoiceId={new URLSearchParams(search).get('invoiceId') ?? ''} customerId={customerId} /> : restricted
    else if (!can('payments.read')) view = restricted
    else view = id ? <PaymentDetails access={access} id={id} /> : <PaymentList access={access} />
  } else if (path.startsWith('#/clients')) {
    if (id === 'new') view = can('clients.create') ? <CustomerCreate access={access} /> : restricted
    else if (!can('clients.read')) view = restricted
    else view = id ? <CustomerDetails access={access} id={encodeURIComponent(id)} /> : <CustomerList {...access} />
  } else if (id === 'recovery') {
    view = <InvoiceRecovery access={access} />
  } else if (id === 'new') {
    view = !result && session.permissions.includes('invoices.create') ?
      <p role="status">Vérification de l’accès à la facturation…</p> :
      can('invoices.create') ? <InvoiceCreate access={access} customerId={customerId} /> : restricted
  } else if (!can('invoices.read')) {
    view = restricted
  } else {
    view = id ? <InvoiceDetails access={access} id={encodeURIComponent(id)} /> : <InvoiceList access={access} customerId={customerId} />
  }
  return <div className="biz" lang="fr">
    {revoked && <p className="biz-notice" role="status">Vos autorisations ou accès commerciaux ont été actualisés.</p>}
    {result?.error !== undefined && <ErrorNotice error={result.error} reload={reload} />}
    {view}
  </div>
}
