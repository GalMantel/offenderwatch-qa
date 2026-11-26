// TM-06: data the scenarios created on the target environments, attributed to the run and
// scenario that created it, and the "Clean test data" action.
import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, ApiError, type CleanupReport, type CleanupStatus, type Environment, type TestData as Row } from '../api'
import { fmtDateTime, plural } from '../format'
import { useResync, useRunsFeed } from '../live'

const STATUS_LABEL: Record<CleanupStatus, string> = {
  Pending: 'On the environment',
  Deleted: 'Deleted',
  AlreadyGone: 'Already gone',
  Blocked: 'Cannot be deleted',
  Failed: 'Clean-up failed',
}

export function TestData() {
  const [rows, setRows] = useState<Row[] | null>(null)
  const [envs, setEnvs] = useState<Environment[]>([])
  const [envId, setEnvId] = useState<number | ''>('')
  const [status, setStatus] = useState<CleanupStatus | ''>('')

  const load = useCallback(() => {
    api.testData({ environmentId: envId === '' ? undefined : envId, status: status === '' ? undefined : status })
      .then(setRows).catch(() => setRows([]))
    api.environments(true).then(setEnvs).catch(() => {})
  }, [envId, status])
  useEffect(load, [load])
  useResync(load)
  useRunsFeed((run) => { if (run.status !== 'Running') load() })

  const offenders = rows?.filter((r) => r.kind === 'Offender').length ?? 0
  const locations = (rows?.length ?? 0) - offenders

  return (
    <div className="page">
      <header className="page-head">
        <h1>Test data</h1>
        <p className="muted">
          Every offender and location point a scenario created through the API, recorded the moment it was created,
          with the run and scenario that created it.
        </p>
      </header>

      <CleanPanel environments={envs.filter((e) => !e.isArchived)} onDone={load} />

      <section className="card">
        <div className="toolbar">
          <label>Environment{' '}
            <select value={envId} onChange={(e) => setEnvId(e.target.value === '' ? '' : Number(e.target.value))}>
              <option value="">All</option>
              {envs.map((e) => <option key={e.id} value={e.id}>{e.name}{e.isArchived ? ' (archived)' : ''}</option>)}
            </select>
          </label>
          <label>Status{' '}
            <select value={status} onChange={(e) => setStatus(e.target.value as CleanupStatus | '')}>
              <option value="">All</option>
              {Object.entries(STATUS_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </select>
          </label>
          {rows && <span className="muted">{rows.length} records: {offenders} offenders, {locations} location points</span>}
        </div>
        {!rows ? <p className="muted">Loading…</p> : rows.length === 0 ? <p className="muted">Nothing here.</p> : (
          <table className="table compact">
            <thead><tr><th>Kind</th><th>Record on the environment</th><th>Environment</th><th>Created by</th><th>Created</th><th>Clean-up</th></tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td>{r.kind === 'Offender' ? 'Offender' : 'Location point'}</td>
                  <td className="mono">{r.kind === 'Location'
                    ? <>point of offender {r.parentExternalId}<div className="sub">{r.externalId.split('@')[1] ?? r.externalId}</div></>
                    : `offender ${r.externalId}`}</td>
                  <td>{r.environmentName}</td>
                  <td><Link to={`/runs/${r.runId}`}>run #{r.runId}</Link>{r.scenarioName && <div className="sub">{r.scenarioName}</div>}</td>
                  <td>{fmtDateTime(r.createdAt)}</td>
                  <td><CleanupBadge status={r.cleanupStatus} />{r.cleanupNote && <div className="sub">{r.cleanupNote}</div>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  )
}

function CleanupBadge({ status }: { status: CleanupStatus }) {
  const [tone, icon] = ({
    Pending: ['info', '●'], Deleted: ['good', '✓'], AlreadyGone: ['neutral', '✓'], Blocked: ['warning', '◆'], Failed: ['critical', '✕'],
  } as const)[status]
  return <span className={`badge tone-${tone}`}><span className="badge-icon" aria-hidden="true">{icon}</span>{STATUS_LABEL[status]}</span>
}

function CleanPanel({ environments, onDone }: { environments: Environment[]; onDone: () => void }) {
  const [picked, setPicked] = useState<number | null>(null)
  const [busy, setBusy] = useState(false)
  const [report, setReport] = useState<CleanupReport | null>(null)
  const [error, setError] = useState<string | null>(null)
  const fallback: Environment | undefined = environments.find((e) => e.isDefault) ?? environments[0]
  const envId = picked ?? fallback?.id ?? null
  const env = environments.find((e) => e.id === envId)

  const clean = async () => {
    if (!env) return
    if (!confirm(`Delete the test data that runs created on "${env.name}"?\n\nOnly records the platform registered are touched. Seeded offenders 1–11 are never deleted.`)) return
    setBusy(true); setError(null); setReport(null)
    try { setReport(await api.cleanTestData(env.id)); onDone() }
    catch (e) { setError(e instanceof ApiError ? e.message : String(e)) }
    finally { setBusy(false) }
  }

  if (environments.length === 0) return null
  return (
    <section className="card">
      <h2>Clean test data</h2>
      <p className="muted">
        Deletes what runs created on the environment, through the application's own API, so the next run starts clean.
        It works only from the records below, never by searching the application, and the seeded offenders (1–11) are
        protected twice: they are never selected, and the delete call refuses them. Not possible while a run executes there.
      </p>
      <div className="form-row">
        <label>Environment
          <select value={envId ?? ''} onChange={(e) => setPicked(Number(e.target.value))}>
            {environments.map((e) => <option key={e.id} value={e.id}>{e.name}</option>)}
          </select>
        </label>
        <button className="danger" onClick={clean} disabled={busy || !env}>{busy ? 'Cleaning…' : 'Clean test data'}</button>
      </div>
      {error && <p className="error">{error}</p>}
      {report && (
        <div className="notice" role="status">
          <b>{report.environmentName}:</b> {plural(report.processed, 'record')} processed.{' '}
          {report.deleted} deleted, {report.alreadyGone} already gone,{' '}
          {report.blocked} cannot be deleted{report.blocked > 0 && ' (location points kept by BUG-10, or protected seed data)'},{' '}
          {report.failed} failed{report.failed > 0 && ': they are tried again next time'}.
        </div>
      )}
    </section>
  )
}
