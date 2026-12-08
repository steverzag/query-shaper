# Shapely Shop: `0.14.0-preview` is out

Published on nuget.org 2026-12-08: PropertySelectors `0.10.1-preview`, QueryShaper and the EF add-on
`0.14.0-preview`. The changes come from the second demo's findings (Shapely Lens). Nothing in this release is aimed at
the shop, so treat it as a regression check.

## Upgrade

1. Bump the three packages in `Directory.Packages.props`.
2. **EF Core:** the packages now target `net10.0` and depend on `Microsoft.EntityFrameworkCore` `10.0.15`. You pin
   `10.0.14`, so raise EF Core to `10.0.15` or later. Check that Npgsql `10.0.3` still resolves with it; if it
   doesn't, take the latest Npgsql `10.0.x`.
3. Breaking changes that might touch you:
   - A bad describe `depth` is now a 400 (`QueryRequestException` at path `depth`) instead of an
     `ArgumentOutOfRangeException`. The cap is `QueryShaperOptions.MaxDescribeDepth` (5).
   - A relation or union across two `DbContext`s is a 400. The shop has one context, so this shouldn't touch you.

## What's new, in case it helps the shop

- `CursorTableAsync(request)`: a per-row table read by cursor, with no count.
- `AddScopedQueryShaper(sp => filter)`: registers `IQueryShaper` per request with your member filter.
- `ModelNavigations.NavigationsOf(options, db)` and `FieldDescription.Joinable`: which fields can be joined.
- `depth: 0` on the describe calls; `QueryDescription.Kind`; the row set and blend limits in `QueryLimits`.
- `AddSource` with an async factory.

You don't need to adopt any of these. Use one only if it replaces something the shop does by hand.

## Report back

Report as before under "Against `0.14.0-preview`" in `docs/FINDINGS.md`: whether the C# compiled unchanged, the test
and `.http` totals, and any regressions or new findings (numbered from the next N).
