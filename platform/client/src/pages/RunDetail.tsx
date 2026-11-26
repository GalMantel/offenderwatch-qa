// TM-02 / TM-03 / TM-08: one run. While it executes, every scenario moves
// Queued → Running → result live; the console streams; Stop ends it. Afterwards (and for any
// past run) each scenario opens to its duration, failure message, stack trace and evidence.
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { api, ApiError, type Result, type RunDetail as RunDetailData, type RunSummary } from '../api'
import { LayerTag, OutcomeBadge, RunStatusBadge } from '../components/Badges'
import { EvidenceViewer } from '../components/EvidenceViewer'
import { TotalsTiles } from '../components/Totals'
import { fmtDateTime, fmtDuration } from '../format'
import { mergeResult, useNow, useResync, useRunFeed } from '../live'

const runRank = (s: RunSummary['status']) => (s === 'Queued' ? 0 : s === 'Running' ? 1 : 2)

/** A run never moves backwards either: a stale snapshot cannot undo a newer live state. */
function newerRun(current: RunSummary | null, next: RunSummary): RunSummary {
  if (!current || current.id !== next.id) return next
  return runRank(next.status) < runRank(current.status) ? current : next
}

type Filter = 'all' | 'attention' | 'known' | 'passed' | 'other'

const FILTERS: { key: Filter; label: string; match: (r: Result) => boolean }[] = [
  { key: 'all', label: 'All', match: () => true },
  { key: 'attention', label: 'Needs attention', match: (r) => r.outcome === 'Failed' || r.outcome === 'Error' || r.outcome === 'UnexpectedPass' },
  { key: 'known', label: 'Known bugs', match: (r) => r.outcome === 'ExpectedFail' },
  { key: 'passed', label: 'Passed', match: (r) => r.outcome === 'Passed' },
  { key: 'other', label: 'Skipped / not run / pending', match: (r) => r.status !== 'Finished' || r.outcome === 'Skipped' || r.outcome === 'NotRun' },
]

/** Remounts per run id, so no state of one run leaks into the next. */
export function RunDetail() {
  const id = Number(useParams().id)
  return <RunPage key={id} runId={id} />
}

function RunPage({ runId }: { runId: number }) {
  const [params, setParams] = useSearchParams()
  const openResult = params.get('result') ? Number(params.get('result')) : null

  const [run, setRun] = useState<RunSummary | null>(null)
  const [results, setResults] = useState<Result[]>([])
  const [consoleLines, setConsoleLines] = useState<string[]>([])
  const [error, setError] = useState<string | null>(null)
  const [filter, setFilter] = useState<Filter>('all')
  const [stopping, setStopping] = useState(false)

  // Snapshot from REST; live messages are merged on top and never move a result backwards.
  const load = useCallback(() => {
    api.run(runId).then((d: RunDetailData) => {
      setRun((current) => newerRun(current, d.run))
      setResults((current) => d.results.reduce(mergeResult, current))
      setError(null)
    }).catch((e: Error) => setError(e.message))
    api.console(runId).then((text) => setConsoleLines(text ? text.replace(/\n$/, '').split('\n') : [])).catch(() => {})
  }, [runId])
  useEffect(load, [load])
  useResync(load)
  useRunFeed(runId, {
    onRun: (r) => setRun((current) => newerRun(current, r)),
    onResult: (r) => setResults((list) => mergeResult(list, r)),
    onConsole: (line) => setConsoleLines((lines) => [...lines, line]),
  })

  const active = run?.status === 'Running' || run?.status === 'Queued'
  const now = useNow(1000, active)

  const stop = async () => {
    if (!confirm(`Stop run #${runId}? Scenarios that have not finished will be recorded as "Not run".`)) return
    setStopping(true)
    try { setRun(await api.stop(runId)) } catch (e) { setError(e instanceof ApiError ? e.message : String(e)) }
    finally { setStopping(false) }
  }

  const counts = useMemo(() => Object.fromEntries(FILTERS.map((f) => [f.key, results.filter(f.match).length])), [results])
  const shown = results.filter(FILTERS.find((f) => f.key === filter)!.match)

  if (error && !run) return <p className="error">{error}</p>
  if (!run) return <p className="muted">Loading…</p>

  const done = run.totals.total - run.totals.pending
  const elapsed = active && run.startedAt ? Math.max(0, now - new Date(run.startedAt).getTime()) : run.durationMs
  return (
    <div className="page">
      <header className="page-head run-head">
        <div>
          <p className="crumb"><Link to="/runs">Runs</Link> /</p>
          <h1>Run #{run.id} <RunStatusBadge status={run.status} reason={run.statusReason} /></h1>
          <p className="muted">
            {run.environmentName} · <span className="mono">{run.baseUrl}</span> · {run.trigger === 'Api' ? 'external runner' : run.trigger.toLowerCase()} trigger
          </p>
          <p className="muted">
            Started {fmtDateTime(run.startedAt ?? run.createdAt)}
            {run.finishedAt && <> · ended {fmtDateTime(run.finishedAt)}</>} · {fmtDuration(elapsed)}
          </p>
          {run.statusReason && <p className="reason">{run.statusReason}</p>}
        </div>
        {active ? (
          <button className="danger" onClick={stop} disabled={stopping}>{stopping ? 'Stopping…' : '⏹ Stop run'}</button>
        ) : (
          <Link className="button-link" to={`/compare?head=${run.id}`}>Compare with the previous run →</Link>
        )}
      </header>
      {error && <p className="error">{error}</p>}

      <TotalsTiles t={run.totals} />
      {run.totals.total > 0 && (
        <div className="progress" role="progressbar" aria-valuemin={0} aria-valuemax={run.totals.total} aria-valuenow={done}
          aria-label={`${done} of ${run.totals.total} scenarios finished`}>
          <div className="progress-bar" style={{ width: `${(done / run.totals.total) * 100}%` }} />
          <span className="progress-label">{done} of {run.totals.total} finished</span>
        </div>
      )}

      <section className="card">
        <div className="filters" role="tablist">
          {FILTERS.map((f) => (
            <button key={f.key} role="tab" aria-selected={filter === f.key}
              className={filter === f.key ? 'chip active' : 'chip'} onClick={() => setFilter(f.key)}>
              {f.label} <span className="count">{counts[f.key]}</span>
            </button>
          ))}
        </div>
        {results.length === 0 ? (
          <p className="muted">{active ? 'Waiting for the runner to report its scenarios…' : 'This run has no scenarios.'}</p>
        ) : (
          <table className="table results">
            <thead><tr><th>Result</th><th>Scenario</th><th>Covers</th><th className="num">Duration</th><th /></tr></thead>
            <tbody>
              {shown.map((r) => (
                <ResultRow key={r.id} r={r} open={openResult === r.id} now={now}
                  onToggle={() => setParams(openResult === r.id ? {} : { result: String(r.id) }, { replace: true })} />
              ))}
            </tbody>
          </table>
        )}
      </section>

      <ConsolePanel lines={consoleLines} active={active} trigger={run.trigger} />
    </div>
  )
}

function ResultRow({ r, open, onToggle, now }: { r: Result; open: boolean; onToggle: () => void; now: number }) {
  const ref = useRef<HTMLTableRowElement>(null)
  useEffect(() => { if (open) ref.current?.scrollIntoView({ block: 'center' }) }, [open])
  // The clock ticks once a second, so just after a start it can read slightly before it: clamp.
  const running = r.status === 'Running' && r.startedAt ? Math.max(0, now - new Date(r.startedAt).getTime()) : null
  return (
    <>
      <tr ref={ref} className={`result-row status-${r.status}${open ? ' open' : ''}`} onClick={onToggle}>
        <td><OutcomeBadge outcome={r.outcome} status={r.status} bugRef={r.bugRef} /></td>
        <td>
          <span className="scenario-name">{r.name}</span>
          {r.status === 'Finished' && r.failureMessage && r.outcome !== 'Passed' && (
            <div className="sub message">{r.failureMessage.split('\n')[0]}</div>
          )}
        </td>
        <td><LayerTag layer={r.layer} /> <span className="sub">{r.testCaseRefs} {r.requirements && `· ${r.requirements}`}</span></td>
        <td className="num">{fmtDuration(running ?? r.durationMs)}</td>
        <td className="expand" aria-hidden="true">{open ? '▾' : '▸'}</td>
      </tr>
      {open && (
        <tr className="result-detail">
          <td colSpan={5}>
            <div className="detail-grid">
              <dl>
                <dt>Scenario</dt><dd className="mono">{r.externalId}</dd>
                <dt>Started</dt><dd>{fmtDateTime(r.startedAt)}</dd>
                <dt>Finished</dt><dd>{fmtDateTime(r.finishedAt)}</dd>
                <dt>Duration</dt><dd>{fmtDuration(r.durationMs)}</dd>
                {r.bugRef && <><dt>Known bug</dt><dd>{r.bugRef}</dd></>}
              </dl>
              <Link className="link-button" to={`/tests/${r.testCaseId}`}>History of this test →</Link>
            </div>
            {r.failureMessage && (
              <>
                <h4>{r.outcome === 'Skipped' ? 'Reason' : 'Failure message'}</h4>
                <pre className="log failure">{r.failureMessage}</pre>
              </>
            )}
            {r.stackTrace && (
              <details>
                <summary>Stack trace</summary>
                <pre className="log">{r.stackTrace}</pre>
              </details>
            )}
            {r.status === 'Finished' ? <EvidenceViewer evidence={r.evidence} /> : <p className="muted">Evidence appears when the scenario finishes.</p>}
          </td>
        </tr>
      )}
    </>
  )
}

function ConsolePanel({ lines, active, trigger }: { lines: string[]; active: boolean; trigger: string }) {
  const ref = useRef<HTMLPreElement>(null)
  const [follow, setFollow] = useState(true)
  useEffect(() => { if (follow && ref.current) ref.current.scrollTop = ref.current.scrollHeight }, [lines, follow])
  if (trigger === 'Api' && lines.length === 0) return null // external runners have no console here
  return (
    <section className="card">
      <details open={active}>
        <summary>Console output {active && <span className="live-dot" aria-label="live" />} <span className="muted">({lines.length} lines)</span></summary>
        <label className="follow"><input type="checkbox" checked={follow} onChange={(e) => setFollow(e.target.checked)} /> Follow</label>
        <pre ref={ref} className="log console">{lines.join('\n') || 'No output yet.'}</pre>
      </details>
    </section>
  )
}
