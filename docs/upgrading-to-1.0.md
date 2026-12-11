# Upgrading to 1.0

This guide covers every rename and removal between the previews and 1.0 of Steverzag.PropertySelectors,
Steverzag.QueryShaper and Steverzag.QueryShaper.EntityFrameworkCore. Each package's `CHANGELOG.md` has the
release-by-release record; this page collects the old → new names in one place, grouped by area.

> The docs moved too: `docs/property-selectors.md` and `docs/query-shaper.md` are now the folders
> [`docs/property-selectors/`](property-selectors/README.md) and [`docs/query-shaper/`](query-shaper/README.md).

## Setup

| Before | 1.0 | Notes |
|---|---|---|
| `MemberFilter` | `SelectorPolicy` | Same members: `All`, `Except`, `Only`, `Hide<T>`, `Only<T>`, `For<T>`, `WithMembers`, `Parse<T>`, `Complete`. Namespace unchanged (`Steverzag.PropertySelectors`). |
| `MemberFilter.Apply(rules)` | `SelectorPolicy.WithRules(rules)` | |
| `QueryShaperOptions.MaxAggregates`, `QueryLimits.MaxAggregates` | `MaxColumns` | Same default (20); it capped every table column already (decision 122.4). |
| Blends on by default (`MaxBlendSides` 4, 50,000 rows a side, 100,000 joined) | Off: set `o.MaxBlendSides = 4`; 10,000 rows a side, 20,000 joined | Decision 122. Raise `MaxBlendSideRows` and `MaxBlendRows` if your blends need the old sizes, at about 1 KB a row. |
| Any length of filter value | `MaxValueLength`, 1,000 characters | Decision 124.2. Raise it if clients filter on longer text. |
| `MemberFilter.ApplyFromAssembly(assembly)` | `SelectorPolicy.WithRulesFromAssembly(assembly)` | |
| `QueryShaperOptions.MemberFilter` | `QueryShaperOptions.SelectorPolicy` | `o.SelectorPolicy = SelectorPolicy.All.Hide<User>(u => u.PasswordHash);` |
| `IQueryShaperFactory.Create(MemberFilter memberFilter)` | `IQueryShaperFactory.Create(SelectorPolicy policy)` | |
| `AddScopedQueryShaper(sp => filter)` | `AddScopedQueryShaper(sp => policy)` | The factory returns a `SelectorPolicy`. |
| `filter.MappedOnly(model)`, `filter.MappedOnly(context)` | `o.QueryPreset = SqlitePresets.Default.MappedOnly<AppDb>()` | EF add-on. Moves to the preset and reads the model from the app's services at startup: the `IServiceScopeFactory` scope in `Configure` can go. With a model at hand: `preset.MappedOnly(model)`. The `SelectorPolicy` and `DbContext` forms are removed. |
| `o.NavigationsOf(model)`, `QueryShaperOptions.Navigations` | Part of `preset.MappedOnly…`; `QueryPreset.Navigations` | `MappedOnly` sets the preset's navigations from the same model. A hand-written rule: `preset with { Navigations = … }`. |
| `o.SelectorPolicy = ProviderMemberFilters.Sqlite` | `o.QueryPreset = SqlitePresets.Default` | Reference the provider package `Steverzag.QueryShaper.EntityFrameworkCore.Sqlite` (`.SqlServer`: `SqlServerPresets`, `.PostgreSql`: `PostgreSqlPresets`). Namespace unchanged (`Steverzag.QueryShaper.EntityFrameworkCore`). Keep your own rules on `o.SelectorPolicy`: `o.SelectorPolicy = SelectorPolicy.All.Hide<User>(u => u.PasswordHash);`. |
| `o.UnsortableTypes.UnionWith(ProviderUnsortableTypes.Sqlite)`, `o.UnsupportedConditions.UnionWith(ProviderUnsupportedConditions.Sqlite)` | Part of `o.QueryPreset = SqlitePresets.Default` | One preset holds the members, the unsortable types and the unsupported conditions. |
| `o.UnsortableTypes.Add(type)`, `o.UnsupportedConditions.Add(condition)` | `o.QueryPreset = preset with { UnsortableTypes = … }` | On top of a provider's preset: `SqlitePresets.Default with { UnsortableTypes = new HashSet<Type>(SqlitePresets.Default.UnsortableTypes) { typeof(MyType) } }`. With no provider: `new QueryPreset { UnsortableTypes = … }`. |
| `ProviderMemberFilters.For(context)`, `ProviderUnsortableTypes.For(…)`, `ProviderUnsupportedConditions.For(…)`, `ProviderNames` | A `switch` over the provider packages you reference | `o.QueryPreset = provider switch { "sqlite" => SqlitePresets.Default, "sqlserver" => SqlServerPresets.Default, … };` |
| `SelectorPolicy.Portable` (`MemberFilter.Portable`) | `o.QueryPreset = SqlitePresets.Default` (your database's preset) | The preset knows what your database runs, where `Portable` guessed for all of them. Your own rules start from `SelectorPolicy.All`. Without QueryShaper, parse under the preset's `Policy`. |
| `options.UseDecimalMathAsDouble()`, `UseDoubleRoundingAsDecimal()`, `UseDateDifferenceTranslation()` | Remove them; set `o.QueryPreset` | EF add-on. The preset gives each built-in its database's version when the shaper parses a field. A selector you parse yourself gets them through `preset.Policy.Parse<T>(text)`. |
| `options.UseAccentInsensitiveSearch()` | Remove it; set `o.QueryPreset` | The preset's `FoldAccents` folds accents (SQL Server: a `_CS_AI` collation; PostgreSQL: `unaccent()`). On SQLite, a shaper whose search uses `ignoreAccents: true` no longer starts: keep the flag off there, or fold in a column you store. |
| `Round(2.5)` is `2` | `Round(2.5)` is `3` | Grammar: `Round` rounds a half away from zero, in memory and on every preset. For banker's rounding, register your own function under the name `Round`. |
| `Price * Ratio` (`decimal` with `double`) is `decimal` | A 400: write `Price\|ToDouble() * Ratio` | Grammar (decision 103). Same in `Coalesce`, `If`, `Switch`, `Greatest`, `Least`. A literal needs no cast: `Price * 1.1` is `decimal`. A `ulong` with a signed type: `Huge\|ToLong()`. |
| `Tiny + Tiny` (`byte`), `Unsigned + Quantity` | `int`, `long` | Grammar: C#'s promotion. A typed result that read the narrower type reads the promoted one. |
| An overflow on SQL Server is a 400 with any shaper | A 400 with `o.QueryPreset = SqlServerPresets.Default` | EF add-on. SQL Server's error numbers are recognized by its preset (`RecognizeDataError`); without the preset they're a 500. A date past its type's range is now a 400 too. |
| `Price / Quantity` is `decimal`; dividing by zero throws | `decimal?`; dividing by zero gives `null` | Grammar (decision 120). Read a division as nullable in typed results, or write `(Price / Quantity)\|Coalesce(0)`. Dividing by a literal other than zero (`Quantity / 2`) keeps the type. |
| `SelectorPolicy.All.Only((type, _) => type.Namespace == "MyApp.Model")` with joins | Add `\|\| type.Namespace == typeof(JoinRow<,>).Namespace` | A joined table's row (`JoinRow`, `LeftJoinRow`) follows your rules like any other type. A policy built with `Hide<T>`, `Only<T>` or `MappedOnly` needs no change. |
| A value behind an optional navigation, without nullable annotations (`Shipment.ShippedAt` as `DateTime`) | `DateTime?` with `preset.MappedOnly…` | The model says the navigation can be missing, so the value can be null, as SQL already returned. Read it as nullable in typed results. |

## Requests

The forms that read what the client names in `dataSource` are async only: a request can reach a row set, a blend or
a source with an async factory, which a sync read can't serve. The forms that take the app's own `IQueryable<T>` keep
their sync versions.

| Before | 1.0 | Notes |
|---|---|---|
| `shaper.QueryTable(request, fallbackOrder)` | `await shaper.QueryTableAsync(request, fallbackOrder, ct)` | |
| `shaper.QueryCursorTable(request, uniqueKey)` | `await shaper.QueryCursorTableAsync(request, uniqueKey, ct)` | |
| `shaper.Complete(dataSource, prefix, grouped)` | `await shaper.CompleteAsync(dataSource, prefix, grouped, ct)` | `Complete<T>(prefix)` and `Complete(Type, prefix)` stay sync. |
| `shaper.CompleteWithInMemory(dataSource, prefix, grouped)` | `await shaper.CompleteWithInMemoryAsync(dataSource, prefix, grouped, ct)` | `CompleteWithInMemory<T>` and `(Type, …)` stay sync. |
| `shaper.DescribeSource(dataSource, from, depth)` | `await shaper.DescribeSourceAsync(dataSource, from, depth, ct)` | `DescribeSource(name, …)` and `DescribeSources` stay sync. |
| `shaper.Table(request)` | `await shaper.TableAsync(request, ct)` (EF add-on) | `Table<T>(source, request)` stays. Without the EF add-on: `QueryTableAsync` then `ForPage`. |
| `shaper.CursorTable(request)` | `await shaper.CursorTableAsync(request, ct)` (EF add-on) | `CursorTable<T>(source, request)` stays. |
| `shaper.Validate(request)` | `await shaper.ValidateAsync(request, ct)` | `Validate<T>(source, request)` stays. |
| `new TableOrder { Column = 2 }`, `order.Column` as `int` | `TableOrder.Column` is `int?`; `Field` beside it | Decision 100: an order is a `column` or a `field`. Read `order.Column.Value`, or `order.Field` for a field order. An order with neither is a 400 at `order[i]`, no longer a `JsonException`. |
| `query.OrderBy(PropertySelector selector, direction)` (`Steverzag.QueryShaper.Linq`) | `query.OrderBy(PropertySelector<T> selector, direction)` | A string still converts: `query.OrderBy("Customer.Name", OrderDirection.Ascending)`. An already-parsed non-generic selector: `selector.ToGeneric<T>()`. |
| `ConditionNode.Field` as a `PropertySelector` | `ConditionNode.Field` as a `string` | `Field = "Price"` compiles as before. Code that read the parsed selector (`node.Field.Type`, `node.Field.ChildSelector`) parses the text itself: `policy.Parse<T>(node.Field)`. A condition bound from JSON keeps its text whether or not it's a valid selector; the shaper reports an invalid one at the condition's `field`, as before. |

A hand-written `IQueryShaper` that implemented a removed sync member implements its async form instead: the async
members' default bodies no longer call the sync ones, they throw `NotSupportedException`.

## Results

| Before | 1.0 | Notes |
|---|---|---|
| `PaginatedList<T>` enumerated or indexed (`foreach (var x in page)`, `page[0]`, `page.Count`) | `page.Items` | `PaginatedList<T>` is no longer a list. It serializes whole: `{ items, pageIndex, pageSize, totalCount, totalPages, hasPreviousPage, hasNextPage }`, so a response wrapper written to send the counts can go. |
| `TablePage` | `TablePage` with `HasPreviousPage`, `HasNextPage` | Added, matching `PaginatedList<T>`. |
| `PaginatedList<T>.Create(query, pageIndex, pageSize)` | `query.Paginate(pageIndex, pageSize)` (`Steverzag.QueryShaper.Linq`) | Same reads. A result type no longer reads queries. |
| `TableCursorPage` | `CursorTablePage` | Returned by `CursorTable` / `CursorTableAsync`. |
| `TableCursorQuery` | `CursorTableQuery` | Returned by `QueryCursorTable` / `QueryCursorTableAsync`. |

## UI metadata

| Before | 1.0 | Notes |
|---|---|---|
| `PropertiesExplorer<T>` | `MemberExplorer<T>` | Namespace unchanged (`Steverzag.PropertySelectors.Metadata`). |
| `explorer.ExplorePropertiesTree(maxDepth, filter)` | `explorer.Explore(maxDepth, policy)` | |
| `SelectorsMetaDataTree` | `MemberTree` | |
| `node.Selectors` | `node.Members` | It lists custom members too. |

## Custom functions

| Before | 1.0 | Notes |
|---|---|---|
| `new FunctionOptions { Replace = true }`, `[SelectorToken("Round", Replace = true)]` | Leave the flag out | An app's function under a built-in's name always shadows it, for the piped types its overloads accept; the built-in keeps the rest. To take the whole name, accept every type (`Target = ArgumentConstraint.Any`, or `Any` as the first argument). |
| A built-in's name refused at startup | Allowed | Also in a `FunctionSet` (such as QueryShaper's `AddInMemoryFunction`), and for a name that differs from a built-in's only by case. Names that differ only by case are still refused among your own functions. |
| `FunctionCatalog.All`, one entry per name | One entry per registration | Where you shadow a built-in, both are listed, yours first; `FunctionDescriptor.IsBuiltIn` tells them apart. `FunctionCatalog.After(type)` lists the one that wins for that type and marks yours `ShadowsBuiltIn`. |
| Hiding a function by filtering `FunctionCatalog.After(type)` by hand | `policy.ExceptFunctions(f => …)`, then `FunctionCatalog.After(type, policy)` | The rule also rejects the function when a selector uses it, and completion leaves it out. In QueryShaper: `FunctionCatalog.After(type, shaper.Policy)`. |

## Behavior

Changes with no rename, which a test of yours may notice.

| Before | 1.0 | Notes |
|---|---|---|
| A 400's `Detail` could carry a .NET exception's own message (a failed conversion, a parse error) | Only messages the libraries wrote | Decision 121. The original exception is the `InnerException`, for your logs. A client that matched on .NET's text matches on the library's message, or better on `Path`. |
| A `decimal` value on SQL Server was a parameter, rounded to the column's scale (`Amount < 10.504` ran as `< 10.50`) | Written into the query, exact | `SqlServerPresets.Default` sets `InlineValuesOf(typeof(decimal))` (decision 132). Each distinct decimal value compiles its own query, within EF's cache. |
| `Previous` / `Next` in a blend side's column ran in an order nobody chose | A 400 at the column | Decision 106. Use them in the blend's own columns, which follow the request's order. |
| `{ "field": "IsGift && Total > 100", "condition": "Equals", "value": true }` built `CASE … END = @p` | The bare condition | Decision 133. Same rows; an index can serve it now. |
| The async readers resumed on the caller's synchronization context | `ConfigureAwait(false)` everywhere | Code after `await shaper.TableAsync(…)` in a UI app (WPF, WinForms) is back on its context as usual; only the libraries' own continuations changed. |
| No trimming annotations | `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` on the entry points | Decision 128. An app that trims or publishes AOT sees the warnings; the libraries make no AOT promise. |
