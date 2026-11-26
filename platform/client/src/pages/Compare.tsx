// B-02: two runs side by side, the view a QA lead opens before approving a release.
// Same states as the history: "regressed" means a healthy test (passed, or failed only because
// of its known bug) now fails unexpectedly.
import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api, ApiError, type ComparisonGroup, type ComparisonRow, type RunComparison, type RunSummary, type RunTotals } from '../api'
import { LayerTag, OutcomeBadge, RunStatusBadge } from '../components/Badges'
import { fmtShort, plural } from '../format'

const GROUPS: { key: ComparisonGroup; title: string; explain: string; open: boolean }[] = [
  { key: 'Regressed', title: 'Regressed', explain: 'Healthy before, failing unexpectedly now. Look at these first.', open: true },
  { key: 'Recovered', title: 'Recovered', explain: 'Failing before, healthy now.', open: true },
  { key: 'New', title: 'New', explain: 'Only in the newer run: added or newly collected tests.', open: true },
  { key: 'Missing', title: 'Missing', explain: 'Only in the older run: removed, or not collected in the newer run (for example a narrower scope).', open: true },
  { key: 'NotComparable', title: 'Not comparable', explain: 'Executed in only one of the runs (skipped, or not run because a run was stopped).', open: false },
  { key: 'OtherChange', title: 'Other changes', explain: 'A known bug appeared, or a bug was fixed.', open: true },
  { key: 'Unchanged', title: 'Unchanged', explain: 'The same state in both runs (a known bug that is still open counts as unchanged).', open: false },
]

export function Compare() {
  const [params, setParams] = useSearchParams()
  const head = params.get('head') ? Number(params.get('head')) : null
  const base = params.get('base') ? Number(params.get('base')) : undefined
  const [runs, setRuns] = useState<RunSummary[]>([])
  const [data, setData] = useState<RunComparison | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => { api.runs(undefined, 200).then(setRuns).catch(() => {}) }, [])
  useEffect(() => {
    if (head === null) return
    let cancelled = false
    api.compare(head, base)
      .then((d) => { if (!cancelled) { setData(d); setError(null) } })
      .catch((e) => { if (!cancelled) { setData(null); setError(e instanceof ApiError ? e.message : String(e)) } })
    return () => { cancelled = true }
  }, [head, base])

  const pick = (key: 'head' | 'base', value: string) => {
    const next = new URLSearchParams(params)
    next.set(key, value)
    if (key === 'head' && !base) next.delete('base')
    setParams(next)
  }
  const label = (r: RunSummary) => `#${r.id} · ${r.environmentName} · ${fmtShort(r.startedAt ?? r.createdAt)} · ${r.status}`

  return (
    <div className="page">
      <header className="page-head">
        <h1>Compare runs</h1>
        <p className="muted">What changed between two runs, test by test. Without a choice, a run is compared with the previous run on the same environment.</p>
      </header>

      <section className="card">
        <div className="form-row">
          <label>Older run (reference)
            <select value={data?.base.id ?? base ?? ''} onChange={(e) => pick('base', e.target.value)}>
              <option value="" disabled>Pick a run</option>
              {runs.map((r) => <option key={r.id} value={r.id}>{label(r)}</option>)}
            </select>
          </label>
          <span className="arrow" aria-hidden="true">→</span>
          <label>Newer run (to judge)
            <select value={head ?? ''} onChange={(e) => pick('head', e.target.value)}>
              <option value="" disabled>Pick a run</option>
              {runs.map((r) => <option key={r.id} value={r.id}>{label(r)}</option>)}
            </select>
          </label>
        </div>
      </section>

      {head === null && <p className="muted">Pick the run to judge.</p>}
      {error && <p className="error">{error}</p>}
      {data && <ComparisonView d={data} />}
    </div>
  )
}

function ComparisonView({ d }: { d: RunComparison }) {
  const regressed = d.counts.Regressed
  return (
    <>
      {!d.sameEnvironment && (
        <p className="notice warn" role="note">
          <b>Different environments</b> ({d.base.environmentName} → {d.head.environmentName}): differences may come from the
          environment (its data or version), not from a change in the product.
        </p>
      )}
      {d.sameCode === false && (
        <p className="notice" role="note">The two runs executed <b>different test code</b> ({d.base.codeVersion} → {d.head.codeVersion}).</p>
      )}

      <section className={`card verdict-card ${regressed > 0 ? 'decision-NoGo' : 'decision-Go'}`}>
        <p className="verdict-summary">
          {regressed > 0
            ? <><b>{plural(regressed, 'test')} regressed</b> from run #{d.base.id} to run #{d.head.id}.</>
            : <><b>No regression</b> from run #{d.base.id} to run #{d.head.id}.</>}{' '}
          {d.counts.Recovered > 0 && <>{plural(d.counts.Recovered, 'test')} recovered. </>}
          {d.counts.New + d.counts.Missing > 0 && <>{d.counts.New} new, {d.counts.Missing} missing. </>}
        </p>
        <div className="compare-runs">
          <RunCard r={d.base} label="Older" />
          <RunCard r={d.head} label="Newer" />
        </div>
        <TotalsDelta before={d.base.totals} after={d.head.totals} />
      </section>

      {GROUPS.map((g) => d.counts[g.key] > 0 && (
        <section key={g.key} className="card">
          <details open={g.open}>
            <summary><h2 className="inline">{g.title} <span className="count">{d.counts[g.key]}</span></h2></summary>
            <p className="muted">{g.explain}</p>
            <table className="table compact">
              <thead><tr><th>Test</th><th>Run #{d.base.id}</th><th aria-hidden="true" /><th>Run #{d.head.id}</th><th>Message (newer run)</th></tr></thead>
              <tbody>
                {d.rows.filter((r) => r.group === g.key).map((r) => <Row key={r.externalId} r={r} d={d} />)}
              </tbody>
            </table>
          </details>
        </section>
      ))}
    </>
  )
}

function Row({ r, d }: { r: ComparisonRow; d: RunComparison }) {
  const cell = (runId: number, resultId: number | null, outcome: ComparisonRow['baseOutcome'], bug: string | null) =>
    resultId === null ? <span className="muted">not in this run</span>
      : <Link to={`/runs/${runId}?result=${resultId}`}><OutcomeBadge outcome={outcome} bugRef={bug} /></Link>
  return (
    <tr>
      <td>
        <Link to={`/tests/${r.testCaseId}`}>{r.name}</Link>
        <div className="sub"><LayerTag layer={r.layer} /> {r.testCaseRefs} {r.requirements && `· ${r.requirements}`}</div>
      </td>
      <td>{cell(d.base.id, r.baseResultId, r.baseOutcome, r.baseBugRef)}</td>
      <td aria-hidden="true" className="muted">→</td>
      <td>{cell(d.head.id, r.headResultId, r.headOutcome, r.headBugRef)}</td>
      <td className="message">{r.group === 'Regressed' || r.group === 'New' ? r.headFailureMessage?.split('\n')[0] : ''}</td>
    </tr>
  )
}

function RunCard({ r, label }: { r: RunSummary; label: string }) {
  return (
    <div className="compare-run">
      <div className="sub">{label}</div>
      <div><Link to={`/runs/${r.id}`}><b>Run #{r.id}</b></Link> <RunStatusBadge status={r.status} reason={r.statusReason} /></div>
      <div className="sub">{r.environmentName} · {fmtShort(r.startedAt ?? r.createdAt)}{r.codeVersion && <> · code <span className="mono">{r.codeVersion}</span></>}</div>
    </div>
  )
}

function TotalsDelta({ before, after }: { before: RunTotals; after: RunTotals }) {
  const items: [string, keyof RunTotals, 'up-good' | 'up-bad' | 'neutral'][] = [
    ['Passed', 'passed', 'up-good'],
    ['Unexpected failures', 'failed', 'up-bad'],
    ['Known bugs', 'expectedFailed', 'neutral'],
    ['Skipped', 'skipped', 'neutral'],
    ['Not run', 'notRun', 'up-bad'],
    ['Total', 'total', 'neutral'],
  ]
  return (
    <table className="table compact delta">
      <thead><tr><th /><th className="num">Before</th><th className="num">After</th><th className="num">Change</th></tr></thead>
      <tbody>
        {items.map(([name, key, direction]) => {
          const diff = after[key] - before[key]
          const tone = diff === 0 || direction === 'neutral' ? '' : (diff > 0) === (direction === 'up-good') ? 'tone-text-good' : 'tone-text-critical'
          return (
            <tr key={key}>
              <td>{name}</td>
              <td className="num">{before[key]}</td>
              <td className="num">{after[key]}</td>
              <td className={`num ${tone}`}>{diff === 0 ? '—' : `${diff > 0 ? '▲ +' : '▼ '}${diff}`}</td>
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}
