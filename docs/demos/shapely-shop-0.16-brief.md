# Shapely Shop: move to `0.16.0-preview`, the last preview before 1.0

This release carries every change planned for 1.0 (the libraries' prerelease sprint), so it breaks more than any
earlier preview. Treat the move as a dress rehearsal for 1.0: what's awkward now can still change. Published on
nuget.org 2026-12-11:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.12.0-preview` |
| Steverzag.QueryShaper | `0.16.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.16.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.16.0-preview` (new) |

Still `net10.0`, EF Core `10.0.15`. The full old → new list is `docs/upgrading-to-1.0.md` in the library repo; the
changelogs (`src/*/CHANGELOG.md`, `[0.12.0-preview]` / `[0.16.0-preview]`) have the detail. The docs moved:
`docs/query-shaper/` and `docs/property-selectors/` replace the two single pages.

## 1. Upgrade

1. Bump the three packages and add `Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql` in
   `Directory.Packages.props`; reference it from the Api project.
2. Fix the build. From a read of the shop's code, expect these (the guide has the rest):
   - **The provider setup becomes one preset.** In `QueryShaperRegistration`, drop the `UnsortableTypes` /
     `UnsupportedConditions` lines and the whole `Configure<IServiceProvider>` block, and set
     `o.QueryPreset = PostgreSqlPresets.Default.MappedOnly<AppDbContext>();` (it reads the model from DI at startup).
   - **`MemberFilter` is `SelectorPolicy`**, and `.Apply(rules)` is `.WithRules(rules)` (`ShopMemberFilters`). Your
     per-caller rules stay on `o.SelectorPolicy` / the scoped factory; the provider's go on the preset.
   - **The EF interceptors are gone.** Remove `UseDoubleRoundingAsDecimal()` and `UseAccentInsensitiveSearch()` from
     `ShopDatabaseOptions`: the preset does both. Accent folding still uses `unaccent()`, so keep the extension.
   - **`PaginatedList<T>` is no longer a list**: read `page.Items` (`QueryPage.cs`'s `[.. page]`). It now serializes
     whole (`items`, `pageIndex`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage`, `hasNextPage`), so
     `QueryPage<T>` may be able to go. Your choice; say which.
   - The forms the shop calls with a source name or its own `IQueryable` (`DescribeSource(name, …)`,
     `Complete(type, …)`, `Validate<T>(source, …)`) stay sync. Only the `TableDataSource` forms became async-only.
3. Behavior changes to watch for in tests and saved views:
   - `Round` rounds a half away from zero everywhere (in memory it was banker's rounding).
   - A division gives a nullable result, and dividing by zero gives `null` instead of throwing.
   - `decimal` combined with `double` is a 400 asking for `|ToDouble()`; a literal (`Price * 1.1`) needs no cast.
   - 400 details carry only the libraries' own messages, never a .NET exception's text.
   - A value behind an optional navigation reads as nullable once `MappedOnly` knows the model.

## 2. Regression check

Re-run the tests and `.http` files, and the saved views. Expect the same rows; a difference in a rounded value at
a midpoint is expected, anything else is a finding.

## 3. Report back

As before, under "Against `0.16.0-preview`" in `docs/FINDINGS.md`: what you had to change (and whether the guide
told you), the test and `.http` totals, regressions, and new findings numbered from N22. Because this is the last
preview, also note anything in the new API or docs you'd want different at 1.0.
