// Evidence of one scenario result (TM-08): screenshot, log and HTTP request/response.
// Each file is fetched once; the API re-checks its SHA-256 on every download and says so in
// X-Evidence-Integrity, which is shown next to the file.
import { useEffect, useState } from 'react'
import type { Evidence } from '../api'
import { fmtDateTime } from '../format'

interface Loaded { integrity: string | null; text?: string; objectUrl?: string; error?: string }

function useEvidence(item: Evidence): Loaded | null {
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  useEffect(() => {
    let url: string | undefined
    let cancelled = false
    fetch(item.url)
      .then(async (r) => {
        if (!r.ok) throw new Error(`HTTP ${r.status}`)
        const integrity = r.headers.get('X-Evidence-Integrity')
        if (item.contentType.startsWith('image/')) {
          url = URL.createObjectURL(await r.blob())
          if (!cancelled) setLoaded({ integrity, objectUrl: url })
        } else if (!cancelled) setLoaded({ integrity, text: await r.text() })
      })
      .catch((e: Error) => !cancelled && setLoaded({ integrity: null, error: e.message }))
    return () => { cancelled = true; if (url) URL.revokeObjectURL(url) }
  }, [item.url, item.contentType])
  return loaded
}

function Integrity({ value, item }: { value: string | null; item: Evidence }) {
  const title = `SHA-256 ${item.sha256} · stored ${fmtDateTime(item.createdAt)} · ${(item.sizeBytes / 1024).toFixed(1)} KB`
  if (value === 'verified') return <span className="integrity ok" title={title}>✓ unchanged since stored</span>
  if (value === 'MODIFIED') return <span className="integrity bad" title={title}>✕ file changed after it was stored</span>
  return <span className="integrity" title={title}>…</span>
}

const KIND_LABEL: Record<Evidence['kind'], string> = {
  FailureScreenshot: 'Screenshot at the failure',
  Screenshot: 'Screenshot at the end of the test',
  Log: 'Execution log',
  HttpExchange: 'API request / response',
}

export function EvidenceViewer({ evidence }: { evidence: Evidence[] }) {
  if (evidence.length === 0) return <p className="muted">No evidence was stored for this scenario.</p>
  const order: Evidence['kind'][] = ['FailureScreenshot', 'Screenshot', 'HttpExchange', 'Log']
  const sorted = [...evidence].sort((a, b) => order.indexOf(a.kind) - order.indexOf(b.kind))
  return <div className="evidence">{sorted.map((e) => <EvidenceItem key={e.id} item={e} />)}</div>
}

function EvidenceItem({ item }: { item: Evidence }) {
  const loaded = useEvidence(item)
  return (
    <section className="evidence-item">
      <header>
        <h4>{KIND_LABEL[item.kind]}</h4>
        <Integrity value={loaded?.integrity ?? null} item={item} />
        <a className="link-button" href={item.url} target="_blank" rel="noreferrer">Open file</a>
      </header>
      {!loaded && <p className="muted">Loading…</p>}
      {loaded?.error && <p className="error">Could not load: {loaded.error}</p>}
      {loaded?.objectUrl && (
        <a href={loaded.objectUrl} target="_blank" rel="noreferrer">
          <img className="screenshot" src={loaded.objectUrl} alt={KIND_LABEL[item.kind]} />
        </a>
      )}
      {loaded?.text !== undefined && item.kind === 'HttpExchange' && <HttpExchange json={loaded.text} />}
      {loaded?.text !== undefined && item.kind !== 'HttpExchange' && <pre className="log">{loaded.text}</pre>}
    </section>
  )
}

interface Exchange {
  phase: string; at: string; elapsedMs: number
  request: { method: string; url: string; body: string | null }
  response: { status: number; contentType: string | null; body: string | null }
}

const pretty = (body: string | null) => {
  if (!body) return '(empty)'
  try { return JSON.stringify(JSON.parse(body), null, 2) } catch { return body }
}

function HttpExchange({ json }: { json: string }) {
  let data: { final: Exchange; exchanges: Exchange[] }
  try { data = JSON.parse(json) } catch { return <pre className="log">{json}</pre> }
  const f = data.final
  return (
    <div className="http">
      <p className="muted">
        The last call the test made before its result{data.exchanges.length > 1 ? ` (${data.exchanges.length} calls in total)` : ''}:
      </p>
      <div className="http-pair">
        <div>
          <div className="http-line"><b>{f.request.method}</b> {f.request.url}</div>
          <pre className="log">{pretty(f.request.body)}</pre>
        </div>
        <div>
          <div className="http-line">
            <b className={f.response.status >= 400 ? 'status-bad' : 'status-ok'}>{f.response.status}</b>
            <span className="muted"> · {f.elapsedMs} ms · {f.phase}</span>
          </div>
          <pre className="log">{pretty(f.response.body)}</pre>
        </div>
      </div>
      {data.exchanges.length > 1 && (
        <details>
          <summary>All {data.exchanges.length} calls of this scenario</summary>
          <ol className="http-all">
            {data.exchanges.map((e, i) => (
              <li key={i}>
                <span className="tag">{e.phase}</span> <b>{e.request.method}</b> {e.request.url} →{' '}
                <b className={e.response.status >= 400 ? 'status-bad' : 'status-ok'}>{e.response.status}</b>
              </li>
            ))}
          </ol>
        </details>
      )}
    </div>
  )
}
