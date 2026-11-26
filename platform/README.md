# OffenderWatch — Test Management Platform (Part 5)

A small full-stack application that runs the Part 3 automation suite, streams its progress live,
and keeps the full history of every test.

- **Back end:** ASP.NET Core Web API (.NET 10 LTS, C#), Swagger, EF Core + SQLite
- **Front end:** React 19 + TypeScript + Vite, React Router, the official SignalR client. Charts are hand-written SVG; no UI library.
- **Real-time:** SignalR
- **Integration:** push. A pytest plugin in the Part 3 suite reports each event as it happens (section 4).

![Dashboard with the recorded runs](docs/screenshots/dashboard.png)

| Req | Where it is met | Section |
|---|---|---|
| TM-01 Environments | *Environments* page, `/api/environments`; a run stores the URL it tested | 3, 6 |
| TM-02 Run execution & management | *Runs* page (start), *Run* page (watch, **Stop**, per-scenario results) | 6 |
| TM-03 Real-time progress | SignalR hub `/hubs/runs`, fed by the plugin while pytest executes | 4, 6 |
| TM-04 Test history | *Tests* and *Test history* pages: regression, recovery, failing since | 7 |
| TM-05 Persistence | SQLite + EF Core migrations (`schema.sql` too); append-only guard | 2 |
| TM-06 Test data lifecycle | Registered on creation; *Clean test data* with two seed guards | 9 |
| TM-07 Summary dashboard | Landing page: latest run per environment, trend, failing now, GO / NO-GO | 8 |
| TM-08 Evidence | Logs, screenshots and request/response per scenario, on disk + SHA-256 | 4, 5 |
| §5.4 Recorded runs | `database/platform.db` + `artifacts/`: 17 runs, 2 environments, a regression and a recovery, a flaky test | 10 |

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
- To start runs from the platform, the Part 3 suite must be installed first (its `.venv`, see
  `automation/README.md`). The API finds it through the `Runner` settings in `appsettings.json`:

| Setting | Default | Meaning |
|---|---|---|
| `Runner:WorkingDirectory` | `../../../automation` | The suite's folder, relative to the API project |
| `Runner:Python` | `.venv/Scripts/python.exe` | The interpreter, relative to the suite's folder. On macOS/Linux: `.venv/bin/python` |
| `Runner:PlatformUrl` | *(empty)* | The URL the plugin reports back to. Empty means the API's own listening address |
| `Runner:AllowedMarkers` | `api`, `ui` | The only values a user can pick to run one layer. No free-form arguments reach the command line |

### Run the web app

Requires **Node.js 20+** (verified on 22). In a second terminal:

```powershell
cd platform\client
npm install
npm run dev
```

Open <http://localhost:5173>. The dev server forwards `/api` and `/hubs` to the API on
`http://localhost:5080`, so the browser talks to a single origin and the SignalR WebSocket
needs no CORS setup. To use another API address, set `PLATFORM_API` (e.g.
`$env:PLATFORM_API="http://localhost:6000"`).

| Page | Requirement | What it answers |
|---|---|---|
| **Dashboard** (`/`) | TM-07 | Per environment: **GO / NO-GO** with its reasons and the run it is based on; any run in progress. Pass rate across runs. The tests **failing now**, how long each has been failing, and when each last passed. |
| **Runs** (`/runs`) | TM-02 | **Start a run** (environment + full suite / API only / UI only). Every run: environment, status (and why it ended), trigger, start, end, duration, totals. Updates live. |
| **Compare** (`/compare`) | B-02 | Two runs test by test: regressed, recovered, new, missing, and totals before → after. |
| **Run** (`/runs/:id`) | TM-02, 03, 08 | Live: each scenario moves Queued → Running → result; totals and a progress bar update; pytest's console streams. **Stop run** button. Each scenario opens to its duration, failure message, stack trace and **evidence**: screenshot, log, and request/response, each marked "unchanged since stored" from its SHA-256 check. Works the same for past runs. |
| **Tests** (`/tests`) | TM-04 | Every test's current state on each environment: passing / known bug / failing, for how long, and whether it ever changed. |
| **Test history** (`/tests/:id`) | TM-04, 08 | One test across all runs, oldest → newest: a strip of results with ▼ regression / ▲ recovery marks, a headline ("failing unexpectedly for 2 days, since run #12; last passed run #11"), and every past result linking to its evidence. |
| **Test data** (`/test-data`) | TM-06 | The data scenarios created, with the run and scenario that created each record, and the **Clean test data** button (section 9). |
| **Environments** (`/environments`) | TM-01 | Add, edit, make default, delete (or archive, when the environment has runs). |

Design choices for a non-technical reader:
- **Status is never colour alone.** Every badge has an icon and a word (✓ Passed, ✕ Failed,
  ◆ Known bug, ? Unexpected pass, ○ Not run), and the colours are the reserved status colours.
- **"Unexpected failures" and "known bugs" are always separate,** in every total, filter and
  page. A known bug is the expected result while it is open, so it is never shown as a new
  problem.
- **The pass-rate chart** has one y-axis (0–100 %), one line per environment, a legend and a
  label on each line's end, a hover tooltip, and a **table view** of the same numbers. Only
  completed runs are plotted, because a stopped run's rate covers part of the suite. The
  palette was validated for colour-blind separation and contrast, in light and dark mode.
- **Dates are DD/MM/YYYY,** the product's own convention (FR-06), in the viewer's time zone.
- **Live with a safety net:** a "Live" indicator shows the connection state. After a reconnect
  every page reloads its data, and results never move backwards, so a late message cannot
  undo newer state.

## 2. Database

SQLite file: `server/TestPlatform.Api/database/platform.db` (path set by `ConnectionStrings:Platform`
in `appsettings.json`; its own folder, because Windows paths ignore case and `data/` would land in
the code folder `Data/`). The schema is created by the EF Core migrations in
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
| `POST /api/runs/launch` `{environmentId?, marker?}` | 02 | Start the suite from the platform against an environment. Returns 202 with the queued run at once; progress streams over SignalR. |
| `POST /api/runs/{id}/stop` | 02 | Stop a run mid-way (see section 6). |
| `GET /api/runs`, `GET /api/runs/{id}` | 02 | Runs list (newest first, with totals and duration) and one run with every scenario result and its evidence. |
| `GET /api/runs/{id}/console` | 02 | Full pytest console output of a run the platform started. |
| SignalR hub `/hubs/runs` | 03 | Live progress (see section 6). |
| `GET /api/tests?environmentId=` | 04 | Every test with its current state on each environment: latest outcome, current streak, last passed. |
| `GET /api/tests/{id}/history?environmentId=` | 04 | One test's results across all runs, oldest → newest, per environment, with transitions marked (see section 7). |
| `GET /api/dashboard?trendLimit=30` | 07 | Latest run and go / no-go verdict per environment, the pass-rate trend, and the currently failing tests. |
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

The platform still **starts** pytest itself (section 6), so a run can be started and stopped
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
- The committed `artifacts/` folder is marked `binary` in `.gitattributes`. Otherwise git on
  Windows would rewrite the line endings of every log and JSON file on checkout, and the
  integrity check would rightly flag them as changed. Before committing, each of the 321
  committed files was checked against its recorded SHA-256.

## 6. Starting, stopping and watching runs (TM-02, TM-03)

### Run lifecycle

`POST /api/runs/launch` creates a **Queued** run with trigger `Manual`. It then starts
`python -m pytest --base-url <the run's URL>` in the suite's folder as a child process, with
`PLATFORM_URL` and `PLATFORM_RUN_ID` set. The plugin then reports the run as it executes
(section 4).

| Situation | What the platform does | Run ends as |
|---|---|---|
| pytest finishes normally | The plugin reports the end of the run. | `Completed` |
| **Stop** pressed | Kills the **whole process tree** (pytest and its browser), waits for it to exit, then ends the run. Scenarios that never finished become `NotRun`; results already reported stay as they are. | `Stopped` ("Stopped by user.") |
| pytest crashes or is killed from outside | The exit monitor sees the process end without the end of the run having been reported. | `Aborted` ("pytest exited with code N …") |
| The platform shuts down normally | Kills its running suites first, so no pytest outlives the platform. | `Aborted` ("The platform shut down …") |
| The platform crashes mid-run | At the next startup, every run the platform started that is still open has lost its process. | `Aborted` ("The platform restarted …") |
| A run pushed by an external runner stops reporting | There is no process to kill. **Stop** closes the run, so it never stays "Running" forever. | `Stopped` |

Rules worth knowing:
- **One platform-started run at a time** (a second launch gets 409). The suite writes shared
  report files, and several tests compare global totals before and after an action, so two
  runs at once would make each other fail.
- **Stop is idempotent.** Stopping a run that has already ended returns 200 with the run as it
  ended. A double click, or a Stop that lands just as the run completes, is not an error.
- pytest reports the end of the run a moment before its process exits. **Start** right after a
  run completes waits for that exit, instead of failing with "still executing".
- Only the environment's recorded URL and an allow-listed marker are put on the command line.
  `ArgumentList` passes each value as-is, so nothing is shell-parsed.

### Real-time: SignalR hub `/hubs/runs`

| Direction | Message | Purpose |
|---|---|---|
| client → server | `WatchRuns()` | Receive every run's summary changes (runs list, dashboard). |
| client → server | `WatchRun(runId)` / `UnwatchRun(runId)` | Receive one run's scenario results and console output. |
| server → client | `runChanged(run)` | The run's full summary: status, reason, live totals. |
| server → client | `resultChanged(result)` | One scenario's full state: `Queued → Running → Finished`, outcome, evidence. |
| server → client | `console({runId, line})` | One line of pytest's console output, in order. Also saved to `artifacts/{runId}/console.log`. |

The real-time design:
- **The database first, then the broadcast.** A message is sent only after its change is saved.
  Whatever a client sees can always be reloaded.
- **Full state, never deltas.** Every message carries the whole run or result. A client applies
  it by id, and never moves a result backwards (`Finished` is never replaced by `Running`). So
  duplicate or late messages are harmless.
- **Reconnect.** After a reconnect the client re-joins its groups and reloads the run over REST
  (`GET /api/runs/{id}`). Results that finished while it was disconnected come from that
  snapshot, and later ones come live.
- **Live, not replayed.** Each message is sent the moment pytest reports the event (section 4).
  The test of step 4 measured results arriving spread across the whole run.

## 7. Test history and transitions (TM-04)

History is **per test and per environment**. A test that passes on one instance and fails on
another has two separate histories: comparing them would report "transitions" that are only
differences between two systems. Nothing about history is stored. It is computed on every
request from the append-only results, so it can never disagree with them
(`Services/HistoryAnalyzer.cs`, pure logic without database access; `Services/HistoryService.cs`).

**Each result is compared with what is expected of the test.** This is the same idea as
`xfail_strict` in Part 3:

| State | Outcomes | Meaning |
|---|---|---|
| **Passing** | `Passed` | The requirement is met. |
| **Known bug** | `ExpectedFail` | It fails because of its documented `BUG-xx`. This is expected while the bug is open, so it is *not* a failure of the build. |
| **Failing** | `Failed`, `Error`, `UnexpectedPass` | Nobody expected this. An unexpected pass counts: the bug may be fixed, or the test stopped testing; someone must look. |
| *(not executed)* | `Skipped`, `NotRun` | Shown in the timeline, but never causes or hides a transition. |

| Transition | From → to | Shown as |
|---|---|---|
| **Regression** | Passing or Known bug → **Failing** | "Started failing unexpectedly", or for an `UnexpectedPass` "Passed although marked as BUG-xx: retest the bug" |
| **Recovery** | **Failing** → Passing or Known bug | "Passing again" / "Back to its expected result (BUG-xx)" |
| Known bug appeared | Passing → Known bug | The test now fails because of a documented bug. |
| Bug fixed | Known bug → Passing | The bug was fixed, and its `xfail` mark was removed. |

Each result is compared with the previous **executed** result of the same test on the same
environment. The **current streak** answers the TM-04 questions at a glance:
- `currentState` + `since` + `streakLength` answer "failing since 26/11, 3 runs".
- `lastPassedAt` / `lastPassedRunId` answer "when did it last pass?".
- `regressions` / `recoveries` count how often it changed state. This is the basis for
  flakiness (bonus B-01).

Example: the Part 3 BUG-15 test, before its timing race was fixed, would show
`ExpectedFail → UnexpectedPass → ExpectedFail`. That is a **regression** ("passed although
marked as BUG-15") followed by a **recovery** ("back to its expected result"). This is how the
race was found.

## 8. Summary dashboard and go / no-go verdict (TM-07)

`GET /api/dashboard` returns:
- **for each active environment:** its latest run (running or not), its latest finished run,
  and the **verdict** for it;
- **the pass-rate trend** over the last finished runs, oldest → newest:
  - `passRate` = passed ÷ executed;
  - `expectedRate` = (passed + expected failures) ÷ executed, the share of tests behaving as
    expected;
  - skipped and not-run results are not "executed";
- **the currently failing tests:** those whose latest executed result is *Failing*, with
  "failing since" (the first failure of the current streak), how many runs that streak lasted,
  and when the test last passed. Longest-failing first.

**Verdict rule:** the same rule as the Part 4 dashboard, applied to the latest **finished** run
of each environment. **NO-GO** if any of these holds, otherwise **GO**:
1. the latest run did not complete (stopped or aborted: its evidence is incomplete);
2. it has unexpected failures (`Failed`, `Error`, `UnexpectedPass`);
3. a requirement has a failing test (`Failed`, `Error`, or `ExpectedFail`, since a known bug
   still violates its requirement);
4. a Critical or High defect is not Closed.

**Defects come from the same file as Part 4,** `automation/docs/bugs.csv` (setting
`Verdict:BugsCsv`). The platform does not keep a second copy of the bug list that could drift
from the bug reports. It reads the file on every request: edit a bug's status, and the verdict
follows. It also **cross-checks** the file against the automation:
- "BUG-xx is Closed in the register, but its test still reproduces it";
- "BUG-xx is Open, but its test passed: retest it".

If the file is missing, the verdict says so instead of silently ignoring defects. Manual test
cases (Part 1) are outside the platform; the verdict notes this.

## 9. Test data and "Clean test data" (TM-06)

**Registration.** The plugin registers every offender and location point the application's API
creates (a `201`) **the moment it is created**. Each record is attributed to its run and to the
scenario that created it (section 4). Data created by a bug, for example an invalid payload
accepted with `201` (BUG-04…07, BUG-13), is registered too. Because registration does not wait for
clean-up, data left behind by a **stopped or crashed** run is still known.

**Clean test data** (`POST /api/test-data/clean {environmentId}`, button on the *Test data*
page) deletes that data on the environment through the application's own API:

| Record | What the clean-up does | Ends as |
|---|---|---|
| Offender a run left behind | `DELETE /api/offenders/{id}` → `204` | **Deleted** |
| Offender the test already deleted | `DELETE` → `404` | **Already gone** (the usual case: the suite's `cleanup` fixture deletes its own data) |
| Location point | The API has **no endpoint** to delete a point (`405`), and deleting its offender should remove it (FR-05) but does not (**BUG-10**). The clean-up looks the point up in its offender's trail by its timestamp. | **Cannot be deleted** (still stored, with the BUG-10 explanation) or **Already gone** |
| Seeded offender, or a point of one | Never sent to the API. | **Cannot be deleted** ("seeded test data: protected") |

**The seeded data is protected twice, by independent guards:**
1. **Selection.** The clean-up works only from records that runs registered as created by
   them. It never lists or searches the application's data, so it cannot pick up anything the
   platform did not create.
2. **The delete call.** `TargetAppClient`, the platform's only code that changes the
   application, refuses to delete an offender in `Cleanup:ProtectedOffenderIds` (1–11)
   **before any request is sent**, whoever calls it. This mirrors the `SEED_IDS` guard in the
   suite's own `api/client.py`.

Other rules:
- Each record is deleted on **the URL its run actually used** (the run's snapshot), not the
  environment's current URL, which may have been edited since.
- **Not while a run executes** on that environment (409). Deleting data a running test uses
  would make the test fail for the wrong reason.
- **Records are never deleted from the platform.** Only their status changes, so the history
  of what was created and what was cleaned stays (TM-05). Records that failed or could not be
  deleted are tried again on the next clean, so the BUG-10 points will be reported as gone
  automatically once the bug is fixed.

Verified against the Gal instance:
- a leftover offender was really deleted (a second `DELETE` returns `404`);
- seeded offender 3 and seeded offender 1's trail were unchanged;
- every BUG-10 point reported as "still stored" is really in its offender's trail;
- cleaning during an open run was refused.

## 10. The recorded runs (deliverable §5.4)

The committed database `server/TestPlatform.Api/database/platform.db`, with its evidence folder
`server/TestPlatform.Api/artifacts/`, holds **17 real runs of the Part 3 suite on 2
environments**. Every run was started through the platform (`POST /api/runs/launch`, the same
call the *Start run* button makes):

| Run | Environment | Result | How it was produced |
|---|---|---|---|
| #1 | Gal instance (`/AQApplication/Gal`) | Completed: 6 passed, 0 failed, 20 known bugs | Baseline. |
| #2 | Gal instance | Completed: 5 passed, **1 failed**, 20 known bugs | **Deliberate test change** for this run only: in `test_search_exact_case_finds_offender` the expected name was changed from `"Amar", "Noa"` to `"Amar", "Noam"`, simulating a stale expectation. Result: a real *Failed* scenario with a failure screenshot and log, and a **regression**. |
| #3 | Gal instance | Completed: 6 passed, 0 failed, 20 known bugs | The test restored to its committed version (verified with `git diff`). Result: a **recovery**. |
| #4 | Shared base (`/AQApplication`) | Completed: 5 passed, **1 failed**, 20 known bugs | The unmodified suite on the second environment. **An unplanned, genuine finding:** the same test fails there because the shared seed data was changed by other users. Seeded offender 10 (Noa Amar) is gone, offender 5 is missing, offender 2 was renamed "string string", and offender 6 is now "Dana3". |
| #5 | Gal instance | **Stopped** after 13 of 26 scenarios: 13 not run | *Stop* pressed mid-run. It shows the Stopped state, `NotRun` results, and that a stopped run never causes a transition. |
| #6 | Gal instance | Completed: 6 passed, 0 failed, 20 known bugs | A complete run after the stop. |
| #7–#16 | Gal instance | Completed, UI tests only | **B-01 demonstration** (section 12): the UI test file temporarily replaced by its **pre-fix version from git** (`7955906^`), when the BUG-15 test still had its timing race. All 10 runs report the same code version `eeb8ca0+dirty.f9ab133a`. The BUG-15 test passed unexpectedly in runs #12 and #15 and failed as expected in the others, so it is flagged **flaky**. The current file was restored afterwards. |
| #17 | Gal instance | Completed: 6 passed, 0 failed, 20 known bugs | Final complete run on the committed code (`eeb8ca0`, clean), so Gal's verdict rests on complete, current evidence. |

**The suite has grown since these recordings.** They ran the 26 scenarios of commit `eeb8ca0`.
A later review added 25 scenarios, so a run started today shows **51 scenarios: 16 passed, 35
known bugs, 0 failed**. The additions: TC-45 (stats counts match the data), a national-ID case
for TC-19, 6 more invalid location values for TC-38..41, TC-24 and TC-42 (unknown offender),
TC-48 (edit keeps the date of birth), TC-49 (PUT validation, BUG-16), TC-50/TC-51 (PUT and
DELETE on an unknown id) and TC-52 (out-of-range paging parameters). Every existing
test kept its name, so its history continues across old and new runs. New scenarios start
their history at the first run that includes them, and the totals of old runs are not
recalculated. That follows the append-only rule (TM-05).

After the runs, **Clean test data** was used on both environments. Every offender was already
gone, because the suite's fixtures delete their own data. The location points are reported as
*cannot be deleted* because of BUG-10, and that was confirmed against each offender's trail.

**Where to see the required items:**
- **Status transitions:** *Tests → test_search_exact_case_finds_offender*. On *Gal instance*:
  Passed (#1) → **▼ Regression** Failed (#2) → **▲ Recovery** Passed (#3) → Not run (#5,
  ignored) → Passed (#6–#17). On *Shared base*: **Failing since run #4**, kept separate from Gal.

  ![Test history](docs/screenshots/test-history.png)

- **A failed scenario's screenshot and log from a past run:** *Runs → #2* (or #4), *Needs
  attention*, then open the scenario. The screenshot at the failure, the execution log and the
  stack trace open in the app, each marked "unchanged since stored".

  ![Failed scenario with its evidence](docs/screenshots/run-failed-scenario.png)

- **The two environments compared:** the dashboard shows one verdict per environment, and
  *Failing now* lists the test only on the shared base.

## 11. Interview walkthrough (§5.7)

1. Start the API and the web app (section 1). Open <http://localhost:5173>.
2. **Start a run live:** *Runs → Start run* on *Gal instance*. The page switches to the run:
   scenarios move Queued → Running → result, and the console streams.
3. **Stop it:** *Stop run* halfway. The run ends *Stopped* ("Stopped by user"), and unfinished
   scenarios become *Not run*.
4. **Clean the test data:** *Test data → Clean test data*. The report shows what was deleted,
   already gone, or kept (BUG-10, seeded data).
5. **A failure from a past run:** *Runs → #2 → Needs attention →
   test_search_exact_case_finds_offender*, with its screenshot, log and stack trace.
6. **One test's history:** *History of this test →*, which shows when it changed state and why
   (run #2 regression: the deliberate change; run #3 recovery: restored; shared base: changed
   seed data).

## 12. Bonus work

| Bonus | How to see it working |
|---|---|
| **B-01 Flakiness detection** | *Dashboard → Flaky tests*, or *Tests → test_offender_page_survives_bad_signal → Gal instance*: the **Flaky** badge, the explanation, and the alternation in runs #11–#16 on one code version. Filter: *Tests → Only flaky tests*. |
| **B-02 Run comparison** | *Runs → #2 → Compare with the previous run*: 1 regressed (the deliberate change), 25 unchanged, totals before → after. Any two runs: *Compare* in the top bar. *#3 → #4* shows the different-environments warning. |
| **B-06 Platform self-tests** | `cd platform; dotnet test`: 74 xUnit tests, about 10 s, no network, no real application. |

### B-01: flakiness detection

**Rule.** A test is **flaky** on an environment when, within its **last 10 executions** there, its
state changed **at least twice between consecutive runs of the same test code**. For example:
pass → fail → pass, or known bug → unexpected pass → known bug.
(`HistoryAnalyzer.Flakiness`; the states are the ones in section 7.)

Why this rule:
- **"Same test code" is what separates flakiness from a cause.** The assignment defines
  flakiness as alternating "with no code change". The plugin therefore reports the suite's code
  version on every run: the git commit, plus a fingerprint of uncommitted changes
  (`eeb8ca0+dirty.f9ab133a`). A change of result that came with a code change has a cause:
  a fix, a broken test, a new `xfail` mark. It is shown, but not counted. Without this, the
  deliberate break and fix in runs #2/#3 would have been called "flaky".
- **At least two changes:** one change is a regression or a recovery. It takes a change and a
  change back to call it an alternation.
- **Last 10 executions:** flakiness is about now. A test that alternated long ago and has been
  stable for 10 runs is no longer flagged.
- **No guessing:** runs that did not report a code version (runs #1–#6, recorded before this
  feature) are never counted. The page says how many changes it could not judge.
- **Per environment,** like all history. Alternation on a shared environment can come from
  other users changing data. The flag says the test is unreliable *there*, and the history shows
  why.

**Demonstration with real data:** before step 3, the BUG-15 crash test had a timing race. Runs
#7–#16 executed that exact pre-fix version, taken from git. The race showed up twice in 10 runs
(XPASS in #12 and #15), and the platform flagged the test as flaky with 4 changes on one code
version. The fixed test has been stable since (run #17). The flag stays until the flaky runs
leave the 10-execution window. 7 unit tests cover the rule, including "a deliberate break and
fix is not flaky" and "unknown versions are never judged".

![Flaky test history](docs/screenshots/flaky-history.png)

### B-02: run comparison

`GET /api/runs/compare?head={run}&base={run}` and the *Compare* page. Without `base`, a run is
compared with **the previous run on the same environment**: one click from any finished run
(*Compare with the previous run*) or from the runs list.

Each test lands in exactly one group. The states and transitions are the **same as the
history's** (section 7), so "regressed" means the same thing on every page:

| Group | Meaning |
|---|---|
| **Regressed** | Healthy in the older run (passed, or failed only because of its known bug), failing unexpectedly in the newer one. Shown first. |
| **Recovered** | Failing before, healthy now. |
| **New / Missing** | Only in the newer / older run: added or removed tests, or a different scope (e.g. a UI-only run). |
| **Not comparable** | Executed in one run only (skipped, or not run because a run was stopped). Not counted as a regression. |
| **Other changes** | A known bug appeared, or a bug was fixed. |
| **Unchanged** | The same state in both runs. A known bug that is still open is not news. |

The page also shows the totals before → after with the change. It warns when the runs are on
**different environments** (differences may be environmental, not the product), and when they
ran **different test code** (from the code version recorded for B-01).

Checked on the recorded runs:
- #1 → #2: exactly the deliberately broken test regressed;
- #2 → #3: it recovered;
- #3 → #4: different-environments warning and 1 regression;
- #16 → #17: 18 API tests "new" (UI-only run → full run);
- a stopped run's unfinished tests are "not comparable", never regressions.

15 unit tests cover every pair of outcomes.

![Run comparison](docs/screenshots/compare-runs.png)

### B-06: platform self-tests (`server/TestPlatform.Api.Tests`)

| File | What it proves |
|---|---|
| `RunComparerTests` | **B-02:** every pair of outcomes lands in the right group (regressed, recovered, other change, unchanged, not comparable), new and missing tests, and each test appears once. |
| `HistoryAnalyzerTests` | **TM-04 transition logic and B-01 flakiness:** every outcome's state. Regression, recovery, known bug appeared, bug fixed. The BUG-15 pattern (xfail → XPASS → xfail) is a regression and then a recovery. Skipped and not-run results neither cause nor hide a transition. The streak gives the right "failing since" and "last passed". |
| `SeedDataGuardTests` | **TM-06 clean-up guard:** the delete client refuses seeded ids 1, 3, 11, and anything that is not an id, **without sending any request**. The clean-up blocks seeded records and contacts the application about nothing it did not register. It deletes leftovers (204), reports already-gone ones (404) and BUG-10 points, and uses the URL the run actually tested. It is refused during a run, and a failed delete is retried next time. |
| `VerdictRulesTests` | **TM-07:** GO / NO-GO for each rule. A stopped run, an unexpected failure, a known bug against its requirement, and open Critical/High defects (only "Closed" counts) each give NO-GO. Medium defects do not. The register and the automation are cross-checked. |
| `AppendOnlyTests` | **TM-05:** a run cannot be deleted, a finished result cannot be rewritten, evidence cannot be changed or deleted, but a running result may still finish. Even raw SQL cannot delete an environment that has runs (foreign key `RESTRICT`). Also: totals count `UnexpectedPass` as a failure and keep known bugs apart. |

How the tests are built:
- The database tests use **in-memory SQLite built with the real EF Core migrations**, so every
  test run also proves the schema can be created from scratch.
- The application under test is replaced by a **fake HTTP handler that records every
  request**, so "never deleted" is proven as "no request was sent".

**Do the tests catch real breakage?** Two deliberate mutations were made, then reverted:
- disabling the seeded-id check in `TargetAppClient` made the 3 seed-id tests fail;
- narrowing the regression rule made the BUG-15 test fail.

With the client's seed check disabled, the clean-up test still held, because the clean-up
checks protected ids itself first. That is the two independent layers of protection working.
