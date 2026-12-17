# Shapely Shop: move to `0.19.0-preview`

Settles your `0.18.2-preview` findings and makes one behavior break. If both demos come back clean, 1.0 is next. Published on nuget.org
2026-12-17:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.19.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.19.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.19.0-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. Nothing else: no API changed. On a throwaway copy of your working
tree it built with no code change and all 124 tests passed. The `.http` files weren't run.

## 2. The break (decision 150)

Maps and default orders use the same preset as the rest of the query: the store's you picked, otherwise `o.QueryPreset`. Before, with no
store picked, they used the preset of the only store with their type, even with `o.QueryPreset` set. The shop sets the same preset in
both places, so nothing should change. It now matters more that `o.QueryPreset` is set, for any map or default order on an unbound
shaper. The guide has a table: "Which preset a map uses" in `configuration.md`.

## 3. Your findings

- **N32, fixed:** over rows in memory (row sets, blends, lists), a table reads the clock once per query. `Now()` as a key gives one group,
  and as a column the same value in every row. A `let` of `"Now()"` is still its own reading.
- **N33, fixed:** the precise messages are back ("it doesn't fit in an int", "from 0 to 28 for a decimal, not 99"), on a database source
  too. A `let` keeps the general text.

## 4. Also new, from Lens's report

`Sum` of a value that is always `null` (`Sum(Total / 0)`) is `0`, and `Min` and `Max` are `null`, in every part of a request. On PostgreSQL
`Sum` was a 500, and so were `Min` and `Max` in `having`.

## 5. Check and report back

Re-run the tests, the `.http` files and the vendor checks, and expect the same results. Comparing requests on both versions, as last
time, is the best check there is: please repeat it, with the mapped endpoints (orders, products, customers, shipments, returns) and
their default orders in the mix. Then your N32 and N33 cases.

Add "Against `0.19.0-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from N34. This is meant to be the last
preview: is there anything that should stop 1.0?

Your 0.18 work is still uncommitted; leave commits to the user.
