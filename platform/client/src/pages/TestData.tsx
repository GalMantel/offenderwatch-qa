// TM-06: data the scenarios created on the target environments, attributed to the run and
// scenario that created it.
import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, type CleanupStatus, type Environment, type TestData as Row } from '../api'
import { fmtDateTime } from '../format'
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
  const [status, setStatus] = useState<CleanupStatus | ''>('Pending')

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
          with the run and scenario that created it. Seeded data (offenders 1–11) is never listed or touched.
        </p>
      </header>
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
            <thead><tr><th>Kind</th><th>Id on the environment</th><th>Environment</th><th>Created by</th><th>Created</th><th>Status</th></tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td>{r.kind === 'Offender' ? 'Offender' : 'Location point'}</td>
                  <td className="mono">{r.kind === 'Location' ? `point of offender ${r.parentExternalId}` : `offender ${r.externalId}`}</td>
                  <td>{r.environmentName}</td>
                  <td><Link to={`/runs/${r.runId}`}>run #{r.runId}</Link>{r.scenarioName && <div className="sub">{r.scenarioName}</div>}</td>
                  <td>{fmtDateTime(r.createdAt)}</td>
                  <td>{STATUS_LABEL[r.cleanupStatus]}{r.cleanupNote && <div className="sub">{r.cleanupNote}</div>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  )
}
