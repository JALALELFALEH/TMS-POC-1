import type { ReactNode } from 'react'
import { errorText } from './requests'

export function Loading() { return <p role="status">Chargement…</p> }
export function ErrorNotice({ error, reload }: { error: unknown; reload?: () => void }) {
  return <div className="biz-notice" role="alert"><p>{errorText(error)}</p>
    {reload && <button type="button" onClick={reload}>Actualiser les données</button>}</div>
}
export function Pager({ page, more, onPage }: { page: number; more: boolean; onPage: (page: number) => void }) {
  return <nav className="biz-pager" aria-label="Pagination">
    <button type="button" disabled={page <= 1} onClick={() => onPage(page - 1)}>Précédente</button>
    <span>Page {page}</span>
    <button type="button" disabled={!more || page >= 10_000} onClick={() => onPage(page + 1)}>Suivante</button>
  </nav>
}
export function Heading({ context, title, actions }: { context: string; title: string; actions?: ReactNode }) {
  return <header className="biz-heading">
    <div><p>{context}</p><h1>{title}</h1></div>
    {actions && <div className="biz-actions">{actions}</div>}
  </header>
}
export function Badge({ good, children }: { good: boolean; children: ReactNode }) {
  return <span className={`biz-badge${good ? ' biz-badge-good' : ''}`}>{children}</span>
}
