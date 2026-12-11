# Shapely Lens: move to `0.16.0-preview`, the last preview before 1.0

This release carries every change planned for 1.0 (the libraries' prerelease sprint), so it breaks more than any
earlier preview. Treat the move as a dress rehearsal for 1.0: what's awkward now can still change. Published on
nuget.org 2026-12-11:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.12.0-preview` |
| Steverzag.QueryShaper | `0.16.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.16.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.16.0-preview` (new) |

Still `net10.0`, EF Core `10.0.15`. The full old → new list is `docs/upgrading-to-1.0.md` in the library repo; the
changelogs (`src/*/CHANGELOG.md`, `[0.12.0-preview]` / `[0.16.0-preview]`) have the detail. The docs moved:
`docs/query-shaper/` and `docs/property-selectors/` replace the two single pages. For the store setup, read
`docs/query-shaper/guides/report-builder.md#several-databases` and `reference/providers.md`.

## 1. Upgrade

1. Bump the three packages and add `Steverzag.QueryShaper.EntityFrameworkCore.SqlServer` in
   `Directory.Packages.props`.
2. Fix the build. From a read of Lens's code, expect these (the guide has the rest):
   - **Stores replace the global filter for two databases.** The `Configure<IServiceScopeFactory>` block in
     `QueryShaperSetup` (`ProviderMemberFilters.For(sales).MappedOnly(…).MappedOnly(…)`, `UnsortableTypes`,
     `UnsupportedConditions`, `NavigationsOf`) goes. Group the sources in `ReportSources` by database instead:
     `b.Store("Sales", SqlServerPresets.Default.MappedOnly<SalesDbContext>(), s => s.AddSource(…)…)` and
     `.Store("Events", SqlServerPresets.Default.MappedOnly<EventsDbContext>(), s => s.AddSource("WebEvents", …))`.
     Each store's preset checks the requests on its sources, narrowed by its own model (R1, decision 099.6). Keep
     `OrderNulls` where it is.
   - **Crossing stores is a 400 by design.** Joins, relations and unions read one store; a blend may mix stores.
     That's the R11 rule, now stated by the store rather than detected from the provider.
   - **`MemberFilter` is `SelectorPolicy`** (`RoleFilters`); `AddScopedQueryShaper`'s factory returns one.
   - **The EF interceptors are gone.** Remove `UseAccentInsensitiveSearch()` and `UseDateDifferenceTranslation()`
     from both `AddDbContext` calls: the preset does both (accents through a `_CS_AI` collation).
   - **Blends are off by default.** Set `o.MaxBlendSides` (4 was the old default), and check the new row caps
     (10,000 a side, 20,000 joined) against `UploadOptions`; the upload form reads them from `shaper.Limits`.
   - `MaxAggregates` is `MaxColumns`; `TableCursorPage` / `TableCursorQuery` are `CursorTablePage` /
     `CursorTableQuery`.
3. Behavior changes the UI or saved reports may notice:
   - `TableOrder.Column` is `int?`, and an order can name a `field` instead of a column index (decision 100): a
     report can now order by a value it doesn't show. Update the TS request type.
   - `TablePage` gains `hasPreviousPage` / `hasNextPage`.
   - A `decimal` filter value is written into the SQL, exact. It was a `decimal(18,2)` parameter, rounded, so
     `Amount < 10.504` ran as `< 10.50`. A report filtering with more decimals than the column may now count
     differently, and correctly.
   - `Round` rounds a half away from zero everywhere. A division is nullable and dividing by zero gives `null`.
   - `decimal` with `double` is a 400 asking for `|ToDouble()`; a literal (`Price * 1.1`) needs no cast.
   - 400 details carry only the libraries' messages, never a .NET exception's text. Check how the builder shows them.
   - The `IsoWeek` in-memory function needs no change; an app function can now shadow a built-in by name.

## 2. Regression check

1. Re-run the 22 saved reports. Expect identical counts and checksums, except the two expected kinds above (decimal
   filters with extra digits, midpoint rounding). Report each difference with its cause.
2. Re-run the tests and `.http` files and report the totals.

R19 (`ToDateOnly()` on a `DateTimeOffset`) is still open: nothing in this release changes it.

## 3. Report back

As before, under "Against `0.16.0-preview`" in `docs/FINDINGS.md`: what you had to change (and whether the guide
told you), the report, test and `.http` results, regressions, and new findings numbered from R21. Because this is
the last preview, also note anything in the new API or docs you'd want different at 1.0, especially stores and the
preset from a client's point of view.
