# Shapely Lens: move to `0.19.0-preview`

Settles your `0.18.2-preview` finding and makes one behavior break. If both demos come back clean, 1.0 is next. Published on nuget.org
2026-12-17:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.19.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.19.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.19.0-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. Nothing else: no API changed. On a throwaway copy of your working
tree it built with no code change and all 291 tests passed. The saved reports, the `.http` file and the UI weren't run.

## 2. The break (decision 150)

Maps and default orders use the same preset as the rest of the query: the store's you picked, otherwise `o.QueryPreset`. Before, with no
store picked, they used the preset of the only store with their type. Requests on a named source don't change, so Lens shouldn't
notice: its default order is for `Order`, which reports read as a source. Say so if an endpoint of yours reads it another way.

## 3. Your finding

- **R33, fixed, and wider than SQL Server.** `Sum` of a value that is always `null` is `0`, and `Min` and `Max` are `null`, as on an upload:
  in columns, `order`, `having`, `let`, filters, and on a row's collection (`Lines|Sum(Quantity / 0)`). PostgreSQL had failed too.
- **Known limits, after 1.0, on SQL Server:** `Max(If(Flag, Id / 0, Id / 0))` and `Max(DateOnly("2000-01-01"))` are still a 500.

## 4. Also new, from the shop's report

- On uploads and blends, a table reads the clock once per query: `Now()` as a key gives one group, and as a column one value.
- A column, key or order that reads no row and can't be computed has the precise message again ("from 0 to 28 for a decimal, not 99"),
  on a database too.

## 5. Check and report back

Re-run the tests, the 22 saved reports and the `.http` file; expect the same rows. Run your R33 table again, and group an upload by
`Now()`.

Add "Against `0.19.0-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from R34. This is meant to be the last
preview: is there anything that should stop 1.0?

Your 0.18 work is still uncommitted, the stores included; leave commits to the user, and remind them.
