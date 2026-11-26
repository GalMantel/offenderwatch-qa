# OffenderWatch — QA Home Assignment

QA of the OffenderWatch monitoring console (`/AQApplication/Gal`) against its PRD
(FR-01..FR-11, API-01..API-05), plus a test-management platform for the automation (Part 5).

> **Verdict: NO-GO.** 16 defects are open, including 2 Critical and 10 High. Every one of the 16
> requirements has at least one failing test case.

## Deliverables

| # | Deliverable | Where |
|---|---|---|
| 1 | Test case suite with traceability (52 cases) | [automation/docs/test_cases.csv](automation/docs/test_cases.csv), which opens in Excel |
| 2 | Bug reports (16 defects) | [Bugs.md](Bugs.md), with screenshots in [docs/evidence/](docs/evidence/) |
| 3 | Automation project (pytest + requests + Playwright) | [automation/](automation/), see [automation/README.md](automation/README.md) |
| 4 | QA dashboard | [automation/reports/dashboard.html](automation/reports/dashboard.html), generated from the files above and the latest run |
| 5 | Test-management platform (ASP.NET Core + React + SQLite) | [platform/](platform/), see [platform/README.md](platform/README.md) |
| 6 | Platform database with recorded runs and evidence | `platform/server/TestPlatform.Api/database/platform.db` and `.../artifacts/` |

## Results at a glance

| Area | Result |
|---|---|
| Test cases | 52 executed: 23 passed, 29 failed (each failure is linked to a bug), 0 blocked |
| Requirement coverage | 16 of 16 requirements covered; all 16 have a failing case |
| Defects | 16 open: 2 Critical, 10 High, 4 Medium |
| Automation | 29 of 52 test cases automated (51 checks). Latest run: **16 passed, 35 known-bug failures, 0 unexpected** |
| Platform | 17 recorded runs on 2 environments, with a regression, a recovery, a stopped run and a flaky test. Bonuses B-01, B-02 and B-06 |

**Critical defects:**
- **BUG-09:** any edit silently resets an offender's risk level to Low.
- **BUG-15:** the offender page crashes when a reading has signal > 5.

## How to read the automation results

Each test asserts what the **PRD requires**. Tests that fail because of a reported defect are
marked `xfail` with the bug ID (for example `BUG-11`), so they show as **XFAIL**, not FAILED.
A plain **FAILED** means something unexpected happened, such as a new defect, a fixed bug
(strict XPASS) or a broken environment. Details are in
[automation/README.md §3](automation/README.md#3-how-to-read-the-results).

## Quick start

```powershell
# Parts 3 and 4: run the suite and rebuild the dashboard (Python 3.13)
cd automation
python -m venv .venv; .\.venv\Scripts\Activate.ps1
pip install -r requirements.txt; playwright install chromium
.\run_all.ps1 -BaseUrl https://svcdemoaz.puremonitor.supercom.com/AQApplication/Gal
```

For Part 5 (.NET 10 SDK and Node.js 20+), see [platform/README.md §1](platform/README.md#1-run-the-api).

## Repository layout

```
Bugs.md                 Part 2: bug reports
docs/evidence/          screenshots referenced by the bug reports
automation/             Parts 1, 3, 4: test cases (docs/), tests, dashboard generator
platform/               Part 5: server/ (ASP.NET Core API + tests), client/ (React)
```

Requirement IDs (FR-xx, API-xx, TM-xx) are referenced in test cases, bug reports, test
docstrings and commit messages.
