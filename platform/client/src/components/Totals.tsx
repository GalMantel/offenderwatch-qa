import type { RunTotals } from '../api'

/** Compact totals for a table row: icon + number, label in the tooltip and for screen readers. */
export function TotalsInline({ t }: { t: RunTotals }) {
  const items: [string, string, number, string][] = [
    ['good', '✓', t.passed, 'passed'],
    ['critical', '✕', t.failed, 'unexpected failures'],
    ['warning', '◆', t.expectedFailed, 'known bugs'],
    ['neutral', '–', t.skipped, 'skipped'],
    ['neutral', '○', t.notRun, 'not run'],
  ]
  return (
    <span className="totals-inline">
      {items.filter(([, , n], i) => n > 0 || i < 3).map(([tone, icon, n, label]) => (
        <span key={label} className={`total tone-text-${tone}`} title={`${n} ${label}`}>
          <span aria-hidden="true">{icon}</span> {n}<span className="sr-only"> {label}</span>
        </span>
      ))}
      {t.pending > 0 && <span className="total muted" title={`${t.pending} still to run`}>… {t.pending}</span>}
    </span>
  )
}

/** Large tiles for the run page. */
export function TotalsTiles({ t }: { t: RunTotals }) {
  const tiles: [string, number, string, string][] = [
    ['Passed', t.passed, 'good', 'Requirement met.'],
    ['Unexpected failures', t.failed, 'critical', 'Failed, error or unexpected pass. These need investigating.'],
    ['Known bugs', t.expectedFailed, 'warning', 'Failed because of a documented bug, as expected.'],
    ['Skipped', t.skipped, 'neutral', 'Skipped by the runner.'],
    ['Not run', t.notRun, 'neutral', 'Never finished: the run ended early.'],
  ]
  if (t.pending > 0) tiles.push(['Still to run', t.pending, 'info', 'Queued or running.'])
  return (
    <div className="tiles">
      {tiles.map(([label, n, tone, title]) => (
        <div key={label} className={`tile tile-${tone}`} title={title}>
          <div className="tile-value">{n}</div>
          <div className="tile-label">{label}</div>
        </div>
      ))}
    </div>
  )
}
