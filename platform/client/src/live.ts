// Real-time layer (TM-03): one shared SignalR connection for the whole app.
//
// Contract with the server (Realtime/RunHub.cs):
//  - every message carries the FULL state of a run or result, so applying it is idempotent;
//  - the database is the source of truth: after any (re)connect the page reloads its snapshot
//    over REST, because messages sent while disconnected are lost;
//  - results never move backwards (Finished is never replaced by Running), so a late message
//    or a snapshot older than a message cannot undo newer state.
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import { useEffect, useRef, useState, useSyncExternalStore } from 'react'
import type { Result, RunSummary } from './api'

export type LiveState = 'connecting' | 'live' | 'reconnecting' | 'offline'

let connection: HubConnection | null = null
let state: LiveState = 'connecting'
const stateListeners = new Set<() => void>()
const watches = new Map<string, number>()         // group key -> number of components watching it
const resyncListeners = new Set<() => void>()     // pages that reload their snapshot after a reconnect

function setState(next: LiveState) {
  state = next
  stateListeners.forEach((l) => l())
}

async function joinGroups() {
  if (connection?.state !== HubConnectionState.Connected) return
  for (const key of watches.keys()) await invokeWatch(key, true)
}

async function invokeWatch(key: string, join: boolean) {
  if (connection?.state !== HubConnectionState.Connected) return
  try {
    if (key === 'runs') { if (join) await connection.invoke('WatchRuns') }
    else await connection.invoke(join ? 'WatchRun' : 'UnwatchRun', Number(key.slice(4)))
  } catch { /* the next reconnect re-joins */ }
}

function getConnection(): HubConnection {
  if (connection) return connection
  connection = new HubConnectionBuilder()
    .withUrl('/hubs/runs')
    // Never give up: retry quickly first, then every 5 s until the API is back.
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (ctx) => [0, 1000, 2000][ctx.previousRetryCount] ?? 5000 })
    .configureLogging(LogLevel.Warning)
    .build()
  connection.onreconnecting(() => setState('reconnecting'))
  connection.onreconnected(async () => {
    setState('live')
    await joinGroups()
    resyncListeners.forEach((l) => l())
  })
  connection.onclose(() => { setState('offline'); setTimeout(start, 5000) })
  const start = async () => {
    try {
      setState(state === 'offline' ? 'reconnecting' : 'connecting')
      await connection!.start()
      setState('live')
      await joinGroups()
      resyncListeners.forEach((l) => l())
    } catch {
      setState('offline')
      setTimeout(start, 5000)
    }
  }
  void start()
  return connection
}

/** Connection state for the "Live" indicator. */
export function useLiveState(): LiveState {
  getConnection()
  return useSyncExternalStore(
    (cb) => { stateListeners.add(cb); return () => stateListeners.delete(cb) },
    () => state,
  )
}

function useWatch(key: string | null) {
  useEffect(() => {
    if (!key) return
    getConnection()
    const count = watches.get(key) ?? 0
    watches.set(key, count + 1)
    if (count === 0) void invokeWatch(key, true)
    return () => {
      const left = (watches.get(key) ?? 1) - 1
      if (left > 0) { watches.set(key, left); return }
      watches.delete(key)
      if (key !== 'runs') void invokeWatch(key, false)
    }
  }, [key])
}

function useHubEvent<T>(event: string, handler: (payload: T) => void) {
  const ref = useRef(handler)
  useEffect(() => { ref.current = handler })
  useEffect(() => {
    const conn = getConnection()
    const listener = (payload: T) => ref.current(payload)
    conn.on(event, listener)
    return () => conn.off(event, listener)
  }, [event])
}

/** Called after every (re)connect, so the page reloads what it may have missed. */
export function useResync(reload: () => void) {
  const ref = useRef(reload)
  useEffect(() => { ref.current = reload })
  useEffect(() => {
    const listener = () => ref.current()
    resyncListeners.add(listener)
    return () => { resyncListeners.delete(listener) }
  }, [])
}

/** Every run's summary changes (runs list, dashboard). */
export function useRunsFeed(onRun: (run: RunSummary) => void) {
  useWatch('runs')
  useHubEvent<RunSummary>('runChanged', onRun)
}

/** One run: its summary, its results and its console lines. */
export function useRunFeed(
  runId: number,
  handlers: { onRun: (run: RunSummary) => void; onResult: (r: Result) => void; onConsole: (line: string) => void },
) {
  useWatch(`run-${runId}`)
  useHubEvent<RunSummary>('runChanged', (run) => { if (run.id === runId) handlers.onRun(run) })
  useHubEvent<Result>('resultChanged', (r) => { if (r.runId === runId) handlers.onResult(r) })
  useHubEvent<{ runId: number; line: string }>('console', (c) => { if (c.runId === runId) handlers.onConsole(c.line) })
}

const rank: Record<Result['status'], number> = { Queued: 0, Running: 1, Finished: 2 }

/** Merge a result into a list by id; never move a result backwards. */
export function mergeResult(list: Result[], next: Result): Result[] {
  const i = list.findIndex((r) => r.id === next.id)
  if (i === -1) return [...list, next]
  if (rank[next.status] < rank[list[i].status]) return list
  const copy = list.slice()
  copy[i] = next
  return copy
}

/** A value that re-renders on an interval, for "running for 12 s" style labels. */
export function useNow(intervalMs: number, active = true): number {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!active) return
    const id = setInterval(() => setNow(Date.now()), intervalMs)
    return () => clearInterval(id)
  }, [intervalMs, active])
  return now
}
