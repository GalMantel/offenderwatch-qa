// TM-04: one test across all runs, per environment, oldest → newest. Answers at a glance:
// when did it start failing, when did it last pass, did it change state (regression /
// recovery), and opens any past result's evidence (TM-08).
import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { api, type EnvironmentHistory, type Flakiness, type HealthState, type TestHistory as TestHistoryData } from '../api'
import { FlakyBadge, LayerTag, OutcomeBadge, StateBadge, TransitionBadge } from '../components/Badges'
import { fmtAge, fmtDateTime, fmtDuration, fmtShort, plural } from '../format'
import { useResync } from '../live'

export function TestHistory() {
  const testId = Number(useParams().id)
  const [params] = useSearchParams()
  const envParam = params.get('env') ? Number(params.get('env')) : null
  const [data, setData] = useState<TestHistoryData | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = useCallback(() => {
    api.history(testId).then(setData).catch((e: Error) => setError(e.message))
  }, [testId])
  useEffect(load, [load])
  useResync(load)

  if (error) return <p className="error">{error}</p>
  if (!data) return <p className="muted">Loading…</p>
  const t = data.test
  const envs = envParam ? [...data.environments].sort((a, b) => (a.environmentId === envParam ? -1 : b.environmentId === envParam ? 1 : 0)) : data.environments

  return (
    <div className="page">
      <header className="page-head">
        <p className="crumb"><Link to="/tests">Tests</Link> /</p>
        <h1 className="test-title">{t.name}</h1>
        <p className="muted"><LayerTag layer={t.layer} /> {t.testCaseRefs} {t.requirements && `· ${t.requirements}`} · <span className="mono">{t.externalId}</span></p>
      </header>
      {envs.length === 0 && <p className="muted">This test has no finished results yet.</p>}
      {envs.map((h) => <EnvironmentTimeline key={h.environmentId} h={h} />)}
      <Legend />
    </div>
  )
}

function Headline({ h }: { h: EnvironmentHistory }) {
  const s = h.streak
  const state = s.currentState
  const sinceRun = s.sinceRunId && <Link to={`/runs/${s.sinceRunId}`}>run #{s.sinceRunId}</Link>
  const lastPass = s.lastPassedRunId
    ? <>Last passed {fmtShort(s.lastPassedAt)} (<Link to={`/runs/${s.lastPassedRunId}`}>run #{s.lastPassedRunId}</Link>).</>
    : <>Never passed on this environment.</>
  if (!state) return <p>Not executed yet on this environment.</p>
  const text: Record<HealthState, ReactNode> = {
    Failing: <><b>Failing unexpectedly for {fmtAge(s.since!)}</b>: since {fmtShort(s.since)} ({sinceRun}), {plural(s.streakLength, 'run')} in a row. {lastPass}</>,
    KnownBug: <><b>Failing because of a known bug</b> (expected) since {fmtShort(s.since)} ({sinceRun}), {plural(s.streakLength, 'run')}. {lastPass}</>,
    Passing: <><b>Passing</b> since {fmtShort(s.since)} ({sinceRun}), {plural(s.streakLength, 'run')} in a row.{s.lastFailedRunId && <> Last unexpected failure {fmtShort(s.lastFailedAt)} (<Link to={`/runs/${s.lastFailedRunId}`}>run #{s.lastFailedRunId}</Link>).</>}</>,
  }
  return <p className="headline">{text[state]}</p>
}

function EnvironmentTimeline({ h }: { h: EnvironmentHistory }) {
  const s = h.streak
  const newestFirst = [...h.entries].reverse()
  return (
    <section className="card">
      <header className="verdict-head">
        <h2>{h.environmentName}</h2>
        <span className="badges">
          {h.flakiness.isFlaky && <FlakyBadge flips={h.flakiness.flips} considered={h.flakiness.executionsConsidered} />}
          <StateBadge state={s.currentState} />
        </span>
      </header>
      <Headline h={h} />
      <p className="sub">
        {plural(s.executions, 'execution')} · {plural(s.regressions, 'regression')} · {plural(s.recoveries, 'recovery', 'recoveries')}
      </p>
      <FlakinessLine f={h.flakiness} />

      {/* Strip: one cell per run, oldest → newest; transitions marked above the cell. */}
      <div className="strip" role="list" aria-label="Results oldest to newest">
        {h.entries.map((e) => (
          <Link key={e.resultId} role="listitem" to={`/runs/${e.runId}?result=${e.resultId}`}
            className={`strip-cell state-${e.state ?? 'none'}`}
            title={`Run #${e.runId} · ${fmtShort(e.at)} · ${e.outcome}${e.transition !== 'None' ? ` · ${e.transition}: ${e.transitionNote ?? ''}` : ''}`}>
            <span className="strip-mark" aria-hidden="true">
              {e.transition === 'Regression' ? '▼' : e.transition === 'Recovery' ? '▲' : e.transition === 'BugFixed' ? '★' : e.transition === 'KnownBugAppeared' ? '◆' : ''}
            </span>
            <span className="strip-box" aria-hidden="true">{e.state === 'Passing' ? '✓' : e.state === 'Failing' ? '✕' : e.state === 'KnownBug' ? '◆' : '○'}</span>
            <span className="strip-label">#{e.runId}</span>
          </Link>
        ))}
      </div>

      <table className="table">
        <thead><tr><th>Run</th><th>When</th><th>Result</th><th>Change</th><th>Test code</th><th className="num">Duration</th><th>Message</th><th>Evidence</th></tr></thead>
        <tbody>
          {newestFirst.map((e) => (
            <tr key={e.resultId} className={e.transition !== 'None' ? 'transition-row' : undefined}>
              <td><Link to={`/runs/${e.runId}`}>#{e.runId}</Link>{e.runStatus !== 'Completed' && <div className="sub">run {e.runStatus.toLowerCase()}</div>}</td>
              <td>{fmtDateTime(e.at)}</td>
              <td><OutcomeBadge outcome={e.outcome} bugRef={e.bugRef} /></td>
              <td><TransitionBadge transition={e.transition} note={e.transitionNote} />
                {e.transitionNote && <div className="sub">{e.transitionNote}</div>}</td>
              <td className="mono sub" title="Version of the test code this run executed (git commit, +dirty = uncommitted changes)">{e.codeVersion ?? '—'}</td>
              <td className="num">{fmtDuration(e.durationMs)}</td>
              <td className="message">{e.failureMessage?.split('\n')[0]}</td>
              <td>{e.evidenceCount > 0 ? <Link to={`/runs/${e.runId}?result=${e.resultId}`}>Open ({e.evidenceCount})</Link> : <span className="muted">—</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  )
}

/** B-01: says what the flakiness rule saw, including what it could not judge. */
function FlakinessLine({ f }: { f: Flakiness }) {
  const parts: string[] = []
  if (f.changesWithCodeChange > 0) parts.push(`${plural(f.changesWithCodeChange, 'change')} came with a change to the test code, so ${f.changesWithCodeChange === 1 ? 'it is' : 'they are'} explained`)
  if (f.changesUnknownVersion > 0) parts.push(`${plural(f.changesUnknownVersion, 'change')} could not be judged (a run did not report its code version)`)
  return (
    <p className={f.isFlaky ? 'flaky-note' : 'sub'}>
      {f.isFlaky
        ? <><b>Flaky:</b> its result changed {f.flips} times between runs of the <b>same</b> test code, within the last {f.executionsConsidered} executions.</>
        : <>Not flaky: {f.flips === 0 ? 'no' : `only ${f.flips}`} change{f.flips === 1 ? '' : 's'} between runs of the same test code in the last {f.executionsConsidered} executions.</>}
      {parts.length > 0 && <> {parts.join('; ')}.</>}
    </p>
  )
}

function Legend() {
  return (
    <section className="card legend-card">
      <h3>How to read this</h3>
      <ul>
        <li><StateBadge state="Passing" /> the test passed.</li>
        <li><StateBadge state="KnownBug" /> it failed because of its documented bug. That is expected while the bug is open.</li>
        <li><StateBadge state="Failing" /> nobody expected this result: a failure, an error, or a known-bug test that suddenly passed.</li>
        <li><TransitionBadge transition="Regression" /> a healthy test (passing or known bug) started failing unexpectedly.</li>
        <li><TransitionBadge transition="Recovery" /> a failing test is healthy again.</li>
        <li>Skipped and not-run results are shown, but they never count as a change.</li>
        <li><FlakyBadge flips={2} considered={10} /> within its last 10 executions, the result changed at least twice between runs of the
          same test code. A change that came with a code change (a fix, a broken test) is explained, so it is not counted.</li>
      </ul>
    </section>
  )
}
