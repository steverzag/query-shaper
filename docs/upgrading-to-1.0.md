# Upgrading to 1.0

This guide takes an app from a preview of Steverzag.PropertySelectors, Steverzag.QueryShaper and
Steverzag.QueryShaper.EntityFrameworkCore to 1.0: the old → new names and the changes in behavior, grouped by area. Coming from
QueryShaper `0.15.0-preview` or PropertySelectors `0.11.0-preview`, or later, it's all you need. Before that, start with
[From an older preview](#from-an-older-preview). Each package's `CHANGELOG.md` has the release-by-release record.

> The docs moved too: `docs/property-selectors.md` and `docs/query-shaper.md` are now the folders
> [`docs/property-selectors/`](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/README.md) and [`docs/query-shaper/`](query-shaper/README.md).

## Step by step

In this order. Each step points to its section below, which lists the details.

1. Update every Steverzag package to its first stable release: `1.0.0` for PropertySelectors and QueryShaper, `10.0.0` for
   the EF packages, whose major follows EF Core's. Targets and versions are in [Requirements](#requirements).
2. Add your database's provider package (`Steverzag.QueryShaper.EntityFrameworkCore.SqlServer`, `.Sqlite` or
   `.PostgreSql`), and set its preset: `o.QueryPreset = SqlServerPresets.Default.MappedOnly<AppDb>()`. If
   requests name their sources, put the sources in a store with that preset ([Stores](#stores)).
3. Remove the EF interceptors (`options.UseDecimalMathAsDouble()` and the other `Use…` calls) and the old provider
   lists (`ProviderMemberFilters`, `ProviderUnsortableTypes`…): the preset replaces them ([Setup](#setup)).
4. If the app called methods marked obsolete, or is on an older preview, apply [From an older preview](#from-an-older-preview): old
   method names, namespaces, and saved requests in the old grammar.
5. Rename `MemberFilter` to `SelectorPolicy`, and the other renamed types and members the compiler reports
   ([Setup](#setup), [Requests](#requests), [Results](#results)).
6. If clients blend data sources, set `o.MaxBlendSides`: blends are off by default ([Setup](#setup)).
7. Read a page's rows from `page.Items`: `Page<T>` (was `PaginatedList<T>`) is no longer a list
   ([Results](#results)).
8. Build, and fix what the compiler still reports; startup may now refuse a map or default order the preset can't run
   ([Behavior](#behavior)).
9. Run your tests, and check each failure against [Behavior](#behavior): rounding, division, nullable types and
   other changes with no rename.

## Requirements

| Package | Version | Target | Depends on, at least |
|---|---|---|---|
| `Steverzag.PropertySelectors` | 1.0.0 | .NET 10 | nothing |
| `Steverzag.QueryShaper` | 1.0.0 | .NET 10 | `Steverzag.PropertySelectors` 1.x; `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Options` 10.0.15 |
| `Steverzag.QueryShaper.EntityFrameworkCore` | 10.0.0 | .NET 10 | `Steverzag.QueryShaper` 1.x; `Microsoft.EntityFrameworkCore` 10.0.15 |
| `….Sqlite` | 10.0.0 | .NET 10 | `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 |
| `….SqlServer` | 10.0.0 | .NET 10 | `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 |
| `….PostgreSql` | 10.0.0 | .NET 10 | `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 |

NuGet raises a lower version of these in your app to the floor; an app pinned below it fails to restore: NU1605, or NU1109 when
the version comes from central package management with transitive pinning.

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
| `SelectorPolicy.All.Only((type, _) => type.Namespace == "MyApp.Model")` with joins | Add `\|\| type.Namespace == typeof(JoinRow<,>).Namespace` | A joined table's row (`JoinRow`, `LeftJoinRow`) follows your rules like any other type. A policy built with `Hide<T>`, `Only<T>` or `MappedOnly` needs no change. |

## Stores

Every named source is in a store: one database, its sources, the relations between them and its preset (decision 144).
An app whose endpoints always pass their own query has nothing to change here. See
[Stores](query-shaper/guides/report-builder.md#stores).

Set the same preset on the store and on `o.QueryPreset`: the store's covers the requests that name its sources, and
`o.QueryPreset` the queries your endpoints pass to a shaper in no store.

```csharp
// before
b.AddSource("Contacts",  (CrmDb db) => db.Contacts)
 .AddSource("WebVisits", (CrmDb db) => db.WebVisits)
 .AddRelationMany("Visits", to: "WebVisits", (Contact c) => c.Id, (WebVisit v) => v.ContactId);

// 1.0
b.Store((CrmDb db) => db, SqlServerPresets.Default.MappedOnly<CrmDb>(), s => s
    .AddSource("Contacts",  db => db.Contacts)
    .AddSource("WebVisits", db => db.WebVisits, out var visits)
    .AddRelationMany("Visits", visits, (Contact c) => c.Id, v => v.ContactId));
```

| Before | 1.0 | Notes |
|---|---|---|
| `b.AddSource(name, (AppDb db) => …)` | `b.Store((AppDb db) => db, preset, s => s.AddSource(name, db => …))` | **Give the store your preset:** named sources no longer use `o.QueryPreset`. Keep `o.QueryPreset` for queries your endpoints pass to an unbound shaper. |
| `b.Store("Sales", preset, s => s.AddSource(name, (ReportContext c) => c.Sales.Leads))` | `b.Store("Sales", (ReportContext c) => c.Sales, preset, s => s.AddSource(name, db => db.Leads))` | The store reads its database from the context, and the factories get the database. The name is optional: the database type's by default. |
| `b.Store(name, null, …)` | `new QueryPreset()` | The preset is required. With none, the store used no database rules, or stopped the shaper when `o.QueryPreset` was null too (`0.17.0-preview`). |
| A source factory that reads the tenant or another database from its context | Put the value on the `DbContext`, or make the context the store's database: `Store((ReportContext c) => c, preset, …)` | Sources of two databases in such a store still can't meet in one query. |
| `b.AddRelationMany(name, to: "WebVisits", from, to)`, `AddRelationOne` | In the store, with the source's handle (`out var visits`) or a function (`db => db.WebVisits`) | An unknown target, the wrong row type or an async source no longer compiles. With a function, the related rows aren't a named source and get only the restrictions you write there. |
| A relation between sources of two stores, described and a 400 when used | Can't be declared | Read the sources side by side in a blend. |
| Sources of one database registered from several configuration classes | One `Store` call, split with extension methods on `StoreBuilder<TDb>` | A second store with the same name throws. See [Splitting a large store](query-shaper/guides/report-builder.md#splitting-a-large-store). |
| `SourceDescription.Store` is null outside a store | Never null | A store with no name of its own shows its database type's. |

A query your endpoint passes itself (`shaper.WithContext(db).TableAsync(db.Leads, request, ct)`):

| Before | 1.0 | Notes |
|---|---|---|
| Checked against `o.QueryPreset` on any shaper | Against the store's preset, when the shaper is bound to a store's database | Unbound, `o.QueryPreset` as before. |
| Relations offered on any bound shaper | When it's bound to a store's database, as before; bound to a context that holds several, after `InStore<SalesDb>()` | Without it, the relation is a 400: "Property 'Visits' was not found". |

## Requests

The forms that read what the client names in `dataSource` are async only: a request can reach a row set, a blend or
a source with an async factory, which a sync read can't serve. The forms that take the app's own `IQueryable<T>` keep
their sync versions.

| Before | 1.0 | Notes |
|---|---|---|
| `shaper.QueryTable(request, fallbackOrder)` | `await shaper.QueryTableAsync(request, fallbackOrder, ct)` | |
| `shaper.QueryCursorTable(request, uniqueKey)` | `await shaper.QueryCursorTableAsync(request, uniqueKey, ct)` | |
| `shaper.Complete(dataSource, prefix, grouped)` | `await shaper.CompleteAsync(dataSource, prefix, grouped, cancellationToken: ct)` | `Complete<T>(prefix)` and `Complete(Type, prefix)` stay sync. |
| `shaper.CompleteWithInMemory(dataSource, prefix, grouped)` | `await shaper.CompleteWithInMemoryAsync(dataSource, prefix, grouped, cancellationToken: ct)` | `CompleteWithInMemory<T>` and `(Type, …)` stay sync. |
| `shaper.DescribeSource(dataSource, from, depth)` | `await shaper.DescribeSourceAsync(dataSource, from, depth, cancellationToken: ct)` | `DescribeSource(name, …)` and `DescribeSources` stay sync. |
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
| `PaginatedList<T>` | `Page<T>` | Decision 136. Returned by `Page` / `PageAsync`, next to `CursorPage<T>` and `TablePage`. The JSON is unchanged. |
| `PaginatedList<T>` enumerated or indexed (`foreach (var x in page)`, `page[0]`, `page.Count`) | `page.Items` | `Page<T>` is no longer a list. It serializes whole: `{ items, pageIndex, pageSize, totalCount, totalPages, hasPreviousPage, hasNextPage }`, so a response wrapper written to send the counts can go. |
| `TablePage` | `TablePage` with `HasPreviousPage`, `HasNextPage` | Added, matching `Page<T>`. |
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
| `SelectorRegistry.Register(name, table, options)` for a function QueryShaper uses | `b.AddFunction(SelectorFunction.Define(name, lambda))` | Optional: the registry still works. One lambda per type, with an override per database where one is needed. See [your own functions](query-shaper/guides/configuration.md#your-own-functions). |
| `new FunctionOptions { Replace = true }`, `[SelectorToken("Round", Replace = true)]` | Leave the flag out | An app's function under a built-in's name always shadows it, for the piped types its overloads accept; the built-in keeps the rest. To take the whole name, accept every type (`Target = ArgumentConstraint.Any`, or `Any` as the first argument). |
| A built-in's name refused at startup | Allowed | Also in a `FunctionSet` (such as QueryShaper's `AddInMemoryFunction`), and for a name that differs from a built-in's only by case. Names that differ only by case are still refused among your own functions. |
| `FunctionCatalog.All`, one entry per name | One entry per registration | Where you shadow a built-in, both are listed, yours first; `FunctionDescriptor.IsBuiltIn` tells them apart. `FunctionCatalog.After(type)` lists the one that wins for that type and marks yours `ShadowsBuiltIn`. |
| Hiding a function by filtering `FunctionCatalog.After(type)` by hand | `policy.ExceptFunctions(f => …)`, then `FunctionCatalog.After(type, policy)` | The rule also rejects the function when a selector uses it, and completion leaves it out. In QueryShaper: `FunctionCatalog.After(type, shaper.Policy)`. |

## Behavior

Changes with no rename, which a test of yours may notice.

| Before | 1.0 | Notes |
|---|---|---|
| `Round(2.5)` is `3` in memory (`0.12.0-preview` to `0.16.0-preview`) | `2`: C#'s `Math.Round`, half to even | Decision 138, reversing 101. In SQL, `Round` is the database's `ROUND`, half away from zero on all three (3). Previews before 0.12 already rounded half to even in memory. For half away from zero everywhere, define a function of your own and [override it](query-shaper/guides/configuration.md#when-a-database-needs-something-else) for your database: `AwayFromZero` doesn't translate to SQL. |
| `Price * Ratio` (`decimal` with `double`) is `decimal` | A 400: write `Price\|ToDouble() * Ratio` | Grammar (decision 103). Same in `Coalesce`, `If`, `Switch`, `Greatest`, `Least`. A literal needs no cast: `Price * 1.1` is `decimal`. A `ulong` with a signed type: `Huge\|ToLong()`. |
| `Tiny + Tiny` (`byte`), `Unsigned + Quantity` | `int`, `long` | Grammar: C#'s promotion. A typed result that read the narrower type reads the promoted one. |
| An overflow on SQL Server is a 400 with any shaper | A 400 with `o.QueryPreset = SqlServerPresets.Default` | EF add-on. SQL Server's error numbers are recognized by its preset (`RecognizeDataError`); without the preset they're a 500. A date past its type's range is now a 400 too. |
| `Price / Quantity` is `decimal`; dividing by zero throws | `decimal?`; dividing by zero gives `null` | Grammar (decision 120). Read a division as nullable in typed results, or write `(Price / Quantity)\|Coalesce(0)`. Dividing by a literal other than zero (`Quantity / 2`) keeps the type. |
| A value behind an optional navigation, without nullable annotations (`Shipment.ShippedAt` as `DateTime`) | `DateTime?` with `preset.MappedOnly…` | The model says the navigation can be missing, so the value can be null, as SQL already returned. Read it as nullable in typed results. |
| A cursor on a grouped table or a table with joins is a 400 ("page it by number") | 200, paged by cursor | Decision 104. The group keys, or each joined source's key in join order, are the unique key. Unions, row sets and blends are still a 400. |
| A table order with neither `column` nor `field` is a JSON binding error at `$.order[0]` | A 400 at `order[0]`: "An order needs a 'column' (its index) or a 'field' (a selector)." | Decision 100. `TableOrder.Column` is optional: an order is a `column` or a `field`. |
| A grammar 0.3 token (`$FN_ELM_FIRST`) is a 400 that names its replacement ("Write 'First()'") | A plain parse error at the token | Decision 095. The hint ended with the other obsolete members; write the function (`First()`). |
| A 400's `Detail` could carry a .NET exception's own message (a failed conversion, a parse error) | Only messages the libraries wrote | Decision 121. The original exception is the `InnerException`, for your logs. A client that matched on .NET's text matches on the library's message, or better on `Path`. |
| A `decimal` value on SQL Server was a parameter, rounded to the column's scale (`Amount < 10.504` ran as `< 10.50`) | Written into the query, exact | `SqlServerPresets.Default` sets `InlineValuesOf(typeof(decimal))` (decision 132). Each distinct decimal value compiles its own query, within EF's cache. |
| `Previous` / `Next` in a blend side's column ran in an order nobody chose | A 400 at the column | Decision 106. Use them in the blend's own columns, which follow the request's order. |
| `{ "field": "IsGift && Total > 100", "condition": "Equals", "value": true }` built `CASE … END = @p` | The bare condition | Decision 133. Same rows; an index can serve it now. |
| A map's selectors and default orders were built with no preset (in `0.16.0-preview`; before, the interceptors rewrote them) | Built under the query's preset, like a client's: the store's you picked, otherwise `o.QueryPreset`; `IMapper` always uses `o.QueryPreset`. Checked at startup | Decisions 134 and 150. From `0.17.0-preview` to `0.18.2-preview`, a type that only one store reads used that store's preset without picking it: set `o.QueryPreset` too, or call `InStore`. A `Round` in a map runs in the SQL again. A map member or default order that reads a member or function the preset hides stops the shaper at startup, a `[NotMapped]` property under `MappedOnly` included (EF ran it in .NET): write the computation as the selector. Fallback orders and unique keys you pass are parsed under the preset too. |
| `Price\|Round(-1)` rounded to tens in SQL; digits out of range threw in .NET (a 500) | A 400: the digits must be from 0 to 28 for a `decimal`, 0 to 15 for any other number | Decision 146. Digits written as a number are checked everywhere. Computed ones (`Round(50 + 49)`, a member) are a 400 only where .NET rounds; a database applies its own rule. For tens: `(Price / 10)\|Round() * 10`. |
| An in-memory source (`list.AsQueryable()`) passed to a shaper with a preset was read under the preset | Read under your rules with no preset, like row sets and blends | Decision 135. `Round` there is PropertySelectors', C#'s `Math.Round` (half to even, decision 138), not the database's version. The preset's hidden members, functions, unsortable types and unsupported conditions no longer apply to it; put rules that must hold there in your `SelectorPolicy`. |
| Invalid options, and a map or default order the preset can't run, failed when the shaper was first resolved: the app started, and its shaper requests were 500s | The host doesn't start | Decision 145. ASP.NET Core and any generic host, with nothing to call: an eager `GetRequiredService<IQueryShaper>()` after `Build()` can go. With no host, still the first resolve. `MappedOnly<TDbContext>()` builds the EF model at host start. |
| The async readers resumed on the caller's synchronization context | `ConfigureAwait(false)` everywhere | Code after `await shaper.TableAsync(…)` in a UI app (WPF, WinForms) is back on its context as usual; only the libraries' own continuations changed. |
| No trimming annotations | `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` on the entry points | Decision 128. An app that trims or publishes AOT sees the warnings; the libraries make no AOT promise. |
| On an upload or a blend, a value .NET couldn't compute for one row was a 500 | What the databases give, or a 400 at the part | Decision 151. `Substring` past the end gives the text there is, as in SQL. A date or a number out of range, or a negative length, is a 400. So is a whole number that overflows, which wrapped around to a wrong number (decision 154). |
| On an upload or a blend, or in a value of literals only, `Sqrt(-1)`, `Log(0)` or `Exp(1000)` is `NaN` or infinity (a 500 when the app writes it) | A 400 at its part | Decision 157. A value in the data that is already `NaN` or infinite is read as it is. |
| PostgreSQL: a column or key of `.DateTime` of a `DateTimeOffset` had no `Z` when required, and was off by the session's time zone when nullable or inside `Max`; `UtcDateTime` was a `DateTimeOffset` | A UTC `DateTime`, its JSON ending in `Z` | Decision 156. With `PostgreSqlPresets.Default`. Read such a value as a `DateTime` in UTC. Right in any session time zone. |

## From an older preview

What changed before QueryShaper `0.15.0-preview` and PropertySelectors `0.11.0-preview`, and the methods that were obsolete since then and are
now removed. The changelogs have the details, under the version named here.

### Saved requests and reports

Text your app or its users stored needs rewriting, as the old forms are a 400.

| Before | 1.0 | Since |
|---|---|---|
| Functions as tokens: `Reviews\|$FN_ORDER_DESC(CreatedAt)\|$FN_ELM_FIRST\|Stars` | By name, always with `()`: `Reviews\|OrderByDescending(CreatedAt)\|First()\|Stars`. The [functions](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/functions.md) list them all | PropertySelectors 0.4 |
| `$FN_MATH_MAX`, `$FN_MATH_MIN` | `Greatest()`, `Least()`; `Max()` and `Min()` are the aggregates | PropertySelectors 0.4 |
| `Name\|$FN_STR_LENGTH` | `Name.Length` | PropertySelectors 0.4 |
| `"source"` and `"union"` at the top of a table request, and `"source"` in a union branch | Inside `"dataSource"`: `{ "dataSource": { "source": "Orders" } }`. Error paths moved with them (`dataSource.source`) | QueryShaper 0.11 |
| `order` or `page` on a blend side; a field a branch or side doesn't have | Remove it: it was ignored, and is a 400 | QueryShaper 0.12, 0.13 |
| `"aggregates"` in a grouped request | `"columns"`, in a table request | QueryShaper 0.8 |

### Methods and types

| Before | 1.0 |
|---|---|
| `shaper.ApplySearch`, `ApplyFilters`, `ApplyOrder`, `Apply` | `Search`, `Filter`, `Order`, `Query` |
| `shaper.ApplyPaged`, `ApplyCursorPaged` | `Page`, `CursorPage` |
| `shaper.ApplyPagedAsync`, `ApplyCursorPagedAsync`, `ApplyGroupedPagedAsync` | `PageAsync`, `CursorPageAsync`, `TableAsync` with a `TableRequest` |
| `shaper.ApplyGrouped`, `ApplyGroupedPaged` | `QueryTable`, `Table` |
| `shaper.Next`, `MemberFilter.Next` | `Complete` |
| `shaper.ApplyForPaging`, `ApplyForCursor`, `ResolvePage`, `ResolveGroupPage` | On `QueryShaperPipeline.For(shaper)`: `ForPaging`, `ForCursor`, `ResolvePage`, `ResolveGroupPage`. A hand-written shaper implements `IQueryShaperPipeline` |
| `GroupRequest`, `GroupOrder` | `TableRequest`, `TableOrder` |
| `GroupedQuery`, `GroupedPage`, `GroupColumn`, `GroupColumnKind` | `TableQuery`, `TablePage`, `TableColumn`, `TableColumnKind` |
| `TableRequest.Source`, `TableRequest.Union`, `UnionBranch.Source` | `DataSource`, a `TableDataSource` |
| On `IQueryable<T>`: `ApplyFilters`, `ApplyLogicsFilter`, `ApplyBaseFilter` | `Where`, `WhereSearch` |
| On `IQueryable<T>`: `ApplyOrder`, `ApplyGrouping`, `ApplyHaving`, `ApplySelect` | `OrderBy`, `GroupBy`, `Having`, `SelectValues` or `Map` |
| `FunctionDescriptor.Token` | `Name` |
| `selector.SelectorType` | `PartType`, the type of the first part only; `Type` is the whole selector's |

### Namespaces

| Before | 1.0 |
|---|---|
| `Steverzag.PropertySelectors.Extensions` | `Steverzag.PropertySelectors` |
| `Steverzag.PropertySelectors.MetaData` | `Steverzag.PropertySelectors.Metadata` |
| `ArgumentScope`, `PipedForm`, `FunctionCategory` in `Steverzag.PropertySelectors.Registration` | `Steverzag.PropertySelectors` |
| `Steverzag.QueryShaper.Aggregating`, `.Describing`, `.Exceptions`, `.Filtering`, `.Ordering`, `.Pagination` | `Steverzag.QueryShaper`, and `Steverzag.QueryShaper.Linq` for the extension methods on `IQueryable<T>` |
| `Steverzag.QueryShaper.Configuration.Filtering`, `.Mapping`, `.Ordering` | `Steverzag.QueryShaper.Configuration` |
| `AddQueryShaper` | `Microsoft.Extensions.DependencyInjection` |
| The async readers of the EF Core add-on | `Steverzag.QueryShaper`; `PaginateAsync` is in `Steverzag.QueryShaper.Linq` |

### Behavior

| Before | 1.0 | Since |
|---|---|---|
| .NET 9 and EF Core 9 | .NET 10 and EF Core 10 | QueryShaper 0.14, PropertySelectors 1.0 |
| A step on a value that can be null was typed as never null | Null propagates, as C#'s `?.` does, and the type is nullable: `Category.Parent.Id` is `int?`. A map into a non-nullable property is refused | PropertySelectors 0.3 |
| A search looked in every lookup you configured | Only in those the policy allows | QueryShaper 0.2 |
| An order on a collection or an object failed in the database | A 400 at the order | QueryShaper 0.2 |
| `IsEmpty` on a type that can't be empty was an error at `value` | An error at `condition` | QueryShaper 0.3 |
| With a join, every column's type was nullable | Only a `left` join's | QueryShaper 0.12 |
| A bad `depth` when describing was an `ArgumentOutOfRangeException` | A `QueryRequestException` at `depth`; above 5, raise `MaxDescribeDepth` | QueryShaper 0.14 |
| `TableQuery.Rows` worked with a date, time or `Guid` literal as a column | It throws: read the table with `Table`, `TableAsync` or `ForPage` | QueryShaper 0.15 |
