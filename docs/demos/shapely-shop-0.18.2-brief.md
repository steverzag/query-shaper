# Shapely Shop: move to `0.18.2-preview`

A patch that settles your `0.18.1-preview` findings. Published on nuget.org 2026-12-17:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.18.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.18.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.18.2-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. Nothing else: no API changed. On a throwaway copy of your working
tree it built with no code change and all tests passed. The `.http` files weren't run.

## 2. Your findings

- **N30, fixed (my regression):** a `groupBy` key that reads the clock (`Now()`, `Today()`, `Now()|Hour`) is read in the database
  again, so the key and the column agree. `1 > 0` and `let` values are still computed in .NET, a `let` of `"Now()"` included, as in
  `0.18.0-preview`.
- **N31, fixed:** the message names the type, so in the shop it ends the first fix with `or WithContext with its ShopReportContext`.
  It leaves `WithContext` out when binding that type wouldn't pick the store.

## 3. Also new, from Lens's report

- A value that names a field but is the same for every row (`Id / 0`, `If(1 > 0, 1, Id)`, `Flag || 1 > 0`) was a 500 as the only column
  on every database, PostgreSQL included. It works now.
- A column, key or order that reads no row and can't be computed (`3000000000|ToInt()`) fails at its path, not at an empty one.
- A `groupBy` key on a fixed value that calls a helper method of your own, from a function you added, is left to the database again.

## 4. Check and report back

This release changes how every table request is planned, so the regression check matters most: re-run the tests, the `.http` files
and the vendor checks, and expect the same results. Then:

- N30: your request with `Now()` as key and column, with the API and PostgreSQL in different time zones.
- N31: remove `o.QueryPreset` in a scratch copy again, and follow the message's `WithContext` fix as written.

Add "Against `0.18.2-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from N32. Is there anything left that
should stop 1.0?

Your 0.18 work is still uncommitted; leave commits to the user.
