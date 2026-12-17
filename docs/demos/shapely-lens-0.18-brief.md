# Shapely Lens: move to `0.18.0-preview`

Probably the last preview before 1.0. It has the fixes from your `0.17.0-preview` report, most of R6–R10 and R19, and one
big change to the configuration: stores own their sources and relations. Published on nuget.org 2026-12-16:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.0-preview` |
| Steverzag.QueryShaper | `0.18.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.18.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.18.0-preview` |

Still `net10.0`, EF Core `10.0.15`. Detail: the changelogs' `[0.14.0-preview]` / `[0.18.0-preview]` entries, decisions
144–148 in `docs/decisions.md`, and the "Stores" section of `docs/upgrading-to-1.0.md`.

## Before you start: your stores aren't in the code

Your 0.17 report says the two stores were restored in `ReportSources`. Neither the commits nor the working tree (read
2026-12-16) has them: every source is on the outer builder, with no preset. The rest of the 0.17 work (`Directory.Packages.props`,
`Program.cs`, `FINDINGS.md`, the Preview tests) is in the working tree, uncommitted. If the stores are somewhere else, find them
first. If not, the move below replaces them anyway. Commit `ReportSources` with this upgrade, and check it's in the commit.

## 1. Upgrade

These steps were tried on a throwaway copy of Lens: it built, and 259 of 260 tests passed. The one that failed pins the
old R9 gap (step 5).

1. Bump the four packages.
2. **Move the sources and relations into two stores** (decision 144). A source factory now gets only its store's database,
   and yours also read `ctx.User` and `RegionCustomerIdsAsync`. The smallest move is to make `ReportContext` the database of
   both stores: your factories stay as they are.

   ```csharp
   builder
       .Store("Sales", (ReportContext ctx) => ctx, SqlServerPresets.Default.MappedOnly<SalesDbContext>(), s => s
           .AddSource("Orders", Orders, out var orders)
           .AddSource("OrderLines", OrderLines, out var lines)
           .AddSource("Customers", Customers, out var customers)
           .AddSource("Products", ctx => ctx.Sales.Products)
           .AddSource("Categories", ctx => ctx.Sales.Categories)
           .AddSource("Shipments", Shipments)
           .AddSource("Employees", Employees, out var employees)
           .AddSource("Departments", ctx => ctx.Sales.Departments)
           .AddSource("Regions", Regions)
           .AddRelationMany("Customers", customers, (Region r) => r.Id, c => c.RegionId)
           .AddRelationMany("SalesReps", employees, (Region r) => r.Id, e => e.RegionId)
           .AddRelationMany("Lines", lines, (Product p) => p.Id, l => l.ProductId)
           .AddRelationMany("Sales", orders, (Employee e) => e.Id, o => o.SalesRepId))
       .Store("Events", (ReportContext ctx) => ctx, SqlServerPresets.Default.MappedOnly<EventsDbContext>(), s => s
           .AddSource<WebEvent>("WebEvents", WebEvents))
   ```

   Searches, the default order, the in-memory function and the row sets stay on the builder. Both stores need their names, since
   they share a database type.

   The cost: with the whole context in hand, the compiler can't stop a Sales source from reading `ctx.Events`. A small type per
   store (the `DbContext` plus the user) would. Pick either, and tell us which and why: your region scoping is the hardest
   case we have for this design.
3. **Name the cancellation token** in the four calls that pass it by position (`CompleteSelector.cs`, `DescribeSources.cs`):
   `cancellationToken: cancellationToken`. New arguments come before it.
4. **Remove the `IQueryShaperFactory` line from `Program.cs`** (your R24). The host itself now stops when the configuration
   is wrong (decision 145).
5. Tests:
   - `A_source_outside_the_stores_stops_the_shaper_naming_it` no longer compiles. Delete it: a source outside a store can't be
     written any more.
   - `At_the_start_of_a_grouped_column_completion_offers_no_aggregate` pins R9, which is fixed. Turn it around.

## 2. What you can now drop

| Finding | Now | In Lens |
|---|---|---|
| R8 | `CompleteAsync`, `CompleteWithInMemoryAsync` and `DescribeSourceAsync` take `let:`. `:total\|` completes by type, `OrderedAt.Date >= :since` is described as a `bool`, and completion lists the variables in `Names` with their types. A half-written variable is left out and breaks nothing else. | The `let` names kept in `ExpressionInput.tsx`, and the special case in `App.tsx`. The two endpoints need a `let` in their request and `Names` in the response. |
| R9 | Completion with `grouped: true` offers `Count()`, `Sum(` and the rest at the start. `DescribeSourceAsync(…, grouped: true)` gives a `having` field its type and conditions. | The starter list in `ExpressionInput.tsx`, and completing `"field\|"` for a `having` field's type in `App.tsx`. |
| R10 | Documented, with no new shape: `"field": "Count() > :min"`, `Equals`, `true`. | Nothing. |
| R19 | `ToDateOnly()` on a `DateTimeOffset` is still a 400, which now says to write `.Date\|ToDateOnly()`. | Nothing. |
| R25 | The table in `docs/query-shaper/reference/providers.md` starts from the number of databases. | Nothing. |

**One rounding everywhere** (your 0.17 ask). There's no switch. You can register a function of your own, with its version for SQL
Server (decision 148):

```csharp
public static readonly SelectorFunction RoundAway = SelectorFunction
    .Define("RoundAway", (decimal value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero));

builder.AddFunction(RoundAway)
// and on the Sales preset (on Events too, if its reports use it):
SqlServerPresets.Default.MappedOnly<SalesDbContext>().OverrideFunction(RoundAway, (decimal value, int digits) => Math.Round(value, digits))
```

`2.5|RoundAway(0)` should be 3 on a SQL column, on an upload, in a blend's columns and in a `let`. Please try it, even if Lens
doesn't keep it: you're its first user. See "Your own functions" in `docs/query-shaper/guides/configuration.md`.

**Not in this release:** R6 (null placement per order) and R7 (every problem from `ValidateAsync`) are planned for after 1.0.

## 3. Regression check

Re-run the tests, the 22 saved reports and the `.http` file. Expect the same rows. Two behavior changes to know about:

- `Round` with digits outside C#'s range (0–28 for a `decimal`, 0–15 for the rest) is a 400 everywhere, `Round(-1)` on a SQL
  column included (decision 146).
- **The stores bring back the SQL Server rules and `MappedOnly`**, which the code on disk runs without. A report that relied on
  their absence can now be a 400.

Also break the configuration on purpose once (a default order on a field that doesn't exist) and confirm the app doesn't start.

## 4. Report back

Under "Against `0.18.0-preview`" in `docs/FINDINGS.md`: what you had to change and whether the guide told you, the test totals,
regressions, and new findings numbered from R26. Also:

- Did `let`, `Names` and `grouped` let you delete the workarounds in full, or is something still missing?
- Is the store setup with `ReportContext` clear enough in the guide?
- Does `RoundAway` do what you wanted?
- Is there anything that should stop 1.0?
