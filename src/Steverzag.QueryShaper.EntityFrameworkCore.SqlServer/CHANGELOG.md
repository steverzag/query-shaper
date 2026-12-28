# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.SqlServer

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

## [10.2.0] - 2026-12-28

Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.2.0`. Package validation passes against `10.1.0`.

### Changed
- With PropertySelectors `1.3.0`, a `TimeSpan` literal below zero, or of 24 hours or more, is a 400: the column is a `time`, which holds
  less than a day, so it would be a 500. The text of a `Guid` is in lowercase, as in .NET.

### Fixed
- After `.Date` or `Today()`, `AddHours`, `AddMinutes`, `AddSeconds`, `AddMilliseconds`, the `Diff…` functions and PropertySelectors `1.3.0`'s `ToTimeOnly()` could be a 500:
  both are a `date` in SQL, with no time. So was a difference from `Today()` (`OrderedAt.Date|DiffDays(Today())`). It's now a `datetime2` at midnight there, and in a union's
  column (`D|AddHours(5)`, with `D` as `OrderedAt.Date` in the branches).
- A `DateTime("…")` literal with a time beside a `.Date` or `Today()` (`OrderedAt.Date < DateTime("2026-01-01T10:00:00")`, `In`, `Coalesce`, `If`) lost its time, and gave
  wrong rows with no error.
- `Coalesce` of a `.Date` keeps the time of what replaces it (`ShippedAt.Date|Coalesce(OrderedAt.Date|AddHours(2))`, or a variable with a time).
- The `Diff…` functions from a literal (`OrderedAt|DiffHours(DateTimeOffset("2026-01-01T10:00:00+05:30"))`) ignored its offset, a 500 or a wrong number with no
  error. They also rounded its milliseconds, and a literal before 1753 was a 500. The same with a function on the
  literal (`DateTime("…")|AddDays(1)`).
- Two `DateTimeOffset("…")` literals of the same instant with different offsets shared a cached query, so the second could give the first one's offset. One with an
  offset other than zero is now sent as a parameter.
- `Join("-", Name)`, with one value, was a 500: `CONCAT_WS` takes two or more.

### Known issues
- `AddDays`, `AddHours` and the like drop the fraction of their number, with no error, as in `10.1.0`: `OrderedAt|AddHours(1.5)` adds one hour, and `AddDays(0.5)`
  adds nothing. Use a smaller unit: `AddMinutes(90)`.

## [10.1.0] - 2026-12-23

Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.1.0`. Package validation passes against `10.0.0`.

### Changed
- The preset hides `DistinctBy(key)`, new in Steverzag.PropertySelectors `1.1.0`: EF Core 10 doesn't translate it, so it's a 400 at its part
  rather than a 500. It still runs on an upload and a blend, and a function of your own with that name isn't affected.
- `Last()` on rows nothing orders (`Reviews|Last()|Stars`) is a 400 at its part that says to write `OrderBy(…)` before it. EF Core can't run it, so it was a 500.
- An aggregate of the group inside another function (`Count(Id > $root.Id|Min())`, `Take($root|Count() - 1)`), where the database can't compute it, is
  a 400 that lists the request's uses of `$root`. It was a 500.
- An aggregate of a row's collection whose value reads both the element and `$root` (`Lines|Sum(Quantity * $root.Rate)`) is a 400 that says how to
  write it instead. SQL Server can't compute it (error 8124), so it was a 500.

### Fixed
- On a list of values, `Any`, `All` and `Where` with a comparison that reads the element on both sides (`Tags|Any($ == $|Trim())`) run. EF Core couldn't
  translate some of them, a 500.
- `First()`, `Last()` and `ElementAt()` on a `Select` whose value is always `null`, through both sides of an `If`
  (`Reviews|Select(If(Stars > 3, Stars / 0, Stars % 0))|First()`), give `null`. It was a 500.
- A computed count below zero in `Take` or `Skip` (`Reviews|Take(Reviews|Count() - 3)`) is zero, as in C#. It was a 500, as was a computed zero in a
  `Take` after a `Skip`.

## [10.0.0] - 2026-12-18

The first stable release, at the EF family's `10.0.0` (decision 117). Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `10.0.0`. No changes of its own; package validation passes against
`0.19.2-preview`.

## [0.19.2-preview] - 2026-12-18

Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.19.2-preview`.

### Fixed
- The preset recognizes as request errors a negative `Substring` length written in the request, on a column with a maximum length (error 536),
  and a `decimal` the server computes that .NET's can't hold. Both were a 500.
- `Pow(0, -1)` computed by the server is a 400 (error 8134, decision 157). It was a 500.

## [0.19.1-preview] - 2026-12-17

Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.19.1-preview`.

### Fixed
- The preset recognizes a square root, logarithm or `Substring` length the server refuses (errors 3623 and 537) as a request error.
- `Max` and `Min` of a `bool` run (decision 153): `Max(Flag)` was a 500.

## [0.19.0-preview] - 2026-12-17

No change of its own: it moves with the EF family. Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.19.0-preview`.

## [0.18.2-preview] - 2026-12-17

No change of its own: it moves with the EF family. Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.2-preview`.

## [0.18.1-preview] - 2026-12-16

No change of its own: it moves with the EF family, which brings a crash fix. Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.1-preview`.

## [0.18.0-preview] - 2026-12-16

A preview before 1.0. No change of its own: it moves with the EF family. Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

## [0.17.0-preview] - 2026-12-11

A preview before 1.0. Built against `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.17.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Changed
- The preset no longer rewrites `Round`: PropertySelectors' `Round` is plain `Math.Round` (decision 138), which EF
  translates to `ROUND` as before.

### Fixed
- A `Round` that reads no row (`Round(2.5)`, a rounded `let` value) is the built-in, which EF computes in .NET: C#'s
  `Math.Round`, half to even (decisions 135 and 138, Shapely Lens R21). On a column it's the database's `ROUND`, half
  away from zero.

## [0.16.0-preview] - 2026-12-11

The package's first release, with the EF family's last preview before 1.0. Built against
`Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 on `net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore
`0.16.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Added
- The preset writes client decimals into the query as constants (decision 132): a decimal parameter is
  `decimal(18,2)` on SQL Server, so `Amount < 10.504` ran as `Amount < 10.50`. Each distinct decimal value compiles
  its own query.
- `SqlServerPresets.Default`, the SQL Server preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.SqlServer`, `ProviderUnsortableTypes.SqlServer` and `ProviderUnsupportedConditions.SqlServer` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
- The preset carries SQL Server's versions of the built-ins (decision 097): the date differences through
  `DATEDIFF`, as `UseDateDifferenceTranslation` gave before, and `Round` without the midpoint argument, which SQL
  Server's `ROUND` already rounds away from zero. Accents fold through the `Latin1_General_100_CS_AI` collation
  (`SqlServerPresets.AccentInsensitiveCollation`), as `UseAccentInsensitiveSearch` did.
- The preset recognizes SQL Server's data errors (decision 119, `RecognizeDataError`): 8115, 232 and 220 as an
  overflow, 517 as a date out of range. Before, the base add-on recognized the overflow numbers by the exception's
  type name.
