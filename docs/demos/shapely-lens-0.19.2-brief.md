# Shapely Lens: move to `0.19.2-preview`

Settles your three `0.19.1-preview` findings, and changes how `NaN` and infinity behave on an upload: that needs a decision on your side.
If both demos come back clean, 1.0 is next. Published on nuget.org 2026-12-18:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.19.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.19.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.19.2-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. No API you use changed. On a throwaway copy of your working tree it
built with no code change: 311 of 315 tests passed. The 4 failures are all in `NonFiniteNumberTests` (section 3). The `.http` file and the UI
weren't run.

## 2. Your findings

- **R38, fixed.** On SQL Server, a negative length written in the request (`Number|Substring(0, -1)`) on a column with a maximum length
  (`nvarchar(20)`, error 536) is a 400, as on `nvarchar(max)`.
- **R39, fixed.** On SQL Server, a `decimal` the server computes that .NET's `decimal` can't hold is a 400, as on the other databases.
- **R40, fixed.** On an upload or a blend, a value out of range has the place of its part as the path: `filters[1].field`, `having[0].field`,
  `groupBy[1]`, `order[0].field`, not just `filters`.

## 3. One change to decide on (decision 157)

On an upload or a blend, a number computed from finite values that comes out `NaN` or infinite is now a 400 at its part, as SQL Server gives
for the same functions. `Sqrt` of a negative and `Log` of zero are a 400 that says a function got a value it can't take. `Exp(1000)`,
`Pow(Clicks, 999)` and `x * 1e308` say a value is out of range. So is a column, key or `let` made only of literals (`Sqrt(-1)`), on any source.
On SQL Server, `Pow(0, -1)` computed by the server is a 400 too (error 8134); it was a 500.

You write `NaN` and infinity as `null`, and your `NonFiniteNumberTests` expect a 200 with `null` in the column. On `0.19.2-preview`:

- `A_table_writes_NaN_and_infinity_as_null_and_keeps_the_other_values` (all 3 cases) gets a 400 at `columns[1]`.
- `A_saved_report_with_NaN_is_saved_with_the_tables_checksum_and_checks_as_the_same` gets a 400 at `request.columns[1]` when it saves.
- A report saved earlier that computes `NaN` fails its check now, where it was `same`.

`NaN` or infinity already in the data, rather than computed, is still read as it is (an upload's `"NaN"` with `ParseDouble()`), so your
writer still has that case to handle. Whether to keep writing `null` for it, and how to update the tests, is your call.

## 4. Also new

- **Dates past the year 9999** that a database can hold and .NET can't are a 400 on PostgreSQL. On SQL Server they already were.
- A `let` made only of literals gets the message a column gets: `Round(2.5, 50 + 49)` names the digits.

## 5. Known limits, after 1.0

- Literals inside a value the database computes (`Id + Sqrt(-1)`, `Id + 2000000000 * 2`) are computed in C# by EF: `NaN` is still a 500 on
  SQL Server, and a whole number still wraps around.
- On SQL Server, `Max(If(Flag, Id / 0, Id / 0))` and `Max(DateOnly("2000-01-01"))` (and `DateTime`) are still a 500.

## 6. Check and report back

Re-run the tests, the 22 saved reports and the `.http` file. Apart from section 3, expect the same rows. Compare requests on both versions
again, uploads and blends most of all, and look for any that turned from a 200 into a 400: each should be a `NaN` or infinity you computed.
Then run R38 to R40.

Add "Against `0.19.2-preview`" to `docs/FINDINGS.md`: test totals, regressions, what you decided for section 3, and new findings from R41.
Is there anything that should stop 1.0?

Leave commits to the user, and remind them.
