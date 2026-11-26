// TM-07: the landing page. Built to replace the static Part 4 dashboard as the source of the
// go / no-go verdict: per environment the verdict and the run it is based on, the pass-rate
// trend, and the tests failing now with how long each has been failing.
import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, type Dashboard as DashboardData, type EnvironmentOverview } from '../api'
import { DecisionBadge, FlakyBadge, LayerTag, OutcomeBadge, RunStatusBadge } from '../components/Badges'
import { TrendChart } from '../components/TrendChart'
import { fmtAge, fmtDateTime, fmtShort, plural } from '../format'
import { useResync, useRunsFeed } from '../live'

export function Dashboard() {
  const [data, setData] = useState<DashboardData | null>(null)
  const [error, setError] = useState<string | null>(null)
  const timer = useRef<number | undefined>(undefined)

  const load = useCallback(() => {
    api.dashboard().then((d) => { setData(d); setError(null) }).catch((e: Error) => setError(e.message))
  }, [])
  useEffect(load, [load])
  useResync(load)
  // Any run change can change a verdict; reload at most once a second while runs report.
  useRunsFeed(() => {
    window.clearTimeout(timer.current)
    timer.current = window.setTimeout(load, 1000)
  })

  if (error && !data) return <p className="error">Could not load the dashboard: {error}</p>
  if (!data) return <p className="muted">Loading…</p>

  const envIds = data.environments.map((e) => e.environmentId)
  return (
    <div className="page">
      <header className="page-head">
        <h1>Testing status</h1>
        <p className="muted">Updated {fmtDateTime(data.generatedAt)}. Refreshes by itself while runs report.</p>
      </header>

      {data.environments.length === 0 ? (
        <section className="card">
          <p>No environments yet. <Link to="/environments">Add the environment</Link> you want to test, then start a run.</p>
        </section>
      ) : (
        <div className="env-grid">
          {data.environments.map((e) => <EnvironmentCard key={e.environmentId} env={e} />)}
        </div>
      )}

      <section className="card">
        <h2>Pass rate across runs</h2>
        <TrendChart points={data.trend} environmentIds={envIds} />
      </section>

      <section className="card">
        <h2>Failing now {data.currentlyFailing.length > 0 && <span className="count">{data.currentlyFailing.length}</span>}</h2>
        <p className="muted">Tests whose latest result was an <b>unexpected</b> failure. Known-bug failures are expected and not listed here.</p>
        {data.currentlyFailing.length === 0 ? (
          <p className="all-clear"><span aria-hidden="true">✓</span> No test is failing unexpectedly.</p>
        ) : (
          <table className="table">
            <thead><tr><th>Test</th><th>Environment</th><th>Result</th><th>Failing since</th><th>Last passed</th><th>Message</th></tr></thead>
            <tbody>
              {data.currentlyFailing.map((f) => (
                <tr key={`${f.testCaseId}-${f.environmentId}`}>
                  <td>
                    <Link to={`/tests/${f.testCaseId}?env=${f.environmentId}`}>{f.name}</Link>
                    <div className="sub"><LayerTag layer={f.layer} /> {f.testCaseRefs} {f.requirements && `· ${f.requirements}`}</div>
                  </td>
                  <td>{f.environmentName}</td>
                  <td><OutcomeBadge outcome={f.outcome} bugRef={f.bugRef} /></td>
                  <td>
                    <b>{fmtAge(f.failingSince)}</b>
                    <div className="sub">since {fmtShort(f.failingSince)} (<Link to={`/runs/${f.failingSinceRunId}`}>run #{f.failingSinceRunId}</Link>), {plural(f.failingForRuns, 'run')}</div>
                  </td>
                  <td>{f.lastPassedRunId ? <>{fmtShort(f.lastPassedAt)} <div className="sub"><Link to={`/runs/${f.lastPassedRunId}`}>run #{f.lastPassedRunId}</Link></div></> : <span className="muted">never</span>}</td>
                  <td className="message"><Link to={`/runs/${f.latestRunId}?result=${f.latestResultId}`}>{f.failureMessage?.split('\n')[0] ?? 'Open the result'}</Link></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <section className="card">
        <h2>Flaky tests {data.flakyTests.length > 0 && <span className="count">{data.flakyTests.length}</span>}</h2>
        <p className="muted">Tests whose result changed at least twice between runs of the <b>same</b> test code, within their last 10 executions on an environment. Their failures may be timing, not the product.</p>
        {data.flakyTests.length === 0 ? (
          <p className="all-clear"><span aria-hidden="true">✓</span> No flaky test.</p>
        ) : (
          <table className="table compact">
            <thead><tr><th>Test</th><th>Environment</th><th className="num">Changes on the same code</th></tr></thead>
            <tbody>
              {data.flakyTests.map((f) => (
                <tr key={`${f.testCaseId}-${f.environmentId}`}>
                  <td><FlakyBadge flips={f.flips} considered={f.executionsConsidered} />{' '}
                    <Link to={`/tests/${f.testCaseId}?env=${f.environmentId}`}>{f.name}</Link> <LayerTag layer={f.layer} /></td>
                  <td>{f.environmentName}</td>
                  <td className="num">{f.flips} in the last {f.executionsConsidered} executions</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  )
}

function EnvironmentCard({ env }: { env: EnvironmentOverview }) {
  const v = env.verdict
  const latest = env.latestRun
  const running = latest && (latest.status === 'Running' || latest.status === 'Queued')
  return (
    <section className={`card verdict-card decision-${v.decision}`}>
      <header className="verdict-head">
        <div>
          <h2>{env.environmentName} {env.isDefault && <span className="tag">default</span>}</h2>
          <div className="sub mono">{env.baseUrl}</div>
        </div>
        <DecisionBadge decision={v.decision} />
      </header>
      {v.reasons.length > 1 ? (
        // Several reasons: a short headline plus the list, so nothing is said twice.
        <>
          <p className="verdict-summary"><b>Do not release:</b></p>
          <ul className="reasons">{v.reasons.map((r) => <li key={r}>{r}</li>)}</ul>
        </>
      ) : (
        <p className="verdict-summary">{v.summary}</p>
      )}
      {v.basedOnRunId && (
        <p className="sub">Based on <Link to={`/runs/${v.basedOnRunId}`}>run #{v.basedOnRunId}</Link>
          {env.latestFinishedRun && <> ({fmtShort(env.latestFinishedRun.finishedAt)})</>}.</p>
      )}
      {running && (
        <p className="running-note"><RunStatusBadge status={latest.status} />{' '}
          <Link to={`/runs/${latest.id}`}>Run #{latest.id}</Link> in progress: {latest.totals.total - latest.totals.pending} of {latest.totals.total} done.
        </p>
      )}
      {v.notes.length > 0 && (
        <details className="notes">
          <summary>{plural(v.notes.length, 'note')}</summary>
          <ul>{v.notes.map((n) => <li key={n}>{n}</li>)}</ul>
        </details>
      )}
    </section>
  )
}
