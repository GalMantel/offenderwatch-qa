// Status is never carried by colour alone: every badge has an icon AND a label.
import type { Decision, HealthState, Outcome, ResultStatus, RunStatus, Transition } from '../api'

type Tone = 'good' | 'warning' | 'serious' | 'critical' | 'neutral' | 'info'

function Badge({ tone, icon, label, title }: { tone: Tone; icon: string; label: string; title?: string }) {
  return (
    <span className={`badge tone-${tone}`} title={title}>
      <span className="badge-icon" aria-hidden="true">{icon}</span>
      {label}
    </span>
  )
}

const OUTCOME: Record<Outcome, { tone: Tone; icon: string; label: string; title: string }> = {
  Passed: { tone: 'good', icon: '✓', label: 'Passed', title: 'The requirement is met.' },
  Failed: { tone: 'critical', icon: '✕', label: 'Failed', title: 'Unexpected failure: nobody expected this. Investigate.' },
  Error: { tone: 'critical', icon: '!', label: 'Error', title: 'The test could not run (setup or teardown failed).' },
  UnexpectedPass: { tone: 'serious', icon: '?', label: 'Unexpected pass', title: 'Passed although marked as a known bug: retest the bug.' },
  ExpectedFail: { tone: 'warning', icon: '◆', label: 'Known bug', title: 'Fails because of a documented bug. Expected while the bug is open.' },
  Skipped: { tone: 'neutral', icon: '–', label: 'Skipped', title: 'Skipped by the runner.' },
  NotRun: { tone: 'neutral', icon: '○', label: 'Not run', title: 'Never finished: the run was stopped or aborted.' },
}

export function OutcomeBadge({ outcome, status, bugRef }: { outcome: Outcome | null; status?: ResultStatus; bugRef?: string | null }) {
  if (status === 'Queued') return <Badge tone="neutral" icon="…" label="Queued" />
  if (status === 'Running') return <Badge tone="info" icon="▶" label="Running" />
  if (!outcome) return <Badge tone="neutral" icon="…" label="Pending" />
  const o = OUTCOME[outcome]
  const label = (outcome === 'ExpectedFail' || outcome === 'UnexpectedPass') && bugRef ? `${o.label} · ${bugRef}` : o.label
  return <Badge tone={o.tone} icon={o.icon} label={label} title={o.title} />
}

const RUN: Record<RunStatus, { tone: Tone; icon: string; title: string }> = {
  Queued: { tone: 'neutral', icon: '…', title: 'Created, waiting for the runner to start.' },
  Running: { tone: 'info', icon: '▶', title: 'Executing now.' },
  Completed: { tone: 'neutral', icon: '■', title: 'Ran to the end. See the totals for the result.' },
  Stopped: { tone: 'warning', icon: '⏹', title: 'Stopped by a user before the end.' },
  Aborted: { tone: 'critical', icon: '!', title: 'Ended abnormally: the runner died or the platform restarted.' },
}

export function RunStatusBadge({ status, reason }: { status: RunStatus; reason?: string | null }) {
  const r = RUN[status]
  return <Badge tone={r.tone} icon={r.icon} label={status} title={reason ?? r.title} />
}

const STATE: Record<HealthState, { tone: Tone; icon: string; label: string }> = {
  Passing: { tone: 'good', icon: '✓', label: 'Passing' },
  KnownBug: { tone: 'warning', icon: '◆', label: 'Known bug' },
  Failing: { tone: 'critical', icon: '✕', label: 'Failing' },
}

export function StateBadge({ state }: { state: HealthState | null }) {
  if (!state) return <Badge tone="neutral" icon="○" label="Not executed" />
  const s = STATE[state]
  return <Badge tone={s.tone} icon={s.icon} label={s.label} />
}

const TRANSITION: Record<Exclude<Transition, 'None'>, { tone: Tone; icon: string; label: string }> = {
  Regression: { tone: 'critical', icon: '▼', label: 'Regression' },
  Recovery: { tone: 'good', icon: '▲', label: 'Recovery' },
  KnownBugAppeared: { tone: 'warning', icon: '◆', label: 'Known bug appeared' },
  BugFixed: { tone: 'good', icon: '★', label: 'Bug fixed' },
}

export function TransitionBadge({ transition, note }: { transition: Transition; note?: string | null }) {
  if (transition === 'None') return null
  const t = TRANSITION[transition]
  return <Badge tone={t.tone} icon={t.icon} label={t.label} title={note ?? undefined} />
}

const DECISION: Record<Decision, { tone: Tone; icon: string; label: string }> = {
  Go: { tone: 'good', icon: '✓', label: 'GO' },
  NoGo: { tone: 'critical', icon: '✕', label: 'NO-GO' },
  NoData: { tone: 'neutral', icon: '○', label: 'NO DATA' },
}

export function DecisionBadge({ decision }: { decision: Decision }) {
  const d = DECISION[decision]
  return <Badge tone={d.tone} icon={d.icon} label={d.label} />
}

/** B-01: shown only when a test alternates between runs of the same code. */
export function FlakyBadge({ flips, considered }: { flips: number; considered: number }) {
  return (
    <Badge tone="serious" icon="≈" label="Flaky"
      title={`Changed state ${flips} times between runs of the same test code, within its last ${considered} executions.`} />
  )
}

export function LayerTag({ layer }: { layer: string }) {
  return <span className="tag">{layer === 'Ui' ? 'UI' : layer === 'Api' ? 'API' : '—'}</span>
}
