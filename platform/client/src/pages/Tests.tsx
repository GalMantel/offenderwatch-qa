// TM-04: every test and its current state on each environment.
import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, type Environment, type EnvironmentState, type TestSummary } from '../api'
import { FlakyBadge, LayerTag, OutcomeBadge, StateBadge } from '../components/Badges'
import { fmtAge, fmtShort, plural } from '../format'
import { useResync } from '../live'

export function Tests() {
  const [tests, setTests] = useState<TestSummary[] | null>(null)
  const [envs, setEnvs] = useState<Environment[]>([])
  const [query, setQuery] = useState('')
  const [onlyChanged, setOnlyChanged] = useState(false)
  const [onlyFlaky, setOnlyFlaky] = useState(false)

  const load = useCallback(() => {
    api.tests().then(setTests).catch(() => setTests([]))
    api.environments(true).then(setEnvs).catch(() => {})
  }, [])
  useEffect(load, [load])
  useResync(load)

  const envColumns = useMemo(() => {
    const seen = new Set(tests?.flatMap((t) => t.environments.map((e) => e.environmentId)) ?? [])
    return envs.filter((e) => seen.has(e.id))
  }, [tests, envs])

  const shown = (tests ?? []).filter((t) => {
    const q = query.trim().toLowerCase()
    const matches = !q || [t.test.name, t.test.testCaseRefs, t.test.requirements].some((v) => v?.toLowerCase().includes(q))
    const changed = !onlyChanged || t.environments.some((e) => e.streak.regressions + e.streak.recoveries > 0)
    const flaky = !onlyFlaky || t.environments.some((e) => e.flakiness.isFlaky)
    return matches && changed && flaky
  })

  return (
    <div className="page">
      <header className="page-head">
        <h1>Tests</h1>
        <p className="muted">Each test's current state per environment. Open a test to see its full history across runs.</p>
      </header>
      <section className="card">
        <div className="toolbar">
          <input type="search" placeholder="Filter by name, TC or requirement…" value={query} onChange={(e) => setQuery(e.target.value)} />
          <label><input type="checkbox" checked={onlyChanged} onChange={(e) => setOnlyChanged(e.target.checked)} /> Only tests that changed state</label>
          <label><input type="checkbox" checked={onlyFlaky} onChange={(e) => setOnlyFlaky(e.target.checked)} /> Only flaky tests</label>
        </div>
        {!tests ? <p className="muted">Loading…</p> : shown.length === 0 ? <p className="muted">No tests match.</p> : (
          <table className="table">
            <thead>
              <tr><th>Test</th><th>Covers</th>{envColumns.map((e) => <th key={e.id}>{e.name}</th>)}</tr>
            </thead>
            <tbody>
              {shown.map((t) => (
                <tr key={t.test.id}>
                  <td><Link to={`/tests/${t.test.id}`}>{t.test.name}</Link></td>
                  <td><LayerTag layer={t.test.layer} /> <span className="sub">{t.test.testCaseRefs} {t.test.requirements && `· ${t.test.requirements}`}</span></td>
                  {envColumns.map((e) => {
                    const s = t.environments.find((x) => x.environmentId === e.id)
                    return <td key={e.id}>{s ? <StateCell s={s} testId={t.test.id} /> : <span className="muted">—</span>}</td>
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  )
}

function StateCell({ s, testId }: { s: EnvironmentState; testId: number }) {
  const st = s.streak
  return (
    <Link to={`/tests/${testId}?env=${s.environmentId}`} className="state-cell">
      <StateBadge state={st.currentState} />
      {s.flakiness.isFlaky && <> <FlakyBadge flips={s.flakiness.flips} considered={s.flakiness.executionsConsidered} /></>}
      {s.latestOutcome && s.latestOutcome !== 'Passed' && s.latestOutcome !== 'ExpectedFail' && (
        <> <OutcomeBadge outcome={s.latestOutcome} /></>
      )}
      <div className="sub">
        {st.since ? <>for {fmtAge(st.since)} ({plural(st.streakLength, 'run')}) · since {fmtShort(st.since)}</> : 'not executed yet'}
        {st.regressions + st.recoveries > 0 && <> · <b>{plural(st.regressions, 'regression')}, {plural(st.recoveries, 'recovery', 'recoveries')}</b></>}
      </div>
    </Link>
  )
}
