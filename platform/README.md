# OffenderWatch — Test Management Platform (Part 5)

A small full-stack application that runs the Part 3 automation suite, streams its progress live,
and keeps the full history of every test.

- **Back end:** ASP.NET Core Web API (.NET 9, C#), Swagger, EF Core + SQLite
- **Front end:** React + Vite *(step 6)*
- **Real-time:** SignalR *(step 4)*

> Work in progress. Sections marked *(step n)* are filled in as the platform is built.

## 1. Run the API

Requires the **.NET 9 SDK**.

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

No URL of the application under test is hard-coded anywhere: environments are created in the
UI or through this API.
