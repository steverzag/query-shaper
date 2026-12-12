# Shapely Lens: move to `0.17.0-preview`

A preview before 1.0 with the fixes from your `0.16.0-preview` report (R21, R22, the wishes) and a review of what the
grammar's built-ins mean. It's a smaller move than 0.16. Published on nuget.org 2026-12-11:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.13.0-preview` |
| Steverzag.QueryShaper | `0.17.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.17.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.17.0-preview` |

Still `net10.0`, EF Core `10.0.15`. Detail: the changelogs' `[0.13.0-preview]` / `[0.17.0-preview]` entries and
decisions 134–143 in `docs/decisions.md`.

## 1. Upgrade

1. Bump the four packages.
2. Fix the build:
   - **`PaginatedList<T>` is `Page<T>`** (decision 136). Same members, same JSON: rename it wherever Lens names it.
3. Start the app. The shaper now checks more at startup, and stops with a message naming what's wrong:
   - **A source in no store, or a store with a null preset, stops the shaper** when stores exist and `QueryPreset` is
     null (decision 137, your wish). From a read of `ReportSources.cs`, every source is in a store with a preset, so
     it should start; confirm it, and that a source moved one line too low now fails at startup.
   - **Map members and default orders are parsed under the store's preset** (decision 134): your
     `ConfigureDefaultOrder<Order>` runs under the Sales store's preset. One that reads something the preset hides
     fails at startup. Under `MappedOnly`, a map member through an optional navigation is nullable, and into a
     non-nullable DTO property it fails at startup.
4. Behavior changes to watch for in tests:
   - **`Round` is C#'s `Math.Round` in memory: half to even** (decision 138, reversing the 0.16 behavior). This is
     how R21 was settled: the grammar no longer copies the databases' rounding. A `Round` that reads no column
     (`Round(2.5)`, a rounded `let` value, `Round(2.5) == 3`) is computed in .NET by EF, so it's **2**. On a column it's
     SQL Server's `ROUND`, half away from zero (**3**), as plain EF does. Your test pinning R21 expected 3 for the
     column-free case: it now gives 2 by design. If Lens's users expect Excel's rounding (away from zero) everywhere,
     register your own `Round`; say whether you think the libraries should do more here.
   - **Row sets and blends run in memory**, so a `Round` there is now half to even too: a midpoint in an uploaded
     sheet or a blended column rounds to even, where 0.16 rounded it away from zero.
   - **An in-memory source** passed to the shaper is read under your `SelectorPolicy` with no preset (decision 135).
   - `CountDistinct`, casts and division by zero are unchanged (decisions 139–143 kept them, now documented).

## 2. Regression check

Re-run the tests and the report scenarios. Expect the same rows, except `Round` at a midpoint in memory (row sets,
blends, column-free values) as above. Anything else is a finding.

## 3. Report back

Under "Against `0.17.0-preview`" in `docs/FINDINGS.md`: what you had to change (and whether the guide told you), the
test totals, regressions, and new findings numbered from R23. Also say whether these answer what you asked:
- stores in the upgrade guide, and the "Chain `MappedOnly`, or a store each?" table in
  `docs/query-shaper/reference/providers.md`;
- `IQueryShaper.Policy` with stores (its XML docs and `configuration.md` now point to the description's `Functions`);
- the cursor and `order[0]` rows in the guide's Behavior table;
- the caps line in the report-builder guide's row set section.

And note anything you'd still want different at 1.0.
