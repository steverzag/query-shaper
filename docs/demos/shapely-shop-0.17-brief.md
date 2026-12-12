# Shapely Shop: move to `0.17.0-preview`

A preview before 1.0 with the fixes from your `0.16.0-preview` report (N22, N23, the wishes) and a review of what the
grammar's built-ins mean. It's a smaller move than 0.16. Published on nuget.org 2026-12-11:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.13.0-preview` |
| Steverzag.QueryShaper | `0.17.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.17.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.17.0-preview` |

Still `net10.0`, EF Core `10.0.15`, Npgsql provider `10.0.4` or later. Detail: the changelogs' `[0.13.0-preview]` /
`[0.17.0-preview]` entries and decisions 134–143 in `docs/decisions.md`. `docs/upgrading-to-1.0.md` now opens with a
"Step by step" list and a "Requirements" table (your N23 and wish 5).

## 1. Upgrade

1. Bump the four packages in `Directory.Packages.props`.
2. Fix the build:
   - **`PaginatedList<T>` is `Page<T>`** (decision 136, your wish 4). Same members, same JSON: rename the type in the
     five grid endpoints and anywhere else it's named. The UI's types don't change.
3. Start the app. The shaper now checks more at startup, and stops with a message naming what's wrong:
   - **Map members and default orders are parsed under the preset** (decision 134, your N22). One that reads
     something the preset hides fails at startup instead of running, a `[NotMapped]` property under `MappedOnly`
     included: write the computation as the selector, or leave that type out of `MappedOnly`.
   - **A map member read through an optional navigation is nullable** under `MappedOnly`, as a client's selector
     already was. Into a non-nullable DTO property it fails at startup ("the source can be null and the destination
     can't"): make the DTO property nullable, as SQL already returned null there.
   - If you had a workaround for N22 (a `Round` moved out of a map, say), it can go back now.
4. Behavior changes to watch for in tests:
   - **`Round` is C#'s `Math.Round` in memory: half to even** (decision 138, reversing the 0.16 behavior).
     `Round(2.5)` is 2 in memory, and in a `Round` that reads no column, which EF computes in .NET. On a column it's
     PostgreSQL's `round`, half away from zero (3), as plain EF does. The function notes say so; if the shop needs
     away from zero in memory too, register your own `Round`.
   - **An in-memory source** (`list.AsQueryable()`) passed to the shaper is read under your `SelectorPolicy` with no
     preset (decision 135): the preset's hidden members, unsortable types and unsupported conditions don't apply to it.
   - `CountDistinct`, casts and division by zero are unchanged (decisions 139–143 kept them, now documented).

## 2. Regression check

Re-run the tests, `.http` files and saved views. Expect the same rows. The `Round` in your map now runs in the SQL
(N22), so its values match PostgreSQL's rounding; a midpoint difference between a value rounded in memory and one
rounded in SQL is expected. Anything else is a finding.

## 3. Report back

Under "Against `0.17.0-preview`" in `docs/FINDINGS.md`: what you had to change (and whether the guide told you), the
test and `.http` totals, regressions, and new findings numbered from N24. Also say whether the guide's new "Step by
step" list and the paragraph on how `o.SelectorPolicy`, `Create(policy)` and the preset combine
(`docs/query-shaper/guides/configuration.md`) answer what you asked, and anything you'd still want different at 1.0.
