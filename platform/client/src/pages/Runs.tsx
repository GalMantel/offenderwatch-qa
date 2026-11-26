// TM-02: every run, newest first, updated live; and the place to start one.
import { useCallback, useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, ApiError, type Environment, type RunSummary } from '../api'
import { RunStatusBadge } from '../components/Badges'
import { TotalsInline } from '../components/Totals'
import { fmtDateTime, fmtDuration } from '../format'
import { useNow, useResync, useRunsFeed } from '../live'

export function Runs() {
  const [runs, setRuns] = useState<RunSummary[] | null>(null)
  const [envs, setEnvs] = useState<Environment[]>([])
  const [envFilter, setEnvFilter] = useState<number | ''>('')
  const [error, setError] = useState<string | null>(null)

  const load = useCallback(() => {
    api.runs(envFilter === '' ? undefined : envFilter, 200).then(setRuns).catch((e: Error) => setError(e.message))
    api.environments(true).then(setEnvs).catch(() => {})
  }, [envFilter])
  useEffect(load, [load])
  useResync(load)
  useRunsFeed((run) => {
    if (envFilter !== '' && run.environmentId !== envFilter) return
    setRuns((list) => {
      if (!list) return list
      const i = list.findIndex((r) => r.id === run.id)
      if (i === -1) return [run, ...list]
      const copy = list.slice()
      copy[i] = run
      return copy
    })
  })

  const anyRunning = !!runs?.some((r) => r.status === 'Running' || r.status === 'Queued')
  // Only a run the platform started blocks a new one (the server's rule); external runners don't.
  const platformBusy = !!runs?.some((r) => (r.status === 'Running' || r.status === 'Queued') && r.trigger !== 'Api')
  const now = useNow(1000, anyRunning)

  return (
    <div className="page">
      <header className="page-head">
        <h1>Runs</h1>
      </header>
      <StartRun environments={envs.filter((e) => !e.isArchived)} busy={platformBusy} />

      <section className="card">
        <div className="toolbar">
          <label>Environment{' '}
            <select value={envFilter} onChange={(e) => setEnvFilter(e.target.value === '' ? '' : Number(e.target.value))}>
              <option value="">All</option>
              {envs.map((e) => <option key={e.id} value={e.id}>{e.name}{e.isArchived ? ' (archived)' : ''}</option>)}
            </select>
          </label>
          <span className="legend-inline muted">
            <span className="tone-text-good">✓ passed</span> · <span className="tone-text-critical">✕ unexpected failures</span> ·{' '}
            <span className="tone-text-warning">◆ known bugs</span> · – skipped · ○ not run
          </span>
        </div>
        {error && <p className="error">{error}</p>}
        {!runs ? <p className="muted">Loading…</p> : runs.length === 0 ? <p className="muted">No runs yet.</p> : (
          <table className="table">
            <thead>
              <tr><th>Run</th><th>Environment</th><th>Status</th><th>Trigger</th><th>Started</th><th>Ended</th><th className="num">Duration</th><th>Results</th><th /></tr>
            </thead>
            <tbody>
              {runs.map((r) => {
                const live = r.status === 'Running' && r.startedAt ? Math.max(0, now - new Date(r.startedAt).getTime()) : null
                return (
                  <tr key={r.id}>
                    <td><Link to={`/runs/${r.id}`}><b>#{r.id}</b></Link></td>
                    <td>{r.environmentName}<div className="sub mono">{r.baseUrl}</div></td>
                    <td><RunStatusBadge status={r.status} reason={r.statusReason} />
                      {r.statusReason && <div className="sub">{r.statusReason}</div>}</td>
                    <td>{r.trigger === 'Api' ? 'External runner' : r.trigger}</td>
                    <td>{fmtDateTime(r.startedAt ?? r.createdAt)}</td>
                    <td>{fmtDateTime(r.finishedAt)}</td>
                    <td className="num">{fmtDuration(live ?? r.durationMs)}</td>
                    <td><TotalsInline t={r.totals} /></td>
                    <td>{r.status !== 'Running' && r.status !== 'Queued' && <Link to={`/compare?head=${r.id}`} title="Compare with the previous run on this environment">Compare</Link>}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        )}
      </section>
    </div>
  )
}

function StartRun({ environments, busy }: { environments: Environment[]; busy: boolean }) {
  const navigate = useNavigate()
  const [picked, setEnvId] = useState<number | null>(null)
  const [scope, setScope] = useState('')
  const [starting, setStarting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // Until the user picks one, the default environment is selected.
  const fallback: Environment | undefined = environments.find((e) => e.isDefault) ?? environments[0]
  const envId: number | null = picked ?? fallback?.id ?? null

  const start = async () => {
    setStarting(true)
    setError(null)
    try {
      const run = await api.launch({ environmentId: envId ?? undefined, marker: scope || undefined })
      navigate(`/runs/${run.id}`)
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e))
    } finally {
      setStarting(false)
    }
  }

  if (environments.length === 0)
    return <section className="card"><p>Add an environment first: <Link to="/environments">Environments</Link>.</p></section>

  const chosen = environments.find((e) => e.id === envId)
  return (
    <section className="card start-run">
      <h2>Start a run</h2>
      <div className="form-row">
        <label>Environment
          <select value={envId ?? ''} onChange={(e) => setEnvId(Number(e.target.value))}>
            {environments.map((e) => <option key={e.id} value={e.id}>{e.name}{e.isDefault ? ' (default)' : ''}</option>)}
          </select>
        </label>
        <label>Scope
          <select value={scope} onChange={(e) => setScope(e.target.value)}>
            <option value="">Full suite (API + UI)</option>
            <option value="api">API tests only</option>
            <option value="ui">UI tests only</option>
          </select>
        </label>
        <button className="primary" onClick={start} disabled={starting || busy || envId === null}>
          {starting ? 'Starting…' : '▶ Start run'}
        </button>
      </div>
      {chosen && <p className="sub">Runs <code>pytest --base-url {chosen.baseUrl}</code></p>}
      {busy && <p className="sub">A run is in progress. One run at a time: the suite compares totals before and after actions, so parallel runs would disturb each other.</p>}
      {error && <p className="error">{error}</p>}
    </section>
  )
}
