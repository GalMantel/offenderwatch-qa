// TM-01: target environments are managed here: name + base URL, create / edit / delete,
// one default. Nothing in the platform or the suite has a hard-coded URL.
import { useCallback, useEffect, useState } from 'react'
import { api, ApiError, type Environment } from '../api'
import { fmtDate } from '../format'

interface Draft { id: number | null; name: string; baseUrl: string; isDefault: boolean }
const empty: Draft = { id: null, name: '', baseUrl: '', isDefault: false }

export function Environments() {
  const [envs, setEnvs] = useState<Environment[] | null>(null)
  const [showArchived, setShowArchived] = useState(false)
  const [draft, setDraft] = useState<Draft | null>(null)
  const [errors, setErrors] = useState<Record<string, string[]>>({})
  const [message, setMessage] = useState<string | null>(null)

  const load = useCallback(() => { api.environments(showArchived).then(setEnvs).catch(() => setEnvs([])) }, [showArchived])
  useEffect(load, [load])

  const save = async () => {
    if (!draft) return
    setErrors({})
    try {
      const body = { name: draft.name, baseUrl: draft.baseUrl, isDefault: draft.isDefault }
      if (draft.id === null) await api.createEnvironment(body)
      else await api.updateEnvironment(draft.id, body)
      setMessage(`Saved "${draft.name.trim()}".`)
      setDraft(null)
      load()
    } catch (e) {
      if (e instanceof ApiError) setErrors(Object.keys(e.errors).length ? e.errors : { '': [e.message] })
    }
  }

  const remove = async (env: Environment) => {
    const text = env.runCount > 0
      ? `"${env.name}" has ${env.runCount} run(s). It will be ARCHIVED, not deleted, so their history stays intact. Continue?`
      : `Delete "${env.name}"? It has no runs.`
    if (!confirm(text)) return
    try {
      const result = await api.deleteEnvironment(env.id)
      setMessage(result ? `"${env.name}" archived (its ${env.runCount} run(s) are kept).` : `"${env.name}" deleted.`)
      load()
    } catch (e) { setMessage(e instanceof Error ? e.message : String(e)) }
  }

  const makeDefault = async (env: Environment) => {
    try { await api.setDefaultEnvironment(env.id); setMessage(`"${env.name}" is now the default.`); load() }
    catch (e) { setMessage(e instanceof Error ? e.message : String(e)) }
  }

  const fieldError = (name: string) => errors[name]?.join(' ')

  return (
    <div className="page">
      <header className="page-head">
        <h1>Environments</h1>
        <p className="muted">Where the suite runs. A run records the environment and the exact URL it tested, so editing an environment never rewrites a past run.</p>
      </header>
      {message && <p className="notice" role="status">{message}</p>}

      <section className="card">
        <div className="toolbar">
          <button className="primary" onClick={() => { setDraft({ ...empty }); setErrors({}) }}>+ Add environment</button>
          <label><input type="checkbox" checked={showArchived} onChange={(e) => setShowArchived(e.target.checked)} /> Show archived</label>
        </div>

        {draft && (
          <div className="form-card">
            <h3>{draft.id === null ? 'New environment' : 'Edit environment'}</h3>
            <label>Name
              <input value={draft.name} onChange={(e) => setDraft({ ...draft, name: e.target.value })} placeholder="e.g. Staging" autoFocus />
              {fieldError('Name') && <span className="field-error">{fieldError('Name')}</span>}
            </label>
            <label>Base URL
              <input value={draft.baseUrl} onChange={(e) => setDraft({ ...draft, baseUrl: e.target.value })} placeholder="https://host/AQApplication/YourName" />
              {fieldError('BaseUrl') && <span className="field-error">{fieldError('BaseUrl')}</span>}
            </label>
            <label className="inline"><input type="checkbox" checked={draft.isDefault} onChange={(e) => setDraft({ ...draft, isDefault: e.target.checked })} /> Default for new runs</label>
            {errors[''] && <p className="error">{errors[''].join(' ')}</p>}
            <div className="form-row">
              <button className="primary" onClick={save}>Save</button>
              <button onClick={() => setDraft(null)}>Cancel</button>
            </div>
          </div>
        )}

        {!envs ? <p className="muted">Loading…</p> : envs.length === 0 ? <p className="muted">No environments yet.</p> : (
          <table className="table">
            <thead><tr><th>Name</th><th>Base URL</th><th className="num">Runs</th><th>Created</th><th /></tr></thead>
            <tbody>
              {envs.map((e) => (
                <tr key={e.id} className={e.isArchived ? 'archived' : undefined}>
                  <td><b>{e.name}</b> {e.isDefault && <span className="tag">default</span>} {e.isArchived && <span className="tag">archived</span>}</td>
                  <td className="mono">{e.baseUrl}</td>
                  <td className="num">{e.runCount}</td>
                  <td>{fmtDate(e.createdAt)}</td>
                  <td className="actions">
                    {!e.isArchived && <>
                      {!e.isDefault && <button onClick={() => makeDefault(e)}>Make default</button>}
                      <button onClick={() => { setDraft({ id: e.id, name: e.name, baseUrl: e.baseUrl, isDefault: e.isDefault }); setErrors({}) }}>Edit</button>
                      <button className="danger-link" onClick={() => remove(e)}>{e.runCount > 0 ? 'Archive' : 'Delete'}</button>
                    </>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  )
}
