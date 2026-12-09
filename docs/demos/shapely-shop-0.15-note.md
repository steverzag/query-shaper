# Shapely Shop: `0.15.0-preview` is out

Published on nuget.org 2026-12-09: PropertySelectors `0.11.0-preview`, QueryShaper and the EF add-on
`0.15.0-preview`. Nothing in this release is aimed at the shop, so treat it as a regression check.

## Upgrade

1. Bump the three packages in `Directory.Packages.props`. No EF Core or Npgsql change: still EF Core `10.0.15`.
2. Breaking changes that might touch you:
   - `TableQuery.Rows` throws `NotSupportedException` for a table with a literal column that's a date, time,
     `TimeSpan`, `Guid` or enum. Read such a table with `Table`, `TableAsync` or `ForPage`.
   - A `DateTimeOffset` literal in a union branch's column reads back at UTC (`+00:00`). On PostgreSQL such a literal
     with a non-zero offset failed before, so this is a fix for you.
   - Grammar 0.8 adds the built-ins `DateTimeOffset(…)` and `ToDateOnly()`. A custom function you register with
     either name now collides; check the shop's registrations.
   - In the non-generic form, an unknown property's error now has the whole selector as `Selector` and a `Position`
     into it.

## What's new, in case it helps the shop

- Date literal columns and `groupBy` keys (`DateOnly("2026-01-01")`, `DateTime("…Z")`, …) work on PostgreSQL; a
  `DateTime` literal still needs `Z` there.
- `DateTimeOffset("…")` literals and `ToDateOnly()` in selectors.
- `IQueryShaper.Limits`: the `QueryLimits` without describing anything.

You don't need to adopt any of these. Use one only if it replaces something the shop does by hand.

## Report back

Report as before under "Against `0.15.0-preview`" in `docs/FINDINGS.md`: whether the C# compiled unchanged, the test
and `.http` totals, and any regressions or new findings (numbered from the next N).
