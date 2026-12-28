# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

## [10.2.0] - 2026-12-28

Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`, `xunit.extensibility.core`); depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.2.0`. Package validation passes against `10.1.0`.

### Changed
- The condition guard sends the `DateTimeOffset` values of `In` and `NotIn` in UTC, not at the offset they're stored at. A preset for a database that
  compares them as text, such as SQLite, has to list both in `UnsupportedConditions`.

## [10.1.0] - 2026-12-23

Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`, `xunit.extensibility.core`); depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.1.0`. Package validation passes against `10.0.0`.

### Added
- `JoinRequestProviderTests` covers `Where`, `Take`, `Count` with a condition and `%` over the joined rows of a group, and `$root` and `$` on joined rows.
- `UnionRequestProviderTests` covers `$root` and `$` on the columns of a union.
- `JoinRequestProviderTests` checks that counting, summing or averaging the distinct whole rows of a join or a union is refused.
- Both cover a name after `First()`, `Last()` and `ElementAt()`, with and without such a row.
- `DataErrorProviderTests` checks `QueryRequestException.DataError`.
- `TableRequestProviderTests` checks that a table read with no count has the same pages. The tests that compare a table with LINQ to objects also read
  a page past the end, so each request's `COUNT` still runs in the database.

## [10.0.0] - 2026-12-18

The package's first release on nuget.org, at the EF family's `10.0.0` (decision 117). The previews below were packed with the family
but not published. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`, `xunit.extensibility.core`); depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.0.0`.

### Added
- `DataErrorProviderTests` checks that an `Exp` that overflows in the database is listed.

## [0.19.2-preview] - 2026-12-18

Packed with the EF family; published with 1.0. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`,
`xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore `0.19.2-preview`.

### Added
- `DateTimeFilterProviderTests` covers `.DateTime` of a `DateTimeOffset` inside functions, with `In` and in `having`.
- `CursorPaginationProviderTests` covers dates computed from a `DateTimeOffset`.
- `DateTimeFilterProviderTests` checks that a column or key computed from a `DateTimeOffset` is a `DateTime`.
- `DataErrorProviderTests` covers a date the database holds and .NET can't (past the year 9999), a real literal that is `NaN` or infinite, and
  zero to a negative power.
- A negative `Substring` length on a column with a maximum length, and a `decimal` that .NET can't hold, are in the suite. The `Scalar` entity
  has a `Label` column for it.

## [0.19.1-preview] - 2026-12-17

Packed with the EF family; published with 1.0. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`,
`xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore `0.19.1-preview`.

### Added
- `DateTimeFilterProviderTests`: a date filter value in every form. A provider package adds its subclass.
- `BooleanAggregateProviderTests`: `Max` and `Min` of a `bool` and of a `Guid`. `ProviderFixture.HasGuidExtremes` says whether the database has the second.
- Values a function can't take, a `decimal` overflow, averages of `null`, always-`null` aggregates as group keys, and texts read on a row set as on the database.

## [0.19.0-preview] - 2026-12-17

Packed with the EF family; published with 1.0. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`,
`xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore `0.19.0-preview`.

### Added
- Aggregates of a value that is always `null` (`Sum(Number / 0)`) are in the suite, in every part of a request.

### Changed
- `ComputedDigitsOutOfRange_WhereNoRowIsRead_AreARequestError` expects the precise message for the column.

## [0.18.2-preview] - 2026-12-17

Packed with the EF family; published with 1.0. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`,
`xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.2-preview`.

### Added
- Group keys that read the clock, and columns, keys and orders that name a field but are the same for every row, are in the suite.

### Changed
- `ComputedDigitsOutOfRange_WhereNoRowIsRead_AreARequestError` (was `…_ThatListsTheRounds`) expects the column's path.

## [0.18.1-preview] - 2026-12-16

Packed with the EF family; published with 1.0. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`,
`xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.1-preview`.

### Added
- `ProviderFixture.ComputedDigitsCanOverflow`: whether the database's `ROUND` takes any number of digits and gives a number .NET
  can't hold, as PostgreSQL's does. `false` by default.
- Group keys that read no row, and the message for computed `Round()` digits, are in the suite.

## [0.18.0-preview] - 2026-12-16

Packed with the EF family; published with 1.0. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`,
`xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Added
- `DataErrorProviderTests`: a `Round` with computed digits out of range is a 400 that lists the request's `Round()` calls
  (decision 146).
- `MathTranslationProviderTests`: `Round` with its digits read from a member or computed.

### Changed
- The join, relation and union tests declare their sources and relations in a store (decision 144).

## [0.17.0-preview] - 2026-12-11

Packed with the EF family; published with 1.0. Built on `net10.0` against xUnit 2.9.2 (`xunit.assert`,
`xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore `0.17.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Added
- `MapProviderTests`: a map's `Round` and a default order on it run in the SQL, with the built-in's results (decision
  134).
- `ColumnFreeRoundProviderTests`: a `Round` that reads no row, in a column, a `let` value and a filter, gives C#'s
  result (decisions 135 and 138).

### Changed
- `CastProviderTests`: casts are compared through the preset (decision 140).
- `MathTranslationProviderTests`: at midpoints, `Round` in the database is expected to round half away from zero, the
  databases' `ROUND`, where memory rounds half to even (decision 138).

## [0.16.0-preview] - 2026-12-11

The package's first release, with the EF family's last preview before 1.0. Built on `net10.0` against
xUnit 2.9.2 (`xunit.assert`, `xunit.extensibility.core`); depends on Steverzag.QueryShaper.EntityFrameworkCore
`0.16.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Added
- `ConditionSelectorProviderTests.AConditionField_IsThePredicateItself`: a condition field compared with true or false
  sends the bare condition's SQL and reads the rows memory reads (decision 133).
- `DecimalLiteralProviderTests`: a decimal with more digits than the column's scale reads the rows memory reads
  (decision 132). `ParameterProviderTests` counts EF's compilations: another value compiles no new query, and the
  literals 079.7 keeps as constants compile per value. `WithPrivateQueryCache` shares one uncapped cache per fixture
  type, so counting tests add one EF service provider per provider.
- The provider test kit (decisions 116, 117.3): `ProviderFixture`, the seed model (`MomentContext`), the probes and the
  abstract xUnit test classes the repository's own provider tests run, after EF Core's `…Specification.Tests`
  packages. A provider subclasses the fixture and each test class; the tests hold it to its preset.
- `PresetDraftProviderTests`: runs the probes without a preset and writes what failed as a draft preset, the
  starting point for a new provider's (decision 116.3). `FunctionProbe` probes the built-in functions.
- `ProviderFixture.Shaper`, a shaper with the fixture's preset. The gap properties (`RoundsDecimals`,
  `DateDifferenceTypes` and the rest) are gone: the tests run through the preset.
- `DivisionProviderTests`: a division by zero gives `null` on the provider, as in memory (decision 120).
- `DataErrorProviderTests`: a date past its type's range is a 400 that lists the request's date functions, recognized
  by the fixture's preset (decision 119); `ProviderFixture.FailsOnDateOutOfRange` (`false` on SQLite, which gives
  `null`). `CastProviderTests` runs its shapers with the fixture's preset.
- Grouped tables and joins walked by cursor in the numbered table's order (`JoinRequestProviderTests`, decision 104),
  and `CursorPaginateAsync` in the database's order (`CursorPaginationProviderTests`, decision 105).
- `ParameterProviderTests`: the same request with other values gives the same SQL, with the values as parameters
  (decision 127), for grid and table requests, table pages and cursors.
