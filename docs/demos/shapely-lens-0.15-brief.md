# Shapely Lens: move to `0.15.0-preview`

Your finding R18 against `0.14.0-preview` has shipped, with fixes for date literals in tables. Published on nuget.org
2026-12-09:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.11.0-preview` |
| Steverzag.QueryShaper | `0.15.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.15.0-preview` |

Still `net10.0` and EF Core / `Microsoft.Extensions.*` `10.0.15`; no dependency bump. Changelogs: `src/*/CHANGELOG.md`
in the library repo (upgrade notes under QueryShaper `[0.15.0-preview]` and PropertySelectors `[0.11.0-preview]`).

## 1. Upgrade, then the regression check

1. Bump the three packages in `Directory.Packages.props`. Change nothing else yet.
2. Build. Breaking changes that may touch you:
   - `TableQuery.Rows` throws `NotSupportedException` for a table with a literal column of a type other than a
     number, string or `bool` (a date, time, `TimeSpan`, `Guid` or enum). Read such a table with `Table`, `TableAsync`
     or `ForPage`. On SQL Server, `Rows` on those tables already failed when read.
   - A `DateTimeOffset` literal in a union branch's column reads back at UTC (`+00:00`) on SQL Server, where it kept
     the literal's offset. The instant is the same; convert it in the UI if you show the offset.
   - PropertySelectors' Grammar 0.8 adds the built-ins `DateTimeOffset(…)` and `ToDateOnly()`. If you register a
     custom function with either name, it now collides.
   - In the non-generic form, an unknown property's error now has the whole selector as `Selector` and a `Position`
     into it. If the builder highlights errors from `Position`, check it still points at the right name.
3. Re-run the 22 saved reports. Expect identical counts and checksums. Report any difference as a finding.
4. Re-run your tests and `.http` files and report the totals.

## 2. Adopt what was built for you

Use the docs (`docs/query-shaper.md`, `docs/property-selectors.md`) and say where they fell short.

- **R18, `IQueryShaper.Limits`.** Replace the upload form's `DescribeSources(depth: 1)[0].Fields.Limits` with
  `shaper.Limits`. It needs no context and equals every description's `Limits`.
- **Date literal columns and keys.** A column or `groupBy` key such as `DateOnly("2026-01-01")` (also `DateTime`,
  `TimeOnly`, `DateTimeOffset`, or a `let` variable holding one) threw `InvalidCastException` on SQL Server. It's
  filled in after reading now. If the builder blocked or worked around date literal columns, lift that and try one
  per row and one grouped.
- **New in the grammar.** `DateTimeOffset("2024-03-15T10:30:00+02:00")` (needs `Z` or an offset) and
  `At|ToDateOnly()` (a `DateTime`'s date; translated on SQL Server for filters, order and group keys). Grouping
  WebEvents by day with `ToDateOnly()` is a good test, if a report needs it.

## 3. Report back

Follow the usual format in `docs/FINDINGS.md` under "Against `0.15.0-preview`": what held, any regressions, new
findings numbered from R19. Include the 22-report result, the test and `.http` totals, and a line per adopted item
(kept, dropped, or why not).
