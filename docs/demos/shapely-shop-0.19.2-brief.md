# Shapely Shop: move to `0.19.2-preview`

Settles your three `0.19.1-preview` findings, including N37, which you said would stop 1.0. Two older PostgreSQL bugs found while fixing it
are settled too. If both demos come back clean, 1.0 is next. Published on nuget.org 2026-12-18:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` (no change) |
| Steverzag.QueryShaper | `0.19.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.19.2-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.19.2-preview` |

## 1. Upgrade

Bump the three QueryShaper packages in `Directory.Packages.props`. No API you use changed. On a throwaway copy of your working tree it
built with no code change and all 124 tests passed. The `.http` files weren't run.

## 2. Your findings

- **N37, fixed (decision 155).** A filter on `.DateTime` of a `DateTimeOffset` works inside `Max`, `If` and `AddDays`, with `In` on a
  nullable one, in `having`, and next to a `timestamptz` column (`If(Paid, ShippedAt.DateTime, CreatedAt)`). Your grid of about 850 cases
  should have no 500 left.
- **N38, fixed (decision 157).** On a row set or a blend, a number computed from finite values that comes out `NaN` or infinite is a 400 at
  its part, as PostgreSQL gives for the same functions: `Sqrt(-1)`, `Log(0)`, `Exp(1000)`, `x * 1e308`. So is a column, key or `let` made
  only of literals, on any source. `NaN` or infinity already in the data is read as it is.
- **N39, fixed.** A date past the year 9999 (`CreatedAt|AddYears(9000)`) is a 400 that names the request's date functions.

## 3. One change to look for (decision 156)

On PostgreSQL, a column or group key of `.DateTime` or `UtcDateTime` of a `DateTimeOffset` is now a UTC `DateTime`, so its JSON ends in
`Z`, required or nullable. A required one's `.DateTime` had no `Z`, and `UtcDateTime` came back as a `DateTimeOffset` (`+00:00`). The moment
is the same; the text isn't. A client or `.http` check that compares the text sees the difference.

This also fixes N42, found here: when the database session's time zone isn't UTC, such a column of a nullable `DateTimeOffset`, or inside
`Max` or `First()`, was off by that zone's offset, with no error. It's right in any zone now. N41 is fixed too: a cursor ordered by
`UtcDateTime`, or by `.DateTime` of a nullable `DateTimeOffset`, was a 500 on the second page.

## 4. Known limits, after 1.0, on PostgreSQL

- In a session time zone other than UTC, `Max(If(Paid, ShippedAt.DateTime, SomeTimestampColumn))` is still off by the zone's offset.
- `ShippedAt.DateTime|Coalesce(CreatedAt)`, with `CreatedAt` a `timestamptz` `DateTime`, is right but comes back as a `DateTimeOffset`.
- A union's own filters, and a date written in a selector (`DateTime("2026-01-01T00:00:00Z")`), still need the form the column takes.
- Literals inside a value the database computes (`Id + Sqrt(-1)`) are computed in C# by EF: `NaN` comes back as it is.

## 5. Check and report back

Re-run the tests, the `.http` files and the vendor checks, and repeat the comparison of requests on both versions, mapped grids included.
Expect the same results apart from the 500s above and the `Z` in section 3. For N37, run your grid again. If you can, run part of it with
the database session in another time zone (`Timezone=America/Mexico_City` in the connection string), for columns and keys as well as filters.

Add "Against `0.19.2-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from N43. Is there anything that should
stop 1.0?

Leave commits to the user, and remind them.
