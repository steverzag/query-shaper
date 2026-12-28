# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.Sqlite

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

## [10.2.0] - 2026-12-28

Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.2.0`. Package validation passes against `10.1.0`.

### Changed
- With PropertySelectors `1.3.0`, the preset hides what doesn't translate: `ToTimeOnly()`, `ToDateOnly()` on a `DateTimeOffset` and `ToText()` on a
  `DayOfWeek`. The text of a `Guid` is in lowercase, as in .NET, so a filter on it finds its rows.
- `<`, `<=`, `>` and `>=` between two `TimeSpan` or two `DateTimeOffset` values are hidden. In a filter or an order they were a 500; in a table's columns they ran in memory,
  and are now a 400 too.

### Fixed
- `In` and `NotIn` on a `DateTimeOffset`, and the function `In`, are a 400, as `Equals` and `NotEquals` already were. SQLite compared the stored text, so
  `In` missed a row stored at an offset other than UTC, and `NotIn` returned it.
- `Join("-", Name)`, with one value, was a 500 outside a table's columns.

## [10.1.0] - 2026-12-23

Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.1.0`. Package validation passes against `10.0.0`.

### Changed
- The preset hides `DistinctBy(key)`, new in Steverzag.PropertySelectors `1.1.0`: EF Core 10 doesn't translate it, so it's a 400 at its part
  rather than a 500. It still runs on an upload and a blend, and a function of your own with that name isn't affected.
- `Last()` on rows nothing orders (`Reviews|Last()|Stars`) is a 400 at its part that says to write `OrderBy(…)` before it. EF Core can't run it, so it was a 500.
- `Take` and `Skip` with a count read from the row (`Reviews|Take(Quantity)`) are a 400 at their part: SQLite's `LIMIT` can't name a column. It was a 500.
- An aggregate of the group read for each element (`Count(Id > $root.Id|Min())`), where SQLite can't compute it, is a 400. It was a 500.

### Fixed
- On a list of values, `Any`, `All` and `Where` with a comparison that reads the element on both sides (`Tags|Any($ == $|Trim())`) run. EF Core couldn't
  translate some of them, a 500.
- A computed count below zero in `Take` (`Reviews|Take(0 - 1)`) is zero, as in C#. SQLite reads it as no limit, so it gave every row.

## [10.0.0] - 2026-12-18

The first stable release, at the EF family's `10.0.0` (decision 117). Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `10.0.0`. No changes of its own; package validation passes against
`0.19.2-preview`.

## [0.19.2-preview] - 2026-12-18

Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.19.2-preview`. No changes of its own; released in lockstep with the EF family.

## [0.19.1-preview] - 2026-12-17

Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.19.1-preview`.

### Fixed
- The preset recognizes a `decimal` computed past its range as a request error.

## [0.19.0-preview] - 2026-12-17

No change of its own: it moves with the EF family. Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.19.0-preview`.

## [0.18.2-preview] - 2026-12-17

No change of its own: it moves with the EF family. Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.2-preview`.

## [0.18.1-preview] - 2026-12-16

No change of its own: it moves with the EF family, which brings a crash fix. Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.1-preview`.

## [0.18.0-preview] - 2026-12-16

A preview before 1.0. No change of its own: it moves with the EF family. Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

## [0.17.0-preview] - 2026-12-11

A preview before 1.0. Built against `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.17.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Fixed
- A `Round` that reads no row (`Round(2.5)`, a rounded `let` value) is the built-in, which EF computes in .NET: C#'s
  `Math.Round`, half to even (decisions 135 and 138, Shapely Lens R21). On a column it's the database's `ROUND`, half
  away from zero.

## [0.16.0-preview] - 2026-12-11

The package's first release, with the EF family's last preview before 1.0. Built against
`Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 on `net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore
`0.16.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Added
- `SqlitePresets.Default`, the SQLite preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.Sqlite`, `ProviderUnsortableTypes.Sqlite` and `ProviderUnsupportedConditions.Sqlite` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
- The preset carries SQLite's versions of the built-ins (decision 097), which `UseDecimalMathAsDouble` and
  `UseDateDifferenceTranslation` gave before: `Round`, `Ceiling`, `Floor`, `Truncate`, `ToInt` and `ToLong` on a
  `decimal` compute in `double`, and the date differences on `DateTime` compute from ticks. The date differences and
  `Add…` functions on `DateTimeOffset` are hidden. `FoldAccents` is `null`: SQLite can't fold accents, so a shaper
  whose configured search ignores accents doesn't start with this preset.
