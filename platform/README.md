# OffenderWatch — Test Management Platform (Part 5)

A small full-stack application that runs the Part 3 automation suite, streams its progress live,
and keeps the full history of every test.

- **Back end:** ASP.NET Core Web API (.NET 10 LTS, C#), Swagger, EF Core + SQLite
- **Front end:** React + Vite *(step 6)*
- **Real-time:** SignalR *(step 4)*

> Work in progress. Sections marked *(step n)* are filled in as the platform is built.

## 1. Run the API

Requires the **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`). `global.json` pins the
SDK major version. .NET 10 was chosen because it is the current long-term-support release;
.NET 9 left support in November 2026.

```powershell
cd platform
dotnet tool restore                       # installs the pinned dotnet-ef tool (only needed for migrations)
dotnet run --project server\TestPlatform.Api
```

- API: <http://localhost:5080>, Swagger UI: <http://localhost:5080/swagger>
- On startup the API creates or upgrades the database from the EF Core migrations, so a clean
  machine needs no separate database step.

## 2. Database

SQLite file: `server/TestPlatform.Api/data/platform.db` (path set by `ConnectionStrings:Platform`
in `appsettings.json`). The schema is created by the EF Core migrations in
`server/TestPlatform.Api/Data/Migrations`. The same schema as plain SQL is in
`server/schema.sql`, regenerated with:

```powershell
dotnet ef migrations script --project server\TestPlatform.Api -o server\schema.sql
```

| Table | Holds | Notes |
|---|---|---|
| `Environments` | name, base URL, default flag | TM-01. Name unique among active environments; the database allows only one default. An environment with runs is **archived**, not deleted. |
| `Runs` | one execution of the suite | TM-02. Stores a **copy** of the environment name and URL, so editing an environment never rewrites what a past run tested. |
| `TestCases` | one row per test scenario | Keyed by the runner's stable id (pytest node id). History groups by this row (TM-04). |
| `TestResults` | one scenario in one run | Status `Queued → Running → Finished`, plus an outcome: `Passed`, `Failed`, `Error`, `ExpectedFail`, `UnexpectedPass`, `Skipped`, `NotRun`. Expected failures keep their `BUG-xx`. |
| `Evidence` | metadata of evidence files | TM-08. Path, size, content type and SHA-256 of each file stored on disk. |
| `TestData` | data a scenario created on the target | TM-06. Which run and test created which offender / location point, and its clean-up status. |

**Append-only history (TM-05).** `PlatformDbContext` rejects (HTTP 409) any attempt to delete a
run, result, test case, evidence or test-data record, to change stored evidence, or to change a
result once it is finished. All foreign keys are `RESTRICT`, so the database itself also refuses
to delete a parent that history points to.

## 3. API overview

| Endpoint | TM | Purpose |
|---|---|---|
| `GET/POST /api/environments`, `GET/PUT/DELETE /api/environments/{id}` | 01 | Manage environments. `DELETE` removes an unused environment (204) or archives one with runs (200). |
| `POST /api/environments/{id}/default` | 01 | Make an environment the default for new runs. |
| `GET /api/runs`, `GET /api/runs/{id}` | 02 | Runs list (newest first, with totals and duration) and one run with every scenario result and its evidence. |
| `GET /api/evidence/{id}` | 08 | Download an evidence file. |
| `GET /api/test-data?environmentId=&runId=&status=` | 06 | Accumulated test data, with the run and scenario that created it. |

No URL of the application under test is hard-coded anywhere: environments are created in the
UI or through this API.

## 4. Reporting contract (how a runner reports into the platform)

The suite **pushes** its progress while it executes. The contract is plain REST and does not
depend on pytest: scenarios are addressed by the runner's own stable id (`externalId`, for pytest
the node id), so a runner never needs to know the platform's database ids.

| # | Call | Effect |
|---|---|---|
| 1 | `POST /api/runs` `{environmentId?, trigger, runner?}` | Creates a **Queued** run. Without `environmentId` the default environment is used. The environment's name and URL are copied onto the run. |
| 2 | `POST /api/runs/{id}/start` | Run → **Running**. Optional: the first scenario event also starts it. |
| 3 | `POST /api/runs/{id}/scenarios` `{scenarios: [{externalId, name, layer, testCaseRefs, requirements}]}` | Every collected scenario becomes **Queued**. |
| 4 | `POST /api/runs/{id}/scenarios/started` `{externalId}` | Scenario → **Running**. |
| 5 | `POST /api/runs/{id}/scenarios/finished` `{externalId, outcome, durationMs, bugRef, failureMessage, stackTrace}` | Scenario → **Finished**, and its result is frozen. A scenario that was not collected can be reported here if it is described inline. |
| 6 | `POST /api/results/{resultId}/evidence` (multipart: `kind`, `file`) | Attaches a log, screenshot or request/response file. |
| – | `POST /api/runs/{id}/test-data` `{kind, externalId, parentExternalId?, scenarioExternalId?}` | Registers data a scenario created on the target (TM-06). Can be called at any point while the run is open; registering the same record twice is harmless. |
| 7 | `POST /api/runs/{id}/finish` `{status: Completed \| Stopped \| Aborted}` | Ends the run. Scenarios that never finished become **NotRun**, and the totals are stored. |

**Outcomes and totals.** A runner reports one of `Passed`, `Failed`, `Error`, `ExpectedFail`,
`UnexpectedPass`, `Skipped`. `NotRun` is set only by the platform, when a run ends early.

| Total | Counts | Why |
|---|---|---|
| Passed | `Passed` | |
| **Failed** | `Failed` + `Error` + `UnexpectedPass` | Everything nobody expected. An unexpected pass means a known bug may be fixed, or the test stopped testing; someone must look (same rule as `xfail_strict` in Part 3). |
| **Expected fail** | `ExpectedFail` | Fails because of a documented bug (`bugRef`, e.g. `BUG-04`). Counted apart, so it never looks like a new failure (§5.2). |
| Skipped / Not run | `Skipped` / `NotRun` | |

**Frozen history.** A finished run accepts no more events or evidence (409), a finished scenario
cannot be reported again (409), and a later run of the same test creates a new result row; it
never touches an earlier one.

### The pytest side (`automation/platform_reporter.py`)

**Integration model: Push (§5.2).** A pytest plugin reports each event the moment pytest
raises it. The alternative, Orchestrated (parse the runner's output stream), was rejected for
these reasons:

- **Live states come straight from pytest's hooks.** Collection finished → all *Queued*;
  `pytest_runtest_logstart` → *Running*; the reports of setup, call and teardown → the result.
  Nothing is parsed from console text, so a change of output format cannot break the platform.
- **Expected failures keep their meaning.** pytest itself decides xfail, strict XPASS and skip.
  The plugin maps that decision 1:1 onto `ExpectedFail` / `UnexpectedPass` / `Skipped`, and
  takes `BUG-xx` from the xfail reason.
- **Evidence exists only inside the test process.** That means the Playwright `page` (for a
  screenshot taken *before* teardown closes it), each request/response the client makes, and
  the ids of the data a test created.
- **Data from a stopped run is still known.** Test data is registered when the API creates it,
  not at clean-up. If a run is killed, the `cleanup` fixture never runs, but the platform
  still knows what to delete (TM-06).

The platform still **starts** pytest itself (step 4), so a run can be started and stopped
from the UI. Only the reporting direction is push.

| Captured | How |
|---|---|
| Layer, TC ids, requirement ids | `api` / `ui` markers, and the first docstring line `TC-xx \| FR-xx, API-xx` |
| Outcome | setup / call / teardown reports: setup error → `Error`, xfail → `ExpectedFail`, `[XPASS(strict)]` → `UnexpectedPass`, teardown error after a pass → `Error` |
| Failure message + stack trace | the exception (`exconly`) and pytest's full failure report |
| Log | each phase with its result and duration, captured stdout / stderr / logging, every HTTP call (`[http] POST … -> 201`), and the failure, in execution order |
| UI screenshot | taken while the page is still open: when the test body ends (final state), or at the failure (`FailureScreenshot`) |
| API request/response | every call the scenario made, as JSON. `final` = the last call of the **test body**. For a failure, that is the request/response just before the failing assertion. The clean-up `DELETE` in teardown is never taken for the call under test. |
| Test data | every `POST /api/offenders` or `…/locations` answered with `201`, attributed to the run and the scenario. A bug that accepts an invalid payload (BUG-04…07, BUG-13) still creates data, so that data is registered too. |

The application returns no id for a created location point. Such a point is recorded as
`{offenderId}@{timestamp}`, which is enough to show it and attribute it.

**Safety rules.** The plugin never fails a test: if the platform is unreachable it warns and
the suite goes on. It refuses to report into a run whose environment URL differs from
`--base-url` (the run is aborted, exit code 4), so a run never claims to have tested a URL it
did not test.

## 5. Evidence storage (TM-08)

Evidence files are stored **on disk**, under `server/TestPlatform.Api/artifacts/{runId}/{resultId}/`,
with their metadata in the `Evidence` table: kind, content type, size and **SHA-256**.

Why on disk and not as blobs in SQLite:
- Screenshots are the bulk of the data. Kept out of the database, the database stays small, and
  history queries never read image bytes.
- The files can be opened, copied or attached without the platform.
- Integrity does not depend on where the bytes live: the SHA-256 is recorded at upload and
  checked again on **every** download. The response header `X-Evidence-Integrity` is `verified`,
  or `MODIFIED` if the file was changed after it was stored.

Immutability:
- Each upload creates a new file (`FileMode.CreateNew`, never overwritten), which is then set
  read-only. Evidence rows cannot be updated or deleted (append-only guard).
- Evidence is accepted only while its run executes. Once the run has finished, its evidence is
  closed.
- The file name and extension come from the content type and a generated id, never from the
  uploaded file name. Allowed types: PNG, JPEG, plain text and JSON, up to 20 MB each.
