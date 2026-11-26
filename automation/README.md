# OffenderWatch — Test Automation

Automated UI and API tests for the OffenderWatch monitoring console, written against the
product requirements (FR-01..FR-11, API-01..API-05).

- **API tests:** pytest + requests
- **UI tests:** pytest + Playwright (Chromium), using page objects
- **Report:** pytest-html, one self-contained HTML file per run

## 1. Install

Requires **Python 3.13** (verified on 3.13.5) and internet access (the map tiles come from OpenStreetMap).

Windows (PowerShell):

```powershell
cd automation
python -m venv .venv
.\.venv\Scripts\Activate.ps1
pip install -r requirements.txt
playwright install chromium
```

macOS / Linux:

```bash
cd automation
python3 -m venv .venv
source .venv/bin/activate
pip install -r requirements.txt
playwright install chromium
```

`playwright install chromium` downloads the browser that the UI tests drive. pip does not do this step.
Package versions are pinned in `requirements.txt`, so every machine runs the exact versions these tests were verified with.

## 2. Run

The target environment is **always passed on the command line**. No URL is hard-coded in the
project, so the same suite runs against any instance without code changes:

```powershell
pytest --base-url https://svcdemoaz.puremonitor.supercom.com/AQApplication/Gal
```

Run only one layer:

```powershell
pytest -m api --base-url <url>     # API tests only (fast, no browser)
pytest -m ui  --base-url <url>     # UI tests only, in a headless browser
```

Useful options:

| Option | What it does |
|---|---|
| `--headed` | Show the browser while UI tests run (good for a live demo) |
| `--slowmo 500` | Pause 500 ms between browser actions, so every step can be followed |
| `-k <text>` | Run only tests whose name contains `<text>`, e.g. `-k search` |
| `--runxfail` | Treat known-bug tests as normal tests, to see their real failure message (see section 3) |

**Report:** every run writes `reports/report.html`, a single self-contained file that can be
opened in any browser or attached to an email. It lists every test with its result, duration
and, for failures, the full error.

## 3. How to read the results

Every test asserts the behaviour the **PRD requires**, not what the application currently does.
Tests that cover a known defect are marked `@pytest.mark.xfail(reason="BUG-xx: ...")`, so a
failure caused by a documented bug is reported separately from a new problem.

| Result | Meaning | Action |
|---|---|---|
| **PASSED** | The requirement is met. | None. |
| **XFAIL** | The test failed because of a **known, reported bug** (named in the reason). This is the expected result while the bug is open. | None. The bug report tracks it. |
| **FAILED** | A failure **nobody expected**: a regression, a new defect, or a broken test. | Investigate. This is the result that matters. |
| **XPASS(strict)** → shown as FAILED | A known-bug test **passed**. Either the bug was fixed, or the test no longer reproduces it. | Retest the bug. If it is fixed, close the bug and remove the `xfail` mark. |

**Healthy baseline today:** `16 passed, 35 xfailed`, with no FAILED.

### Why every `xfail` has `raises=AssertionError`

A known-bug test counts as XFAIL **only if it fails on its `assert`** (or a Playwright `expect`,
which also raises `AssertionError`). Anything else is reported as a real FAILED: an unreachable
environment (`ConnectionError`), a changed response (`KeyError`), a click that times out
(`TimeoutError`). Without this, a run against a broken environment would look exactly like a
healthy baseline of known bugs.

Steps that only *prepare* the test (create an offender, add a point, delete it) are checked with
`require()` from `checks.py`, not `assert`. It calls `pytest.fail`, so a broken setup step is
reported as FAILED and is never mistaken for the bug under test.

### Why `xfail_strict = true`

Without strict mode an unexpected pass is only a quiet `XPASS` and the run stays green. A fixed
bug, or a test that silently stopped testing anything, would go unnoticed. Strict mode turns it
into a failure that someone must look at.

This caught real problems while the suite was being built. Three tests passed although their bug was still open, because they were too weak:
- The pager test ran when the total happened to be a multiple of 5.
- The search test used a name that was already visible on page 1.
- The crash test checked the page before it had rendered the bad point.

All three were strengthened.

Later, the test-management platform (Part 5) recorded a run in which the BUG-15 crash test
**passed** (strict XPASS) although the bug was still open. Repeating the steps and sampling the
page every 50 ms showed the cause: the "Latest reading" panel can show the point's battery for a
moment, and the page crashes about 0.4 s later, while the trail table renders the point. On a
fast run the test checked the panel before the crash. The test now waits for the point's **row in
the trail table**, which never renders on a crashing page, so the result no longer depends on
timing. Its positive control uses the same locator and passes, which proves the locator works.

### Proving each XFAIL fails for the right reason

A test marked `xfail` also "passes" if it fails because of a wrong selector or a timeout. To check
this, run the known-bug tests as normal tests:

```powershell
pytest --runxfail -q --tb=line --base-url <url>
```

Each failure line must show the bug's symptom (for example `assert 201 == 400` for missing
validation, or `assert 'Low' == 'High'` for the risk-level reset), not a `TimeoutError` or
`KeyError`. Since `raises=AssertionError` was added, such errors already show as FAILED on every
run; this check remains useful to confirm that each failing assertion shows the bug's symptom.
Before that, it found two tests that were xfailing for the wrong reason:
- A click timed out because the target offender had moved off page 1.
- An API read ran before the UI's save request had finished.

Both were fixed. Where a UI selector could itself be the cause, a **positive control** test runs
the same steps with valid data and must pass. For example, `test_latest_reading_shows_valid_point`
proves that the selector used by the BUG-15 crash test works.

## 4. Known bugs covered by the suite

Each row is one `xfail` test. Test case IDs refer to the test case suite (Part 1) and bug IDs to the bug reports (Part 2).

| Bug | Severity | Test | Layer | TC | Requirement | Failure shown with `--runxfail` |
|---|---|---|---|---|---|---|
| BUG-01 | High | `test_total_pages_is_ceiling_of_total` | API | TC-01 | FR-01, API-01 | `totalPages` lower than ceil(total/5) |
| BUG-01 | High | `test_pager_reaches_every_page` | UI | TC-01 | FR-01 | `assert 5 == 6`: one page unreachable |
| BUG-02 | Medium | `test_search_is_case_insensitive` | API | TC-04 | FR-02, API-01 | lowercase search finds nothing |
| BUG-02 | Medium | `test_search_lowercase_finds_offender` | UI | TC-04 | FR-02 | offender not shown |
| BUG-03 | High | `test_date_of_birth_displayed_as_stored` | UI | TC-10 | FR-06 | row does not contain `15/03/1990` |
| BUG-04 | High | `test_missing_last_name_returns_400`, `test_missing_national_id_returns_400` | API | TC-19 | FR-03, API-03 | `assert 201 == 400` |
| BUG-05 | High | `test_duplicate_national_id_returns_400` | API | TC-20 | FR-03, API-03 | `assert 201 == 400` |
| BUG-06 | Medium | `test_future_date_of_birth_returns_400` | API | TC-21 | FR-03, API-03 | `assert 201 == 400` |
| BUG-07 | Medium | `test_invalid_enum_value_returns_400` ×2 (riskLevel "Extreme", status "Sleeping") | API | TC-22 | FR-03, API-03 | `assert 201 == 400` |
| BUG-08 | Medium | `test_unknown_offender_returns_404`, `test_unknown_offender_trail_returns_404` | API | TC-23, TC-24 | API-02 | `assert 200 == 404` |
| BUG-09 | Critical | `test_edit_keeps_unchanged_risk_level` | UI | TC-28 | FR-04 | `assert 'Low' == 'High'` |
| BUG-10 | High | `test_delete_offender_removes_trail` | API | TC-30 | FR-05, API-05 | `assert 498 == (498 - 1)`: stored point total unchanged after delete |
| BUG-11 | High | `test_trail_is_chronological` | API | TC-32 | API-04, FR-07 | timestamps not in ascending order |
| BUG-12 | High | `test_latest_reading_shows_newest_point` | UI | TC-34 | FR-09 | newest point's battery not shown |
| BUG-13 | High | `test_invalid_location_returns_400` ×10 (lat 91 / 90.0001 / −91, lon 180.5 / −181, speed −1, battery −1 / 101, signal 0 / 6) | API | TC-38..41 | FR-10, API-03 | `assert 201 == 400` |
| BUG-15 | Critical | `test_offender_page_survives_bad_signal` | UI | TC-44 | FR-07, FR-09 | page goes blank, the point is never rendered |
| BUG-16 | High | `test_update_with_invalid_value_returns_400` ×7 (empty first/last name and national ID, duplicate ID, future DOB, riskLevel "Extreme", status "Sleeping") | API | TC-49 | API-03, FR-03, FR-04 | `assert 200 == 400` |

**Coverage:** 15 of the 16 reported bugs are automated, both Critical bugs included. BUG-01 and BUG-02 are tested
in **both** layers, which shows the API is the source: the UI displays exactly what the API returns.

**Not automated (manual only):** BUG-14 (UI add-location form accepts invalid values). The same
invalid values are already proven to be accepted at the API level (BUG-13), so a UI test would add
a slow browser test without new information. It is covered by a manual test case in Part 1.

## 5. Test data and known limitations

**Test data is created and removed by the tests themselves.** Each test that needs an offender
creates its own through the API and registers its id with the `cleanup` fixture, which deletes it
after the test, whether the test passed or failed. Offenders created by a known bug (e.g. the API
accepting an invalid payload with 201) are registered too.

**Seeded data is protected.** The 11 original offenders (ids 1–11) are read-only test data.
`OffenderApi.delete_offender` refuses to delete them (`SEED_IDS` guard in `api/client.py`), so no
test or mistake in a fixture can remove them.

**Known limitations**

- **Orphan trail points (BUG-10).** Deleting an offender does not delete its trail points, so
  every run leaves the points it created in the database, and the "total trail points" statistic
  keeps growing. The suite cannot remove them, because the API has no endpoint for deleting a
  point. This goes away when BUG-10 is fixed.
- **Live, shared environment.** The tests run against a deployed instance, not a local copy. They
  rely on seeded offenders (e.g. David Cohen, Noa Amar), and some checks compare totals before and
  after an action. If someone else changes data on the same instance during a run, those tests
  can give a false result. Use a personal instance (`/AQApplication/<name>`).
- **Run sequentially.** For the same reason the suite is not designed for parallel execution
  (`pytest-xdist`). Parallel tests would change each other's totals.
- **Internet access is required.** The map tiles load from OpenStreetMap. The tests do not depend
  on the tiles, but the page loads them.

## 6. QA Dashboard (Part 4)

`reports/dashboard.html` is generated from real data, never typed by hand:

| Section | Source |
|---|---|
| Test execution, requirement coverage | `docs/test_cases.csv` (export of the test-case sheet) |
| Defects by severity / status | `docs/bugs.csv` |
| Automation results | `reports/junit.xml` (written by every pytest run) |
| Automated vs manual | `TC-xx` ids in each test's docstring |

Run tests + rebuild + open the dashboard in one step:

```powershell
.\run_all.ps1 -BaseUrl https://svcdemoaz.puremonitor.supercom.com/AQApplication/Gal
```

The script returns pytest's exit code, so a CI system still sees whether the run had unexpected
failures.

When a bug's status changes (Open → Fixed → Retest → Closed), edit `docs/bugs.csv` and re-run.

**Verdict rule:** NO-GO if any Critical/High defect is not Closed, any requirement has a failing
test case, or the automation run has unexpected failures/XPASS. Otherwise GO.

## 7. Reporting into the test-management platform (Part 5)

`platform_reporter.py` is a pytest plugin, loaded by the root `conftest.py`. It reports a run
into the platform **while it executes**: every scenario as queued, running and finished, with
its evidence and the test data it created. It is switched on only when `PLATFORM_URL` is set,
so `pytest` and `run_all.ps1` work exactly as before.

```powershell
$env:PLATFORM_URL = "http://localhost:5080"
pytest --base-url <environment URL>
```

Normally the platform starts pytest itself and also passes `PLATFORM_RUN_ID`. If
`--base-url` does not match the run's environment, the plugin aborts the run (exit code 4).
If the platform cannot be reached, the suite still runs and prints a warning. The plugin
never changes a test result.

`api/client.py` has one small hook for the plugin, `response_observers`, which is empty by
default. Through it the plugin records each request/response as evidence, and registers every
offender and location point that the API answers with `201`.

## 8. Project structure

```
automation/
├── api/client.py            # OffenderApi: one method per endpoint, SEED_IDS guard, payload builders
├── pages/offenders_page.py  # OffendersPage: page object, every UI selector lives here
├── tests/
│   ├── conftest.py          # fixtures: api, cleanup, new_offender
│   ├── api/                 # API tests (marker: api)
│   └── ui/                  # UI tests (marker: ui)
├── checks.py                # require(): precondition checks that are never mistaken for a known bug
├── conftest.py              # loads platform_reporter (inactive unless PLATFORM_URL is set)
├── platform_reporter.py     # pytest plugin: live reporting into the Part 5 platform
├── docs/                    # test_cases.csv, bugs.csv: dashboard inputs
├── generate_dashboard.py    # builds reports/dashboard.html from docs/ and reports/junit.xml
├── run_all.ps1              # tests + dashboard in one command
├── pytest.ini               # strict xfail, markers, HTML report
└── requirements.txt         # pinned versions
```

Each test's docstring starts with `TC-xx | FR-xx/API-xx`, which links it to its test case and
requirement.
