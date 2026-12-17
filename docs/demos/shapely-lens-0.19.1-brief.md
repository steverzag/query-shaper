# Shapely Lens: move to `0.19.1-preview`

Settles your four `0.19.0-preview` findings. If both demos come back clean, 1.0 is next. Published on nuget.org 2026-12-17:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.19.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.19.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.19.1-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. Nothing else: no API you use changed. On a throwaway copy of your
working tree it built with no code change and all 296 tests passed. The `.http` file and the UI weren't run.

## 2. Your findings

- **R34, fixed (decision 151).** On an upload or a blend, where the databases agree on a result, you get it: `Substring` past the end gives
  the text there is, a null argument gives `null`, `Replace` of an empty text changes nothing. Anything else is a 400 at its part: a
  negative start or length, a date or a number out of range. On SQL Server, `Sqrt` of a negative, `Log` of zero and a negative length
  are a 400 too. `Sqrt` of a negative on an upload is still `NaN`.
- **R35, fixed (153).** `Max` and `Min` of a `bool` work on SQL Server, per group and over a row's collection.
- **R36, fixed.** `Lines|Max(Quantity / 0)` works as a key, by cursor too.
- **R37, fixed.** A blend whose columns read no row gives them for every row, as an upload does.

## 3. One change to look for (decision 154)

On an upload or a blend, a whole number that overflows is a 400 at its part, as on SQL Server. It wrapped around to a wrong number. So is a
column, key or `let` made only of literals (`2000000000 * 2`), on any source. A saved report that overflowed without anyone noticing
now fails.

## 4. Known limits, after 1.0

- On SQL Server, `Max(If(Flag, Id / 0, Id / 0))` and `Max(DateOnly("2000-01-01"))` (and `DateTime`) are still a 500.
- Literals multiplied inside a value the database computes (`Id + 2000000000 * 2`) still wrap around.

## 5. Check and report back

Re-run the tests, the 22 saved reports and the `.http` file, and expect the same rows. Compare requests on both versions again, uploads and
blends most of all: that's where this release changed the most. Then run your R34 table and the R35 to R37 cases.

Add "Against `0.19.1-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from R38. Is there anything that should
stop 1.0?

Your work since 0.16 is still uncommitted; leave commits to the user, and remind them.
