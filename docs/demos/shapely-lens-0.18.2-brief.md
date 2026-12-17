# Shapely Lens: move to `0.18.2-preview`

A patch that settles your `0.18.1-preview` findings. Published on nuget.org 2026-12-17:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.18.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.18.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.18.2-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. Nothing else: no API changed. On a throwaway copy of your working
tree it built with no code change and all tests passed. The saved reports, the `.http` file and the UI weren't run.

## 2. Your findings

- **R31, fixed, and wider than division.** A value that names a field but is the same for every row (`Id / 0`, `Id / :z` with a `let`
  of `0`, `If(1 > 0, 1, Id)`, `Flag || 1 > 0`) was a 500 as the only column on every database, and some were one as a key or an order
  on SQL Server. They work now, and `Id / 0` is `null`. As a key, such a value puts every row in one group; in `order` it's skipped,
  since it can't change anything.
- **R32, fixed:** `2.5m|RoundAway(-1)` as a column, a key or an order fails at its path. In a filter the path is still empty, and
  only the built-in `Round()` calls are listed.

## 3. Also new

- A `groupBy` key that reads the clock (`Now()`, `Today()`) is read in the database again, as the same column is. `0.18.1-preview`
  used the app's clock.
- A `groupBy` key on a fixed value that calls a helper method of your own, from a function you added, is left to the database again.

## 4. Check and report back

This release changes how every table request is planned, so the regression check matters most: re-run the tests, the 22 saved reports
and the `.http` file, and expect the same rows. Then run your R31 table again, through the API and the designer.

Add "Against `0.18.2-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from R33. Is there anything left that
should stop 1.0?

Your 0.18 work is still uncommitted, the stores included; leave commits to the user, and remind them.
