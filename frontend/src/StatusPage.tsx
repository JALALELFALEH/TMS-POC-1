import { useEffect, useState } from 'react'

type DatabaseStatus = 'Available' | 'Unavailable' | 'Unknown'
type Connections = { api: 'Available' | 'Unavailable'; database: DatabaseStatus }
type Status = Connections['api'] | DatabaseStatus | 'Checking'

async function readStatus(path: string, signal: AbortSignal) {
  const response = await fetch(path, { cache: 'no-store', signal })
  const body: unknown = await response.json()
  const status = typeof body === 'object' && body !== null && 'status' in body
    ? body.status
    : undefined
  return { code: response.status, status }
}

async function checkConnections(signal: AbortSignal): Promise<Connections> {
  const [api, database] = await Promise.allSettled([
    readStatus('/api/v1/system/status', signal),
    readStatus('/health/ready', signal),
  ])

  if (api.status !== 'fulfilled' || api.value.code !== 200 || api.value.status !== 'ok') {
    return { api: 'Unavailable', database: 'Unknown' }
  }

  if (database.status === 'fulfilled') {
    const { code, status } = database.value
    if (code === 200 && status === 'healthy') {
      return { api: 'Available', database: 'Available' }
    }
    if (code === 503 && status === 'unhealthy') {
      return { api: 'Available', database: 'Unavailable' }
    }
  }

  return { api: 'Available', database: 'Unknown' }
}

function StatusRow({ label, status }: { label: string; status: Status }) {
  return (
    <div className="status-row">
      <dt>{label}</dt>
      <dd className="status-badge" data-status={status}>{status}</dd>
    </div>
  )
}

function StatusPage() {
  const [attempt, setAttempt] = useState(0)
  const [connections, setConnections] = useState<Connections | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    const signal = AbortSignal.any([abort.signal, AbortSignal.timeout(5000)])

    void checkConnections(signal).then((result) => {
      if (!abort.signal.aborted) {
        setConnections(result)
      }
    })

    return () => abort.abort()
  }, [attempt])

  const loading = connections === null
  const hasError = !loading && (connections.api === 'Unavailable' || connections.database !== 'Available')
  let message = 'Both services responded successfully.'
  if (loading) {
    message = 'Checking connections…'
  } else if (connections.api === 'Unavailable') {
    message = 'The backend did not respond. PostgreSQL status could not be verified.'
  } else if (connections.database === 'Unavailable') {
    message = 'The backend responded but could not reach PostgreSQL.'
  } else if (connections.database === 'Unknown') {
    message = 'The PostgreSQL readiness response could not be verified.'
  }

  return (
    <main className="page" id="app-content" tabIndex={-1} lang="en">
      <header>
        <p className="eyebrow">Local environment</p>
        <h1>TMS-PRO POC-01</h1>
        <p className="intro">Check the backend and its PostgreSQL connection.</p>
      </header>

      <section className="status-panel" aria-labelledby="connections-heading">
        <h2 id="connections-heading">Service connections</h2>
        <dl>
          <StatusRow label="Backend API" status={connections?.api ?? 'Checking'} />
          <StatusRow label="PostgreSQL" status={connections?.database ?? 'Checking'} />
        </dl>
        <p className="feedback" data-error={hasError} role="status">{message}</p>
        <button
          type="button"
          disabled={loading}
          onClick={() => {
            setConnections(null)
            setAttempt((previous) => previous + 1)
          }}
        >
          Retry connection
        </button>
      </section>
    </main>
  )
}

export default StatusPage
