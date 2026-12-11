# Kickoff brief: report builder demo (working name: Shapely Lens)

A second demo app for `Steverzag.QueryShaper`, next to Shapely Shop. Shapely Shop tests the library from inside an
e-commerce app on PostgreSQL. This demo tests it as a **mini BI tool on SQL Server**: the client builds its own
reports, and every screen is driven by what the library describes.

Copy this file into the new repository as `docs/KICKOFF.md`.

## 1. Purpose

- Use the report-builder features the way an outside adopter would: named sources, relations, joins, unions, row
  sets, blends, `let`, `Previous`/`Next`, grouped tables, describing and completing.
- Find out whether the description APIs (`DescribeSources`, `DescribeSource(Async)`, `DescribeFields`,
  `Complete(Async)`, `QueryLimits`) give a UI enough to build itself, with no screen written for one table.
- Call the API from TypeScript and write down every pain point. That decides whether a TypeScript request builder and
  an OpenAPI schema are worth shipping (ROADMAP, "Gaps against similar libraries").
- Test SQL Server translation, since the shop only covers PostgreSQL.

It is **not** a product. Charts, auth and visual polish come only after the library features are covered.

## 2. Ground rules

- **Published packages only**, from NuGet: `Steverzag.QueryShaper` and `Steverzag.QueryShaper.EntityFrameworkCore`
  `0.13.0-preview`, and `Steverzag.PropertySelectors` `0.10.0-preview` (pulled in by QueryShaper). No project
  references to the lab repo.
- **Never patch the library.** When something is wrong or awkward, work around it in the app and log a finding (§9).
- **Reproducible data.** The seed is deterministic (fixed random seed), so a finding's repro gives the same rows on
  every machine.
- **Upgrades.** When a new package version ships, the demo moves to it, re-runs its saved reports (§7) and confirms
  or reopens findings.

## 3. Stack and architecture

| Part | Choice |
|---|---|
| Back end | .NET 10, ASP.NET Core minimal APIs, EF Core 10 with `Microsoft.EntityFrameworkCore.SqlServer` |
| Database | SQL Server 2022 in Docker (`compose.yaml`), two databases on one instance (§4) |
| Front end | React + TypeScript on Vite. Pick the data/grid libraries freely, but **hand-write the request types** (no generated client yet: their pain is a finding) |
| Tests | xUnit + Testcontainers (SQL Server) for the API, Vitest for the front end |

Suggested layout:

```
src/
  Lens.Api/          endpoints, QueryShaperConfiguration, error handler (QueryRequestException → 400 with path)
  Lens.Data/         SalesDb + EventsDb, entities, migrations, deterministic seeder
  Lens.Uploads/      CSV upload store and the row-set resolver
web/                 React + TS SPA
tests/
  Lens.Api.Tests/    endpoint tests against a real SQL Server
docs/
  KICKOFF.md         this brief
  FINDINGS.md        findings log (§9)
compose.yaml
```

The endpoint shape follows `docs/query-shaper/guides/report-builder.md` in the lab: a singleton `IQueryShaper` bound per request with
`WithContext(reportContext)`, where `ReportContext` is the app's own composite:
`record ReportContext(SalesDb Sales, EventsDb Events, UploadStore Uploads, CurrentUser User)`.

## 4. Data

Two databases, so blends across databases get tested (one side from each). Sources and row sets are registered on
`ReportContext`.

**SalesDb** (moderate volume, rich relations)
- `Customer` (with a `Region` and an optional `Contact` complex property), `Product` → `Category` (optional `Parent`,
  so a self-reference), `Order` → `OrderLine`, optional `Shipment` (reference navigation that can be null).
- `Employee` with a self-referencing `Manager`, `Department`, `Salary` (sensitive), `HiredAt`, optional `LeftAt`.
- Orders link to a sales rep (`Employee`): one relation crossing the two domains in one database.
- Types to cover: `decimal` money, `DateTimeOffset` timestamps, `DateOnly`, enums (`OrderStatus`), nullable
  numbers, accented names (search with `UseAccentInsensitiveSearch`), a soft-delete flag filtered in the source.
- Volume: about 5k customers, 200k orders, 600k lines.

**EventsDb** (large, time series)
- `WebEvent`: `OccurredAt`, `SessionId`, `CustomerId?` (nullable: anonymous visits), `Page`, `Kind` enum, `DurationMs?`,
  `Campaign?`.
- Volume: configurable, default 2M rows, so cursor paging and missing indexes show up for real.
- Gaps in the data on purpose (missing days, null durations) to test `OrderNulls` and `Previous(n)` deltas.

**Uploads** (row sets)
- Users upload CSVs. They are stored per user and handed to QueryShaper as row sets with keys like `upload:<id>`.
- Ship sample CSVs: monthly sales targets (`Month` as `MMM yyyy`), marketing spend with messy numbers (thousands
  separators, blanks), and a region mapping. These need `ParseDecimal`, `ParseDate` and casts.

## 5. Users and roles

Fake login with a user switcher, no real auth:
- **Admin:** sees everything.
- **Analyst:** no `Salary`, no `Contact` (a member filter per request, through `IQueryShaperFactory`).
- **Regional manager:** only their region's rows (restriction in the source factories through `ReportContext.User`).

Check that a hidden field can't leak through `search`, `Complete`, descriptions, relations or a blend side (see
`docs/query-shaper/concepts/trust-model.md`).

## 6. Screens and the features each must exercise

| Screen | Features |
|---|---|
| **Source picker** | `DescribeSources`, roles changing what is listed |
| **Field explorer** | `DescribeSource(Async)` with `from`/`depth`, relations, join aliases, types via `TypeDisplay.Name` |
| **Expression editor** (column, filter field, group key) | `CompleteAsync` and `CompleteWithInMemoryAsync`, `grouped: true` for grouped columns and `having`, function signatures, errors shown at their `path` |
| **Filter builder** | `FilterNode` tree with And/Or, conditions per field type from the descriptions, `UnsupportedConditions` from `ProviderUnsupportedConditions.For(db)` (empty on SQL Server today), base `search` |
| **Report designer** | per-row and grouped tables, `having`, `let` (literals and aggregates), `Previous(n)`/`Next(n)`, in-memory functions, order with null placement |
| **Join & union builder** | `dataSource.source` with its `join` list (inner/left), `union` of branches with their own filters |
| **Uploads** | upload a CSV, preview it as a row set, limits (`MaxRowSetRows`, `MaxRowSetColumns`) |
| **Blend builder** | up to `MaxBlendSides` sides from any mix (SalesDb, EventsDb, an upload), `on` pairs, inner/left/right/full |
| **Results grid** | page paging and cursor paging (`CursorPage`, where allowed), the 400s where it isn't (unions, joins, row sets) |
| **Live validation** | `ValidateAsync` while the user edits, so mistakes appear before running |
| **Saved reports** | store the request JSON, re-run all of them after each package upgrade (§7) |

EF add-on options to configure: `UseDateDifferenceTranslation()`, `UseAccentInsensitiveSearch()`, the provider presets
(`ProviderMemberFilters.For(db).MappedOnly(db.Model)`, `ProviderUnsortableTypes.For(db)`,
`ProviderUnsupportedConditions.For(db)`) and any others the docs list for SQL Server. Note which ones the docs made you discover the hard way.

## 7. Saved reports as a regression suite

Every saved report is a request JSON in the database plus a committed copy in `tests/reports/*.json`. An API test runs
each one against the seeded data and compares row counts and a checksum of the first page. After an upgrade, a
changed result is either an intended library change (from the changelog) or a finding.

## 8. Milestones

1. **M0 bootstrap:** repo, compose, both DbContexts, migrations, deterministic seeder, one source, one results grid,
   the 400 error handler.
2. **M1 explore:** source picker, field explorer, filter builder, search, page and cursor paging.
3. **M2 design:** report designer (per row and grouped), `let`, `Previous`/`Next`, expression editor with completion,
   live validation.
4. **M3 combine:** relations, joins, unions.
5. **M4 bring your own data:** uploads, row sets, blends across both databases and an upload.
6. **M5 roles & saved reports:** user switcher, member filters, region scoping, saved reports as regression suite.

Log findings as you go; don't hold them for the end of a milestone.

## 9. Reporting findings

- Keep them in `docs/FINDINGS.md`, numbered **R1, R2, …** (the shop uses N-numbers; separate prefixes avoid mix-ups).
- Each finding: title, kind (bug, docs, API friction, missing feature, TypeScript pain), package version, the
  **request JSON** and C# setup that reproduce it, expected vs actual, the app's workaround, and a suggested fix.
  Keep it simple and practical: a small example of the problem and of the fix.
- Send each batch to the lab session by cross-session message, with the FINDINGS.md entries. The lab answers with
  what it fixed and in which release. Mark a finding closed only after the demo confirms it on the released package.
- Also log what worked well, especially where the docs were enough on their own. That's useful for the 1.0 docs.
