# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

## [10.2.0] - 2026-12-28

Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.2.0`. Package validation passes against `10.1.0`.

### Changed
- With PropertySelectors `1.3.0`, `ToText()` on a `DayOfWeek` is hidden: it would give the number, not the name.
- A column that is `.DateTime` of a `DateTimeOffset` with a variable's literal in a `Coalesce` or `If` (`PaidAt.DateTime|Coalesce(:x)`) is written with `Z`
  (`2025-03-08T23:30:00Z`), as it is with the literal written there. The value is the same, but a client that reads a text without `Z` as local time shows another.

### Fixed
- `ToDateOnly()`, and PropertySelectors `1.3.0`'s `ToTimeOnly()`, on a computed date that can be null (`PaidAt.UtcDateTime|ToDateOnly()`) were a 500: Npgsql
  can't tell the type of the condition that checks for null.
- A date or a time read from an aggregate or a `First()` of `.DateTime` of a `DateTimeOffset` (`Returns|Max(RefundedAt.DateTime)|ToDateOnly()`) was
  another one, with no error, when the session isn't in UTC. The session no longer matters.
- `AddDays`, `AddMonths` and `AddYears` on a `DateTime` with a time zone (`PaidAt.UtcDateTime|AddMonths(1)`) depended on the session's. On a `DateTimeOffset` they still do.
- `In` over a collection's dates (`PaidAt.DateTime|In(Returns|Select(RefundedAt.UtcDateTime))`), a union of `.Date` with a date that has a time zone, and
  `Coalesce` of two dates with an `Add…` were wrong, with no error, when the session isn't in UTC.
- Dates that can be null, with a literal in an `If`, `Coalesce` or `Diff…`, were a 500.
- `Max` and `Min` in a group, over a `Coalesce` of two dates that can be null where one is joined (`Max(PaidAt.DateTime|Coalesce(Shipment.DeliveredAt.DateTime))`),
  were a 500. So was a union's column that is a literal with a function (`DateTime("2026-01-01")|AddDays(1)`).
- `.DateTime` or `.Date` together with `.UtcDateTime`, or a `timestamp` column with a `timestamp with time zone` one, was a 500 in an operator, `Coalesce`, `If`,
  `In` and the `Diff…` functions. The one without a time zone is now read as UTC.
- A `DateTime("…")` literal compared with a `timestamp with time zone` (`PaidAt >= DateTime("2025-06-15")`, `Max(PaidAt)`, `In`, `Coalesce`, `If`, `DiffDays`),
  also in a union's column, was a 500. It's now read as UTC, as a filter's value is. For a `DateTime` column this needs `MappedOnly`.

### Known issues
- With a group key that is a condition always true or false (`1 == 1`), a column that is `Max` or `Min` over a `Coalesce` of `.DateTime` or `.UtcDateTime` with a
  `DateTime("…")` literal (`Max(PaidAt.DateTime|Coalesce(DateTime("2026-01-01")))`) can be a 500. In `10.1.0`, `.DateTime` with a literal of no offset or `Z` ran there; the
  others were already a 500. It runs with a field as the key, and with no key, in a variable.

## [10.1.0] - 2026-12-23

Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `10.1.0`. Package validation passes against `10.0.0`.

### Changed
- The preset hides `DistinctBy(key)`, new in Steverzag.PropertySelectors `1.1.0`: EF Core 10 doesn't translate it, so it's a 400 at its part
  rather than a 500. It still runs on an upload and a blend, and a function of your own with that name isn't affected.
- `Last()` on rows nothing orders (`Reviews|Last()|Stars`) is a 400 at its part that says to write `OrderBy(…)` before it. EF Core can't run it, so it was a 500.
- An aggregate of the group inside another function (`Count(Id > $root.Id|Min())`, `Take($root|Count() - 1)`), where the database can't compute it, is
  a 400 that lists the request's uses of `$root`. It was a 500.

### Fixed
- On a list of values, `Any`, `All` and `Where` with a comparison that reads the element on both sides (`Tags|Any($ == $|Trim())`) run. EF Core couldn't
  translate some of them, a 500.
- `First()`, `Last()` and `ElementAt()` on a `Select` whose value is always `null` (`Tags|Select($|Length / 0)|First()`) give `null`. On a list of values,
  and in a filter on related rows, it was a 500.
- A computed count below zero in `Take` or `Skip` (`Reviews|Take(Reviews|Count() - 3)`) is zero, as in C#. It was a 500.
- An aggregate of ordered rows (`OrderBy(Id)|Count()`, `Distinct()|OrderBy(Id)|Count()`, `OrderBy(Id)|Select(Stars)|Distinct()|Sum()`) runs. The preset
  drops the order, which can't change the value; PostgreSQL refused it inside the aggregate, a 500. An order that `Take` or `Skip` reads stays.

## [10.0.0] - 2026-12-18

The first stable release, at the EF family's `10.0.0` (decision 117). Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `10.0.0`. Package validation passes against `0.19.2-preview`.

### Fixed
- `Round` on a `double` or `float` keeps every digit (decision 158). It went through a cast that keeps 15 significant digits, so
  `123456789.12345678` rounded to 7 places was `123456789.123457`. A value stored just below a half still rounds as written (`2.675` → 2.68),
  as documented in the function notes.

## [0.19.2-preview] - 2026-12-18

Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.19.2-preview`.

### Breaking
- A column or group key of `.DateTime` or `UtcDateTime` of a `DateTimeOffset` is a UTC `DateTime` (decision 156), so its JSON ends in `Z`. A required
  one's `.DateTime` had no `Z`, and `UtcDateTime` was a `DateTimeOffset` (`+00:00`) in a column typed `DateTime`. Upgrade notes: code that reads
  such a value as a `DateTimeOffset`, or a client that compares the text, reads a `DateTime` in UTC.

### Fixed
- A column or group key of `.DateTime` of a nullable `DateTimeOffset`, or inside `Max` or `First()`, is right when the session's time zone isn't
  UTC (decision 156). It was off by that zone's offset. So is `If(Paid, ShippedAt.DateTime, CreatedAt)`, a 500 before.
- A filter on `.DateTime` of a `DateTimeOffset` inside `Max`, `If` or `AddDays`, or with `In` on a nullable one, works (decision 155). It was a 500
  in every form since `0.19.1-preview`. So does one next to a `timestamptz` column, as in `If(Paid, ShippedAt.DateTime, CreatedAt)`.
- A cursor ordered by `.DateTime` of a nullable `DateTimeOffset` works. It was a 500 on the second page.
- A date PostgreSQL holds and .NET can't, past the year 9999 (`CreatedAt|AddYears(9000)`), is a 400 that names the request's date functions
  (`RecognizeDataError`). It was a 500.

## [0.19.1-preview] - 2026-12-17

Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.19.1-preview`.

### Fixed
- A `DateTime` filter value works with `Z`, with an offset and with neither, on every field (decision 152). Each field took one form, and the
  other was a 500: `"2026-11-20"` on a `timestamptz` column, `"2026-11-20T00:00:00Z"` on `.Date` of a `DateTimeOffset`. One with neither is
  read as UTC. For columns, use `MappedOnly`.
- `Max` and `Min` of a `bool` run (decision 153), and of a `Guid` are a request error. Both were a 500.

## [0.19.0-preview] - 2026-12-17

No change of its own: it moves with the EF family. Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.19.0-preview`.

## [0.18.2-preview] - 2026-12-17

No change of its own: it moves with the EF family. Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.2-preview`.

## [0.18.1-preview] - 2026-12-16

No change of its own: it moves with the EF family, which brings a crash fix. Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.1-preview`.

## [0.18.0-preview] - 2026-12-16

A preview before 1.0. No change of its own: it moves with the EF family. Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on
`net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore `0.18.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

## [0.17.0-preview] - 2026-12-11

A preview before 1.0. Built against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on `net10.0`; depends on
Steverzag.QueryShaper.EntityFrameworkCore `0.17.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Changed
- The preset truncates before `ToInt()` and `ToLong()` cast a `double`, `float` or `decimal` (decision 140), since
  PostgreSQL's cast rounds; PropertySelectors no longer does. Without the preset, PostgreSQL rounds there.

### Fixed
- A `Round` that reads no row (`Round(2.5)`, a rounded `let` value) is the built-in, which EF computes in .NET: C#'s
  `Math.Round`, half to even (decisions 135 and 138, Shapely Lens R21). On a column it's the database's `ROUND`, half
  away from zero.

## [0.16.0-preview] - 2026-12-11

The package's first release, with the EF family's last preview before 1.0. Built against
`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 on `net10.0`; depends on Steverzag.QueryShaper.EntityFrameworkCore
`0.16.0-preview`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Added
- `PostgreSqlPresets.Default`, the PostgreSQL preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.PostgreSql`, `ProviderUnsortableTypes.PostgreSql` and `ProviderUnsupportedConditions.PostgreSql` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
- The preset carries PostgreSQL's versions of the built-ins (decision 097): `Round` on a `double` rounds in
  `numeric`, as `UseDoubleRoundingAsDecimal` did, since PostgreSQL rounds a `double precision` half to even. Accents
  fold through `unaccent()`, as `UseAccentInsensitiveSearch` did; the database needs the `unaccent` extension.
