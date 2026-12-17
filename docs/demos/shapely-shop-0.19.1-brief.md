# Shapely Shop: move to `0.19.1-preview`

Settles your three `0.19.0-preview` findings. If both demos come back clean, 1.0 is next. Published on nuget.org 2026-12-17:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.19.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.19.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.19.1-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. Nothing else: no API you use changed. On a throwaway copy of your
working tree it built with no code change and all 124 tests passed. The `.http` files weren't run.

## 2. Your findings

- **N34, fixed.** `Average` of a `decimal`, `double` or `float` that is always `null` is `null`, in every part of a request.
- **N35, fixed (decision 152).** A `DateTime` filter value works with `Z`, with an offset and with neither, on every field in your table:
  `CreatedAt.Date`, `CreatedAt.UtcDateTime`, `Now()` and the rest. With neither, it's read as UTC. Your filter editor's `Z` is fine now.
  `CreatedAt` itself is a `DateTimeOffset` and still needs `Z` or an offset; without one it's a 400, as before.
- **N36, documented.** Each side of a blend reads its own clock.

**Known limits, after 1.0, on PostgreSQL:** a union's own filters still need the form the column takes, and so does a date written in a
selector (`DateTime("2026-01-01T00:00:00Z")`). The wrong form is still a 500.

## 3. Also new

- **Overflow (154).** On a row set or a blend, a whole number that overflows is a 400 at its part, as on PostgreSQL. It wrapped around to a
  wrong number. So is a column, key or `let` made only of literals (`2000000000 * 2`), on any source.
- **Values a row can't give (151).** On a row set or a blend, `Substring` past the end gives the text there is, and a date out of range is a
  400; both were a 500. On PostgreSQL, `Sqrt` of a negative, `Log` of zero and a negative length in `Substring` are a 400.
- **`Max` and `Min` of a `bool` (153)** work on PostgreSQL. Of a `Guid`, they're a 400 that says so.

## 4. Check and report back

Re-run the tests, the `.http` files and the vendor checks, and repeat the comparison of requests on both versions, mapped grids included.
Expect the same results apart from the 500s above. For N35, run your table in all three forms, and check the rows as well as the
status. Open the filter editor too, with a filter on `CreatedAt.Date`.

Add "Against `0.19.1-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from N37. Is there anything that should
stop 1.0?

Your work since 0.16 is still uncommitted; leave commits to the user, and remind them.
