# Changelog: Steverzag.QueryShaper.EntityFrameworkCore

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[SemVer](https://semver.org/) as set by decision 032. From `10.0.0`, the major follows EF Core's (decision 037); within a
major, an additive release bumps the minor and a fix-only one bumps the patch. Before that, while the major was 0, a
release that broke anything bumped the minor.

Every break is listed under **Breaking**, whatever the version. Each release names the EF Core version it builds
against and the Steverzag.QueryShaper range it depends on. Releases are tagged
`queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

Depends on Steverzag.QueryShaper `[1.2.0, 2.0.0)`, which depends on Steverzag.PropertySelectors `[1.3.0, 2.0.0)`.

### Changed
- On PostgreSQL, comparing `.DateTime` with `.UtcDateTime` of a `DateTimeOffset` with an operator is a 400 that says to use `UtcDateTime` in both places. It was a 500.
- On PostgreSQL, a time of day compared with a `TimeSpan` literal below zero or past 24 hours is a 400 that names the literal and its path. The message
  was about date functions, which the request may not have.

## [10.1.0] - 2026-12-23

Built against `Microsoft.EntityFrameworkCore` 10.0.15 on `net10.0`. Depends on Steverzag.QueryShaper `[1.1.0, 2.0.0)`, which depends on
Steverzag.PropertySelectors `[1.1.0, 2.0.0)`. Package validation passes against `10.0.0`.

### Added
- A read that fails with `DataError.NestedAggregate` is a 400 that lists the request's uses of `$root`, or its `Take` and `Skip` calls
  with a computed count (`Take(Count() - 1)` on a group). Without either the app's own configuration caused it, and the provider's exception is thrown as before.
- So is one that fails with `DataError.AggregateReadsRoot`, and its message says how to write the request instead.
- `PageAsync`, `TableAsync` and `PaginateAsync` take `page.countMode`: `None` never counts the rows (decision 163).
- `PageAsync`, `CursorPageAsync`, `TableAsync` and `CursorTableAsync` have the core's trace span and duration metric (decision 164).

### Changed
- `PageAsync`, `TableAsync` and `PaginateAsync` read the rows first, and count them only when the page doesn't give the total: a page that isn't
  full, or an empty page 1, is one query instead of two. The results are the same.

## [10.0.0] - 2026-12-18

The first stable release, with the version moved from `0.19.2-preview` to `10.0.0` so that its major follows EF Core's (decisions 037,
117). The provider packages and the test kit release at the same version. Built against EF Core 10 (`Microsoft.EntityFrameworkCore`
10.0.15) on `net10.0`. Depends on Steverzag.QueryShaper `[1.0.0, 2.0.0)`, which depends on Steverzag.PropertySelectors
`[1.0.0, 2.0.0)`. Package validation passes against `0.19.2-preview`.

Moving from a preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package.

### Changed
- An overflow in the database names `Exp()` and `Pow()` beside casts and arithmetic, and lists the request's `Exp()` and `Pow()` calls
  (R41). It listed only casts.

## [0.19.2-preview] - 2026-12-18

`MappedOnly` gives PostgreSQL the columns to compare and read dates of a `DateTimeOffset` with, and QueryShaper's fixes: see its
`[0.19.2-preview]` notes. Built against EF Core 10 (`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on Steverzag.QueryShaper
`[0.19.2-preview, 0.20.0-a)`. A patch; package validation passes against `0.19.1-preview`.

### Added
- `IDateTimeKinds.Comparable` (decisions 155, 156): the form of a field to compare with a filter value and to read in a column or key, with the
  columns of the model `MappedOnly` reads.

## [0.19.1-preview] - 2026-12-17

`MappedOnly` helps PostgreSQL read date filters, and QueryShaper's fixes: see its `[0.19.1-preview]` notes. Built against EF Core 10
(`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on Steverzag.QueryShaper `[0.19.1-preview, 0.20.0-a)`. A patch;
package validation passes against `0.19.0-preview`.

### Added
- `IDateTimeKinds` (decision 152), for a provider package whose database refuses one kind of `DateTime`: `MappedOnly` gives it the model.

### Changed
- `MappedOnly` also tells the PostgreSQL preset which `DateTime` columns have a time zone (decision 152).

## [0.19.0-preview] - 2026-12-17

No change of its own: it brings QueryShaper's, one break included, see its `[0.19.0-preview]` notes. Built against EF Core 10
(`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on Steverzag.QueryShaper `[0.19.0-preview, 0.20.0-a)`. Package
validation passes against `0.18.2-preview`.

## [0.18.2-preview] - 2026-12-17

No change of its own: it brings QueryShaper's fixes, see its `[0.18.2-preview]` notes. Built against EF Core 10
(`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on Steverzag.QueryShaper `[0.18.2-preview, 0.19.0-a)`. A patch;
package validation passes against `0.18.1-preview`.

## [0.18.1-preview] - 2026-12-16

Clearer errors from the demos' `0.18.0-preview` reports, and QueryShaper's crash fix: see its `[0.18.1-preview]` notes. Built against
EF Core 10 (`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on Steverzag.QueryShaper `[0.18.1-preview, 0.19.0-a)`. A
patch; package validation passes against `0.18.0-preview`.

### Changed
- A number out of range in the database also lists the request's `Round()` calls with computed digits. PostgreSQL takes
  `Price|Round(50 + 49)` and gives a number .NET can't hold; the message blamed casts only.
- A query an endpoint passes that EF Core can't translate says so when it ran with no preset while a store has a source of
  its rows: the exception names the store to pick with `InStore` (decision 149). It's still a server error of the same type, with
  EF Core's as the `InnerException`.

## [0.18.0-preview] - 2026-12-16

A preview before 1.0. Built against EF Core 10 (`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on
Steverzag.QueryShaper `[0.18.0-preview, 0.19.0-a)` and moves with its minor; package validation passes against
`0.17.0-preview` with no suppressions. QueryShaper's breaking changes (stores, checks at host start) reach the app through this
package: see its `[0.18.0-preview]` notes.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Changed
- A `Round` whose computed digits are out of .NET's range, where EF computes it in .NET, is a 400 that lists the request's
  `Round()` calls (decision 146). Before, it was a 500.
- `MappedOnly<TDbContext>()` reads the EF model when the host starts (decision 145), not on the first request.

## [0.17.0-preview] - 2026-12-11

A preview before 1.0. Built against EF Core 10 (`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on
Steverzag.QueryShaper `[0.17.0-preview, 0.18.0-a)`. A minor release (it breaks: `Page<T>`); package validation passes
against `0.16.0-preview`, with the changes listed in `CompatibilitySuppressions.xml`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Breaking
- `PageAsync` returns `Page<T>`, the renamed `PaginatedList<T>` (decision 136).

## [0.16.0-preview] - 2026-12-11

The last preview before 1.0, with every change planned for it (the prerelease sprint). Built against EF Core 10
(`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`. Depends on Steverzag.QueryShaper `[0.16.0-preview, 0.17.0-a)`.
A minor release (it breaks); package validation passes against `0.15.0-preview`, with the removals listed in
`CompatibilitySuppressions.xml`. The provider presets moved to the new provider packages.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Breaking
- The provider presets move to a package per database (decisions 098, 109.5, 109.6):
  `Steverzag.QueryShaper.EntityFrameworkCore.Sqlite`, `.SqlServer` and `.PostgreSql`, each with a presets class
  (`SqlitePresets.Default`) for the core's `QueryShaperOptions.QueryPreset`. `ProviderMemberFilters`,
  `ProviderUnsortableTypes`, `ProviderUnsupportedConditions` and `ProviderNames` are removed, `For(…)` included: an app
  that picks its database at deploy time switches over the packages it references.
- `MappedOnly` moves to the preset (decisions 099.6, 110): `preset.MappedOnly<TDbContext>()` reads the context's model
  from the app's services once, at startup, with no scope in `Configure`; `preset.MappedOnly(model)` stays for a model
  at hand. It also sets the preset's `Navigations`, so `NavigationsOf` is removed. `SelectorPolicy.MappedOnly(…)`, the
  `DbContext` overloads, `MappedMemberFilters` and `ModelNavigations` are removed (the class is `ModelPresets`).
- `CursorTableAsync` returns a `CursorTablePage` (was `TableCursorPage`). Upgrade notes: `docs/upgrading-to-1.0.md`.
- The obsolete methods are removed (decision 095), each `[Obsolete]` since `[0.8.0-preview]`. Upgrade notes:
  `ApplyPagedAsync` → `PageAsync`, `ApplyCursorPagedAsync` → `CursorPageAsync`, and `ApplyGroupedPagedAsync` →
  `TableAsync` with a `TableRequest` (see the core's `[Unreleased]` notes).
- The async readers need a shaper that implements `IQueryShaperPipeline`, as the core's paging extensions do.
- `MappedOnly` also marks the model's optional navigations as possibly null (decision 102), through the policy's
  `MayBeNull`: a navigation whose foreign key isn't required, or a reference to a dependent that isn't required. In
  code without nullable annotations, a value behind one changes from `T` to `T?` in declared types and descriptions,
  matching the `NULL` SQL already returned.
- The interceptors are removed (decision 097): `UseDecimalMathAsDouble`, `UseDoubleRoundingAsDecimal`,
  `UseDateDifferenceTranslation` and `UseAccentInsensitiveSearch` on `DbContextOptionsBuilder`. Each provider's preset now carries
  its versions of the built-ins and its accent folding, so the `DbContext` needs nothing: `o.QueryPreset =
  SqlitePresets.Default` is enough. They apply to what the shaper parses; a selector parsed outside the shaper gets
  them by parsing under the preset's `Policy`.
- The readers turn every data error into a 400 (decision 119), not only an overflow: a date past its type's range is
  "A date is out of range in the database: …", listing the request's date functions (`AddYears()` and the rest) as an
  overflow lists the casts. SQL Server's error numbers are recognized by its preset (`SqlServerPresets.Default`), so a
  shaper on SQL Server without that preset gets a 500 where it got a 400 for an overflow; with the preset, as before.

### Added
- `CursorPaginateAsync` carries `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` (decision 128).
- `CursorPaginateAsync(order, pageSize, after)` on `IQueryable<T>` (decision 105), the trusted keyset paging in one
  async query, beside `PaginateAsync`. The cursor readers page grouped tables and joins (decision 104).

### Fixed

- Every await uses `ConfigureAwait(false)` (`TableAsync`, `PaginateAsync` and the other async readers).

## [0.15.0-preview] - 2026-12-09

Built against EF Core 10 (`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0`.
Depends on Steverzag.QueryShaper `[0.15.0-preview, 0.16.0-a)` and moves with its minor. No change of its own and no
API change; package validation passes against `0.14.0-preview`. QueryShaper's fixes (date literal columns and keys
on SQL Server and PostgreSQL, `DateTimeOffset` literals in union branches on PostgreSQL) reach `TableAsync` through
it, and so does one of its breaking changes (such a union slot reads back at UTC); see QueryShaper's
`[0.15.0-preview]` notes.

## [0.14.0-preview] - 2026-12-08

Built against EF Core 10 (`Microsoft.EntityFrameworkCore` 10.0.15) on `net10.0` (decision 094, Shapely Lens finding R2).
Depends on Steverzag.QueryShaper `[0.14.0-preview, 0.15.0-a)` and moves with its minor. Package validation passes
against `0.13.0-preview`. QueryShaper's breaking changes (`net10.0`, a bad describe `depth` is a 400) reach the app
through it; see QueryShaper's `[0.14.0-preview]` notes.

### Breaking
- Targets `net10.0` only, on EF Core 10. `0.13.0-preview` is the last release for `net9.0` and EF Core 9. Upgrade
  notes: move the app to .NET 10 and EF Core 10 first.

### Added
- `CursorTableAsync` (with a source, or on a named source): a per-row table read by cursor, in one query with no count,
  with the primary key ending the order (Shapely Lens finding R4).
- `ModelNavigations.NavigationsOf(options, model)` (and a `DbContext` overload): sets `QueryShaperOptions.Navigations`
  from an EF Core model, so joins follow only navigations, skip navigations and owned collections, a complex or owned
  reference is a 400 that says to read its members, and `FieldDescription.Joinable` is exact (Shapely Lens finding
  R13). Chains one call per model. Names are working names.
- `CursorTableAsync(request)` on a named source reads a source registered with an async factory, through the core's
  new `QueryCursorTableAsync` (Shapely Lens finding R17). Needs the core release that adds it.

### Changed
- The provider presets are re-measured on EF Core 10. They allow more (nothing that ran before is refused):
  - `ProviderMemberFilters.SqlServer` allows `Microsecond` and `Nanosecond` on `DateTime`, `DateTimeOffset` and
    `TimeOnly`, `Microseconds` and `Nanoseconds` on `TimeSpan`, and `DateOnly.DayNumber`.
  - `ProviderMemberFilters.Sqlite` allows `DateOnly.DayNumber`.
  - `ProviderUnsortableTypes.Sqlite` no longer lists `decimal`: EF Core 10 sorts it.
  - `ProviderUnsupportedConditions.Sqlite` no longer lists `In` / `NotIn` on `ulong`: EF Core 10 runs them correctly.
- `UseDateDifferenceTranslation()` is no longer needed for a difference between two `DateOnly` values: EF Core 10
  translates `DayNumber` on every provider.
- `IsEmpty` / `IsNotEmpty` on a complex property now run (EF Core 10 translates the comparison to `null`); the docs'
  "complex types are never null" limit is gone.
- Docs only: `MappedOnly` with several `DbContext`s. Chain one call per model; the provider presets assume every
  context uses the same provider (Shapely Lens finding R1). No code change.

## [0.13.0-preview] - 2026-12-07

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.13.0-preview, 0.14.0-a)` and moves with its minor. No change of its own and no
API change; package validation passes against `0.12.1-preview`. QueryShaper's breaking change (a union branch or
blend side with a field it doesn't have is a 400) reaches `TableAsync` and `ValidateAsync` through it; see
QueryShaper's `[0.13.0-preview]` notes.

## [0.12.1-preview] - 2026-12-07

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.12.1-preview, 0.13.0-a)`, the version it compiles against. A fix-only release: the Shapely Shop
finding N20 against `0.12.0-preview`. No API change; package validation passes against `0.12.0-preview`. The 400's
path and type are unchanged, so nothing to change from 0.12.0; only its detail gains the list of casts.

### Fixed

- The 400 for an overflow in the database didn't say which cast it could be (Shapely Shop N20). Its path is still
  `""`, since the database doesn't say where it overflowed, but the detail now lists the request's `ToInt()` and
  `ToLong()` casts with their paths, up to five: "… The request's casts: 'Subtotal|ToInt()' at columns[0],
  '(Subtotal * 10000000)|ToInt()' at columns[1]." It covers `let`, `filters`, `order`, `groupBy`, `columns` and
  `having`, and a union branch's or blend side's columns and filters. With no cast in the request, the detail is as
  before.

## [0.12.0-preview] - 2026-12-06

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.12.0-preview, 0.13.0-a)`, for `LeftJoinRow`, and moves with its minor. No API
change; package validation passes against `0.11.0-preview`. Fixed: an overflow in the database is a 400 (Shapely Shop
N16). A client that caught the provider's overflow exception around these readers gets a `QueryRequestException`
instead.

### Fixed

- A value out of range in the database, such as `Big|ToInt()` or `(Subtotal * 10000000)|ToInt()` past an `int`,
  came out of `TableAsync`, `PageAsync`, `CursorPageAsync` and `ApplyGroupedPagedAsync` as the provider's exception,
  so a 500 (Shapely Shop N16). It's now a `QueryRequestException` at path `""`: the database doesn't say which part of
  the request overflowed. It's recognized as `OverflowException` (SQLite, while reading), SQLSTATE 22003 (PostgreSQL)
  and SQL Server errors 8115 and 232. A query you run yourself still gets the provider's exception.
- The primary key of a `left` join's side is found through QueryShaper's new `LeftJoinRow` too (Shapely Shop N17),
  so the release needs the QueryShaper version that adds it.

## [0.11.0-preview] - 2026-12-06

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.11.0-preview, 0.12.0-a)`, for `JoinRow` and `QueryTableAsync`. Additive;
package validation passes against `0.10.0-preview`. Added: joins and row sets through `TableAsync`. Fixed:
`MappedOnly` with relations and selector members (Shapely Shop finding N14).

### Added

- Joins (QueryShaper's decision 091): `TableAsync` orders the rows of a joined table by each side's primary key, a
  navigation's side included, after the request's order.
- Row sets (QueryShaper's decision 093): `TableAsync(request)` goes through `IQueryShaper.QueryTableAsync`, so a
  `"rowSet"` data source is resolved with the app's `AddRowSets` resolver and read in memory; it counts and reads such
  rows without EF's async operators.

### Fixed

- `MappedOnly` hid every relation between named sources and every `SelectorMembers` member, since the EF model never
  maps one: `{ "columns": ["Purchases|Count()"] }` was a 400 "Property 'Purchases' was not found". It now hides only CLR
  properties the model doesn't map; a member the server declares stays allowed, and the fields read through it keep
  the filter's rules. To hide one, add an `Except` rule. (Shapely Shop finding N14)

## [0.10.0-preview] - 2026-12-05

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.10.0-preview, 0.11.0-a)`. No changes of its own; released to follow QueryShaper's
minor. `TableAsync` over named sources reads relations (QueryShaper decision 090), tested on SQLite, SQL Server and
PostgreSQL. Package validation passes against `0.9.0-preview`.

## [0.9.0-preview] - 2026-12-05

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.9.0-preview, 0.10.0-a)`. Additive; package validation passes against
`0.8.0-preview`. Added: `TableAsync` over named sources and unions (decision 089); tables with `Previous(n)` /
`Next(n)` (decision 088).

### Added

- `shaper.TableAsync(request, ct)` without a source, for a shaper bound with `WithContext`: reads the named source the
  request chooses (QueryShaper decision 089), with that source's primary key as the fallback order, or a union of
  them, ordered by branch and each source's primary key.

### Changed

- `TableAsync` reads through `TableQuery.ForPage` (QueryShaper decision 088), so a table with `Previous(n)`, `Next(n)`
  or an app's in-memory function is computed after reading, with the rows around the page.

## [0.8.0-preview] - 2026-12-04

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.8.0-preview, 0.9.0-a)`. Additive; package validation passes against
`0.7.0-preview`. Added: `TableAsync` (decision 083) and the new names of decision 086.

### Added

- `TableAsync<T>` (QueryShaper decision 083): applies a `TableRequest` and reads its page in two async
  queries. Without `groupBy`, the entity's primary key is the fallback order, as in `PageAsync`.
- `PageAsync<T>`, `PageAsync<TIn, TOut>`, `CursorPageAsync<T>` and `CursorPageAsync<TIn, TOut>` (QueryShaper decision
  086): the new names of `ApplyPagedAsync` and `ApplyCursorPagedAsync`, unchanged in what they do. They call the
  shaper's steps through `IQueryShaperPipeline`, so a hand-written shaper keeps working.

### Deprecated

- `ApplyGroupedPagedAsync` is `[Obsolete]`: use `TableAsync` with a `TableRequest`. See the core's upgrade
  notes.
- `ApplyPagedAsync` → `PageAsync` and `ApplyCursorPagedAsync` → `CursorPageAsync` are `[Obsolete]` forwarders, to be
  removed before 1.0.

## [0.7.0-preview] - 2026-12-03

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.7.0-preview, 0.8.0-a)`. Breaking: the namespaces (QueryShaper decision 082).
Added: `ApplyCursorPagedAsync` (decision 081).

### Breaking

- **Namespaces follow the core's** (QueryShaper decision 082). No behaviour change; update `using`s:
  - `ApplyPagedAsync`, `ApplyGroupedPagedAsync` and `ApplyCursorPagedAsync` move to a new class,
    `EntityFrameworkQueryShaperExtensions`, in `Steverzag.QueryShaper`.
  - `EntityFrameworkPaginationExtensions` keeps `PaginateAsync` and moves to `Steverzag.QueryShaper.Linq`.
  - `UseDoubleRoundingAsDecimal`, `UseDecimalMathAsDouble`, `UseDateDifferenceTranslation` and
    `UseAccentInsensitiveSearch` move to `Microsoft.EntityFrameworkCore`, next to `UseSqlServer`.
  - The member filters (`MappedOnly`, `ProviderUnsortableTypes`, …) stay in `Steverzag.QueryShaper.EntityFrameworkCore`.

### Added

- `ApplyCursorPagedAsync<T>` and `<TIn, TOut>`: cursor (keyset) paging in one async query with no count, with the
  entity's primary key always ending the order (QueryShaper decision 081). Every scalar and date/time type, nullable
  ones included, pages correctly on SQLite, SQL Server and PostgreSQL (`CursorPaginationProviderTests`).

## [0.6.0-preview] - 2026-12-03

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.6.0-preview, 0.7.0-a)`: QueryShaper 0.6 moves to PropertySelectors 0.5, so this
range moves with it (decision 032). No changes of its own. Conditions and `If` / `Switch` translate on SQLite, SQL
Server and PostgreSQL (`ConditionSelectorProviderTests`, `ConditionalSelectorProviderTests`).

## [0.5.0-preview] - 2026-12-02

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.5.0-preview, 0.6.0-a)`: QueryShaper 0.5 is a breaking release
(PropertySelectors grammar 0.4), so this range moves with it (decision 032). No changes of its own; the docs name the
date differences `DiffDays` … `DiffYears`, and `UseDateDifferenceTranslation()` covers them as before.

## [0.4.0-preview] - 2026-12-01

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.4.0-preview, 0.5.0-a)`: QueryShaper 0.4 is a breaking release (PropertySelectors
null propagation), so this range moves with it (decision 032). No changes of its own. The null checks PropertySelectors
now builds (`x.P == null ? null : …`) translate on SQLite, SQL Server and PostgreSQL (`NullOrderProviderTests`).

## [0.3.0-preview] - 2026-12-01

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.3.0-preview, 0.4.0-a)`: QueryShaper 0.3 has a breaking change (Shapely Shop
finding N1), so its 0.x minor moved and this range moves with it (decision 032).

### Changed

- `ApplyGroupedPagedAsync` checks a grouped request's page against QueryShaper's new `MaxGroupPageSize` and
  `DefaultGroupPageSize`, through `IQueryShaper.ResolveGroupPage`. Unset, they're the grid caps, so nothing changes
  until a server sets them (Shapely Shop finding N3, QueryShaper decision 074).

## [0.2.0-preview] - 2026-12-01

Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.2.0-preview, 0.3.0-a)`.

### Added

- `ProviderUnsupportedConditions` (`Sqlite`, `SqlServer`, `PostgreSql`, `For(providerName)`, `For(context)`), for
  `QueryShaperOptions.UnsupportedConditions`. SQLite's set: the four comparisons and `Equals` / `NotEquals` on
  `DateTimeOffset`, and `In` / `NotIn` on `ulong`, found by a probe of every value condition on every type; the other
  two are empty (decision 071, Shapely Shop finding 3 follow-up).
- `UseAccentInsensitiveSearch()`, a query interceptor that runs a search configured with `ignoreAccents: true`: the
  column becomes `unaccent(x)` on PostgreSQL (install the `unaccent` extension) and `x COLLATE
  Latin1_General_100_CS_AI` on SQL Server, where `caseSensitive: true` then compares case. On SQLite such a query
  throws `NotSupportedException` (decision 067, Shapely Shop finding 8).
- `UseDateDifferenceTranslation()`, a query interceptor for SQL Server and SQLite, which don't translate a date
  subtraction: `$FN_DT_DIFFDAYS` and the other differences translate on SQL Server through `DATEDIFF` (exact, for
  `DateTime`, `DateTimeOffset` and `DateOnly`) and on SQLite through `julianday()` (`DateTime` only, to about a
  millisecond). It does nothing on PostgreSQL, which translates them already (decision 065, Shapely Shop finding 6). It
  also lets `$FN_DT_DIFFMONTHS` and `$FN_DT_DIFFYEARS` run on SQL Server for a `DateTimeOffset` (its parts read
  `AT TIME ZONE 'UTC'`) and on SQLite for a `DateTime` (times of day compared as ticks) (decision 066).
- `ApplyGroupedPagedAsync(source, GroupRequest)`: applies a grouped request through `IQueryShaper.ApplyGrouped`, then
  counts the groups and reads one page of them asynchronously (decision 064, Shapely Shop finding 13).
- `UseDoubleRoundingAsDecimal()`, a query interceptor for PostgreSQL: `$FN_MATH_ROUND(n)` on a `double`, `float` or
  integer value (such as a rounded average) translates as `round(x::numeric, n)`, where it used to fail with "could not
  be translated". It does nothing on other providers (decision 056, Shapely Shop finding 2).
- `MappedOnly(model)` / `MappedOnly(dbContext)`, an extension on `MemberFilter`: it narrows a filter to what the EF
  model maps, so a CLR property with no column (a domain-event list, a computed getter, a `[NotMapped]` property) and
  the members of a value-converted property are rejected as a missing member instead of failing in EF as a 500
  (decision 055, Shapely Shop finding 15).

### Fixed

- The `ProviderMemberFilters` presets hide `Guid.Variant`, `Guid.Version` and `decimal.Scale`, which SQLite, SQL
  Server and PostgreSQL don't translate: a filter or an order on one was a 500, and is now a 400 for a hidden member.
  Pinned per provider in `ScalarMemberProviderTests`.

## [0.1.0-preview] - 2026-11-27

First preview. Built against EF Core 9 (`Microsoft.EntityFrameworkCore` 9.0.10) on `net9.0`.
Depends on Steverzag.QueryShaper `[0.1.0-preview, 0.2.0-a)`.

### Added

- Async paging: `ApplyPagedAsync` on `IQueryShaper` for client requests, and `PaginateAsync` for queries built in
  code. When no default order is configured, `ApplyPagedAsync` orders by the entity's primary key, or breaks ties with
  it, so pages are stable with no setup.
- Provider presets for SQLite, SQL Server and PostgreSQL: `ProviderMemberFilters` (members that translate) and
  `ProviderUnsortableTypes`, each with `For(providerName)` and `For(dbContext)`.
- `UseDecimalMathAsDouble()`, a query interceptor for SQLite that lets `ROUND`, `CEILING`, `FLOOR` and `TRUNCATE` over
  a `decimal` translate, in `double` precision.
