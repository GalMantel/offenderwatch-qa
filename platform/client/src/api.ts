// Types mirror the API's DTOs (server/TestPlatform.Api/Contracts). Enums travel as strings.

export type RunStatus = 'Queued' | 'Running' | 'Completed' | 'Stopped' | 'Aborted'
export type RunTrigger = 'Manual' | 'Api' | 'Scheduled'
export type ResultStatus = 'Queued' | 'Running' | 'Finished'
export type Outcome = 'Passed' | 'Failed' | 'Error' | 'ExpectedFail' | 'UnexpectedPass' | 'Skipped' | 'NotRun'
export type Layer = 'Unknown' | 'Api' | 'Ui'
export type EvidenceKind = 'Log' | 'Screenshot' | 'FailureScreenshot' | 'HttpExchange'
export type HealthState = 'Passing' | 'KnownBug' | 'Failing'
export type Transition = 'None' | 'Regression' | 'Recovery' | 'KnownBugAppeared' | 'BugFixed'
export type Decision = 'Go' | 'NoGo' | 'NoData'
export type CleanupStatus = 'Pending' | 'Deleted' | 'AlreadyGone' | 'Blocked' | 'Failed'

export interface Environment {
  id: number; name: string; baseUrl: string; isDefault: boolean; isArchived: boolean
  runCount: number; createdAt: string; updatedAt: string
}

export interface RunTotals {
  total: number; passed: number; failed: number; expectedFailed: number
  skipped: number; notRun: number; pending: number
}

export interface RunSummary {
  id: number; environmentId: number; environmentName: string; baseUrl: string
  status: RunStatus; statusReason: string | null; trigger: RunTrigger; runner: string | null
  createdAt: string; startedAt: string | null; finishedAt: string | null; durationMs: number | null
  totals: RunTotals; codeVersion: string | null
}

export interface Evidence {
  id: number; kind: EvidenceKind; contentType: string; sizeBytes: number; sha256: string; createdAt: string; url: string
}

export interface Result {
  id: number; runId: number; testCaseId: number; externalId: string; name: string; layer: Layer
  testCaseRefs: string | null; requirements: string | null
  status: ResultStatus; outcome: Outcome | null
  startedAt: string | null; finishedAt: string | null; durationMs: number | null
  bugRef: string | null; failureMessage: string | null; stackTrace: string | null
  evidence: Evidence[]
}

export interface RunDetail { run: RunSummary; results: Result[] }

export interface TestCase {
  id: number; externalId: string; name: string; layer: Layer
  testCaseRefs: string | null; requirements: string | null; firstSeenAt: string
}

export interface Streak {
  currentState: HealthState | null; since: string | null; sinceRunId: number | null; streakLength: number
  lastPassedAt: string | null; lastPassedRunId: number | null
  lastFailedAt: string | null; lastFailedRunId: number | null
  executions: number; regressions: number; recoveries: number
}

export interface Flakiness {
  isFlaky: boolean; flips: number; changesWithCodeChange: number; changesUnknownVersion: number
  window: number; executionsConsidered: number
}

export interface EnvironmentState {
  environmentId: number; environmentName: string; latestOutcome: Outcome | null
  latestRunId: number | null; latestAt: string | null; streak: Streak; flakiness: Flakiness
}

export interface FlakyTest {
  testCaseId: number; name: string; layer: Layer; environmentId: number; environmentName: string
  flips: number; executionsConsidered: number
}

export interface TestSummary { test: TestCase; environments: EnvironmentState[] }

export interface HistoryEntry {
  resultId: number; runId: number; at: string; runStatus: RunStatus; trigger: RunTrigger
  outcome: Outcome; state: HealthState | null; transition: Transition; transitionNote: string | null
  durationMs: number | null; bugRef: string | null; failureMessage: string | null; evidenceCount: number
  codeVersion: string | null
}

export interface EnvironmentHistory {
  environmentId: number; environmentName: string; streak: Streak
  latestOutcome: Outcome | null; latestRunId: number | null; entries: HistoryEntry[]; flakiness: Flakiness
}

export interface TestHistory { test: TestCase; environments: EnvironmentHistory[] }

export interface TrendPoint {
  runId: number; environmentId: number; environmentName: string; at: string; status: RunStatus
  executed: number; passed: number; failed: number; expectedFailed: number
  passRate: number; expectedRate: number
}

export interface FailingTest {
  testCaseId: number; name: string; layer: Layer; testCaseRefs: string | null; requirements: string | null
  environmentId: number; environmentName: string
  outcome: Outcome; bugRef: string | null; failureMessage: string | null
  failingSince: string; failingSinceRunId: number; failingForRuns: number
  lastPassedAt: string | null; lastPassedRunId: number | null
  latestRunId: number; latestResultId: number
}

export interface Verdict {
  decision: Decision; summary: string; reasons: string[]; notes: string[]
  basedOnRunId: number | null; defectSource: string | null
}

export interface EnvironmentOverview {
  environmentId: number; environmentName: string; baseUrl: string; isDefault: boolean
  latestRun: RunSummary | null; latestFinishedRun: RunSummary | null; verdict: Verdict
}

export interface Dashboard {
  generatedAt: string; environments: EnvironmentOverview[]; trend: TrendPoint[]; currentlyFailing: FailingTest[]
  flakyTests: FlakyTest[]
}

export interface TestData {
  id: number; runId: number; environmentId: number; environmentName: string; baseUrl: string
  testCaseId: number | null; scenarioName: string | null
  kind: 'Offender' | 'Location'; externalId: string; parentExternalId: string | null
  createdAt: string; cleanupStatus: CleanupStatus; cleanedAt: string | null; cleanupNote: string | null
}

export interface CleanupReport {
  environmentId: number; environmentName: string; processed: number
  deleted: number; alreadyGone: number; blocked: number; failed: number
}

export type ComparisonGroup = 'Regressed' | 'Recovered' | 'New' | 'Missing' | 'NotComparable' | 'OtherChange' | 'Unchanged'

export interface ComparisonRow {
  testCaseId: number; externalId: string; name: string; layer: Layer
  testCaseRefs: string | null; requirements: string | null
  baseOutcome: Outcome | null; baseResultId: number | null; baseBugRef: string | null
  headOutcome: Outcome | null; headResultId: number | null; headBugRef: string | null; headFailureMessage: string | null
  group: ComparisonGroup; transition: Transition
}

export interface RunComparison {
  base: RunSummary; head: RunSummary; sameEnvironment: boolean; sameCode: boolean | null
  counts: Record<ComparisonGroup, number>; rows: ComparisonRow[]
}

/** An API refusal (4xx/5xx), carrying the server's ProblemDetails title or validation errors. */
export class ApiError extends Error {
  readonly status: number
  readonly errors: Record<string, string[]>
  constructor(status: number, message: string, errors: Record<string, string[]> = {}) {
    super(message)
    this.status = status
    this.errors = errors
  }
}

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const response = await fetch(path, {
    method,
    headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const text = await response.text()
  const data = text && response.headers.get('content-type')?.includes('json') ? JSON.parse(text) : text
  if (!response.ok) {
    const errors = (data && typeof data === 'object' && data.errors) || {}
    const flat = Object.values(errors as Record<string, string[]>).flat()
    const message = flat.length ? flat.join(' ') : (data && typeof data === 'object' && data.title) || `HTTP ${response.status}`
    throw new ApiError(response.status, message, errors)
  }
  return data as T
}

const qs = (params: Record<string, string | number | boolean | undefined | null>) => {
  const entries = Object.entries(params).filter(([, v]) => v !== undefined && v !== null && v !== '')
  return entries.length ? '?' + new URLSearchParams(entries.map(([k, v]) => [k, String(v)])).toString() : ''
}

export const api = {
  environments: (includeArchived = false) => request<Environment[]>('GET', `/api/environments${qs({ includeArchived: includeArchived || undefined })}`),
  createEnvironment: (body: { name: string; baseUrl: string; isDefault: boolean }) => request<Environment>('POST', '/api/environments', body),
  updateEnvironment: (id: number, body: { name: string; baseUrl: string; isDefault: boolean }) => request<Environment>('PUT', `/api/environments/${id}`, body),
  setDefaultEnvironment: (id: number) => request<Environment>('POST', `/api/environments/${id}/default`),
  deleteEnvironment: (id: number) => request<Environment | ''>('DELETE', `/api/environments/${id}`),

  runs: (environmentId?: number, limit = 100) => request<RunSummary[]>('GET', `/api/runs${qs({ environmentId, limit })}`),
  run: (id: number) => request<RunDetail>('GET', `/api/runs/${id}`),
  launch: (body: { environmentId?: number; marker?: string }) => request<RunSummary>('POST', '/api/runs/launch', body),
  stop: (id: number) => request<RunSummary>('POST', `/api/runs/${id}/stop`),
  console: (id: number) => request<string>('GET', `/api/runs/${id}/console`),
  compare: (head: number, base?: number) => request<RunComparison>('GET', `/api/runs/compare${qs({ head, base })}`),

  tests: (environmentId?: number) => request<TestSummary[]>('GET', `/api/tests${qs({ environmentId })}`),
  history: (id: number, environmentId?: number) => request<TestHistory>('GET', `/api/tests/${id}/history${qs({ environmentId })}`),
  dashboard: () => request<Dashboard>('GET', '/api/dashboard'),

  testData: (params: { environmentId?: number; runId?: number; status?: CleanupStatus } = {}) =>
    request<TestData[]>('GET', `/api/test-data${qs(params)}`),
  cleanTestData: (environmentId: number) => request<CleanupReport>('POST', '/api/test-data/clean', { environmentId }),

  evidenceText: async (url: string) => (await fetch(url)).text(),
}
