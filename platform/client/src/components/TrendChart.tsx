// Pass-rate trend (TM-07). One series per environment, ONE y-axis (0–100 %).
// x = the sequence of completed runs (runs are irregular in time; the order is what matters).
// Colour follows the environment (slot = its position among all environments by id), so a
// filter never repaints a line. Legend + direct end labels + hover tooltip + table view.
import { useEffect, useMemo, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import type { TrendPoint } from '../api'
import { fmtShort, pct } from '../format'

const SLOTS = 8

function seriesSlot(environmentId: number, allEnvironmentIds: number[]): number {
  const sorted = [...new Set(allEnvironmentIds)].sort((a, b) => a - b)
  return (sorted.indexOf(environmentId) % SLOTS) + 1
}

interface Props { points: TrendPoint[]; environmentIds: number[] }

export function TrendChart({ points, environmentIds }: Props) {
  const [showTable, setShowTable] = useState(false)
  const [hover, setHover] = useState<number | null>(null)
  const wrapRef = useRef<HTMLDivElement>(null)
  const [width, setWidth] = useState(720)

  useEffect(() => {
    if (!wrapRef.current) return
    const ro = new ResizeObserver(([entry]) => setWidth(Math.max(320, entry.contentRect.width)))
    ro.observe(wrapRef.current)
    return () => ro.disconnect()
  }, [showTable])

  // Only completed runs are plotted: a stopped or aborted run's rate covers part of the suite.
  const completed = useMemo(() => points.filter((p) => p.status === 'Completed' && p.executed > 0), [points])
  const skipped = points.length - completed.length
  const series = useMemo(() => {
    const byEnv = new Map<number, { name: string; items: { i: number; p: TrendPoint }[] }>()
    completed.forEach((p, i) => {
      const s = byEnv.get(p.environmentId) ?? { name: p.environmentName, items: [] }
      s.items.push({ i, p })
      byEnv.set(p.environmentId, s)
    })
    return [...byEnv.entries()].map(([envId, s]) => ({ envId, ...s, slot: seriesSlot(envId, environmentIds) }))
  }, [completed, environmentIds])

  if (completed.length === 0) {
    return <p className="muted">No completed runs yet. The trend appears after the first completed run.</p>
  }

  const height = 240
  const m = { top: 16, right: 132, bottom: 36, left: 44 }
  const plotW = width - m.left - m.right
  const plotH = height - m.top - m.bottom
  const n = completed.length
  const x = (i: number) => m.left + (n === 1 ? plotW / 2 : (i / (n - 1)) * plotW)
  const y = (rate: number) => m.top + (1 - rate) * plotH
  const ticks = [0, 0.25, 0.5, 0.75, 1]
  const labelEvery = Math.max(1, Math.ceil(n / Math.max(2, Math.floor(plotW / 70))))

  const onMove = (e: React.PointerEvent<SVGRectElement>) => {
    const rect = e.currentTarget.getBoundingClientRect()
    const px = e.clientX - rect.left
    const i = n === 1 ? 0 : Math.round((px / rect.width) * (n - 1))
    setHover(Math.min(n - 1, Math.max(0, i)))
  }
  const hovered = hover !== null ? completed[hover] : null

  return (
    <div className="chart">
      <div className="chart-head">
        <div className="legend" role="list" aria-label="Environments">
          {series.map((s) => (
            <span key={s.envId} className="legend-item" role="listitem">
              <span className="swatch" style={{ background: `var(--series-${s.slot})` }} aria-hidden="true" />
              {s.name}
            </span>
          ))}
        </div>
        <button className="link-button" onClick={() => setShowTable((v) => !v)}>
          {showTable ? 'Show chart' : 'Show as table'}
        </button>
      </div>

      {showTable ? (
        <table className="table compact">
          <thead><tr><th>Run</th><th>Environment</th><th>Started</th><th className="num">Pass rate</th><th className="num">Passed</th><th className="num">Failed</th><th className="num">Known bugs</th><th className="num">Executed</th></tr></thead>
          <tbody>
            {[...points].reverse().map((p) => (
              <tr key={p.runId}>
                <td><Link to={`/runs/${p.runId}`}>#{p.runId}</Link></td>
                <td>{p.environmentName}</td>
                <td>{fmtShort(p.at)}</td>
                <td className="num">{p.status === 'Completed' ? pct(p.passRate) : `— (${p.status.toLowerCase()})`}</td>
                <td className="num">{p.passed}</td><td className="num">{p.failed}</td>
                <td className="num">{p.expectedFailed}</td><td className="num">{p.executed}</td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : (
        <div ref={wrapRef} className="chart-plot">
          <svg width={width} height={height} role="img" aria-label="Pass rate per completed run, by environment">
            {ticks.map((t) => (
              <g key={t}>
                <line x1={m.left} x2={m.left + plotW} y1={y(t)} y2={y(t)} className={t === 0 ? 'axis' : 'grid'} />
                <text x={m.left - 8} y={y(t)} className="tick" textAnchor="end" dominantBaseline="middle">{pct(t)}</text>
              </g>
            ))}
            {completed.map((p, i) => (i % labelEvery === 0 || i === n - 1) && (
              <text key={p.runId} x={x(i)} y={m.top + plotH + 18} className="tick" textAnchor="middle">#{p.runId}</text>
            ))}
            {hover !== null && <line x1={x(hover)} x2={x(hover)} y1={m.top} y2={m.top + plotH} className="crosshair" />}
            {series.map((s) => {
              const path = s.items.map(({ i, p }, k) => `${k === 0 ? 'M' : 'L'}${x(i)},${y(p.passRate)}`).join(' ')
              const last = s.items[s.items.length - 1]
              return (
                <g key={s.envId} style={{ color: `var(--series-${s.slot})` }}>
                  <path d={path} className="series-line" />
                  {s.items.map(({ i, p }) => (
                    <circle key={p.runId} cx={x(i)} cy={y(p.passRate)} r={hover === i ? 6 : 4.5} className="series-dot" />
                  ))}
                  <text x={x(last.i) + 10} y={y(last.p.passRate)} className="end-label" dominantBaseline="middle">
                    {s.name} {pct(last.p.passRate)}
                  </text>
                </g>
              )
            })}
            <rect x={m.left - 10} y={m.top} width={plotW + 20} height={plotH} fill="transparent"
              onPointerMove={onMove} onPointerLeave={() => setHover(null)} />
          </svg>
          {hovered && (
            <div className="tooltip" style={{ left: Math.min(x(hover!) + 12, width - 220), top: 8 }}>
              <div className="tooltip-title">Run #{hovered.runId} · {hovered.environmentName}</div>
              <div className="muted">{fmtShort(hovered.at)}</div>
              <div><b>{pct(hovered.passRate)}</b> passed ({hovered.passed} of {hovered.executed})</div>
              <div>{hovered.failed} unexpected failure{hovered.failed === 1 ? '' : 's'} · {hovered.expectedFailed} known bug{hovered.expectedFailed === 1 ? '' : 's'}</div>
            </div>
          )}
        </div>
      )}
      <p className="chart-note muted">
        Pass rate = passed ÷ executed. Known-bug failures count as executed but not passed.
        {skipped > 0 && ` ${skipped} stopped or aborted run${skipped === 1 ? ' is' : 's are'} not plotted (partial), but listed in the table.`}
      </p>
    </div>
  )
}
