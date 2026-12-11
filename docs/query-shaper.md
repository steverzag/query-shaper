# QueryShaper (`Steverzag.QueryShaper`)

**Purpose:** turn a *data request*, meaning filters, ordering, paging, grouping/aggregates and output
mapping, into one composed `IQueryable<T>` that the database executes.

**Use it when** endpoints serve grids, lists, searches or reports whose shape is chosen by the
client. It replaces hand-written `if (request.SortBy == "name") …` plumbing.

**Non-goals:**
- An ORM, or a replacement for repositories.
- Writes or commands. QueryShaper only reads.
- Defining the selector language. That belongs to [PropertySelectors](property-selectors.md).

## Two layers: client requests and trusted code

QueryShaper has two public layers (decision 041.6):

- **`IQueryShaper`** is for **client requests**. It validates its input, reports where a request is wrong, and
  applies the options and the guard rails (see [Security](#security)). Register it with `AddQueryShaper` and inject it.
- **The extension methods** (`Where`, `WhereSearch`, `OrderBy`, `GroupBy`, `Having`, `SelectValues`, `Paginate`, `CursorPaginate`) are
  for **trusted input built in code**. They need no dependency injection, and they have no options and no guard
  rails. **Don't pass client input to them directly**: that bypasses what `IQueryShaper` checks.

`IQueryShaper` is a thin layer over the extensions, so both build the same queries.

Two request features have no trusted form, on purpose (decision 105): `let`, since trusted code has C# variables and
`let` exists because a client can't send them; and `Previous` / `Next`, since comparing a row you read with the one
before it is a few lines of C#.

### Namespaces

The namespaces follow the two layers (decision 082):

| Namespace | What's in it | Who imports it |
|---|---|---|
| `Steverzag.QueryShaper` | `IQueryShaper`, the requests, the filter tree, orders, pages (`PaginatedList`, `CursorPage`, `TablePage`), `Validate`, descriptions, exceptions, `QueryShaperOptions`; with the EF add-on, also `PageAsync`, `CursorPageAsync` and `TableAsync` | endpoints: usually the only `using` they need |
| `Steverzag.QueryShaper.Configuration` | `QueryShaperConfiguration` and its builder, `Mapper` / `IMapper`, search configuration | the configuration class |
| `Steverzag.QueryShaper.Linq` | the trusted extension methods above, `PaginateAsync` and `CursorPaginateAsync` from the EF add-on, and `GroupByKeys`, `SelectResult`, `SelectValue` | trusted code only |
| `Microsoft.Extensions.DependencyInjection` | `AddQueryShaper` | nothing extra, as with other libraries |
| `Microsoft.EntityFrameworkCore` | the EF add-on's `UseDoubleRoundingAsDecimal`, `UseDecimalMathAsDouble`, `UseDateDifferenceTranslation`, `UseAccentInsensitiveSearch` | nothing extra, next to `UseSqlServer` |
| `Steverzag.QueryShaper.EntityFrameworkCore` | the EF add-on's member filters (`MappedOnly`, `ProviderUnsortableTypes`, …) | the configuration class |

The trusted layer stays out of the root namespace on purpose: an endpoint that imports only `Steverzag.QueryShaper` isn't
offered a method that skips the guard rails.

## Client requests

A `QueryRequest` binds from JSON with `[FromBody]`, with no setup: the converters are attached to the types.

```json
{
  "search": "phone",
  "filters": [
    { "field": "Price", "condition": "GreaterThan", "value": 10 },
    { "connector": "Or", "filters": [
        { "field": "CreatedAt", "condition": "GreaterThanOrEqual", "value": "2026-11-01" },
        { "field": "Tags", "condition": "ContainsAny", "value": ["new", "sale"] } ] }
  ],
  "order": [ { "field": "CreatedAt", "direction": "Descending" } ],
  "page": { "index": 2, "size": 20 }
}
```

```csharp
services.AddQueryShaper<AppQueryShaperConfig>(o => o.MaxPageSize = 50);

app.MapPost("/products/query", async (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
{
    var page = await shaper.PageAsync<Product, ProductDto>(db.Products, request, ct);
    return new { items = page, page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages };
});
```

The page is wrapped because a `PaginatedList` serializes as a plain array, without its counts (see
[Pagination](#pagination)). It's in a stable order even when the request has none: `PageAsync` breaks ties
with `Product`'s primary key (see [Default order](#default-order)). [`samples/QueryShaperSample`](../samples/QueryShaperSample)
runs this endpoint end to end.

**The JSON.**
- A node with `filters` is a group; otherwise it's a condition, which needs `field` and `condition`. A node with
  both, or neither, is rejected. No `"type"` field is needed.
- `connector` defaults to `And`, and `direction` to `Ascending`. Every part of the request is optional; `{}` is a
  valid request.
- `condition`, `connector` and `direction` are names (case-insensitive). Numbers are rejected, so the wire format
  never depends on the order of the enum members. (A filter **value** on an enum property still accepts its
  number.)
- `value` is a string, a number, a boolean, `null`, or a list of those. A string is converted to the property's
  type when the filter is built (see [Filter values](#filter-values)).
- `search` uses the search configured for the type (`ConfigureSearch<T>`). A client can't choose which columns
  are searched.
- `page.size` can be left out (the default is used); `page.index` defaults to 1.
- `let` names values the request's fields use as `:name`: a selector string, or `{ "selector": …, "over": "all" }`.
  See [Request variables](#request-variables-let).
- A binding error is a `JsonException`, which ASP.NET turns into a 400. Inside a filter, `Path` points at the
  top-level filter (`$.filters[1]`) and the message names the place inside it
  (`… (at 'filters[0].condition' in this filter)`). An order works the same way: `$.order[1]`, with
  `… (at 'direction' in this order)`. A custom converter can't see the path above it, so this is as
  precise as System.Text.Json allows.
- The request types bind through reflection-based System.Text.Json metadata. Don't list `QueryRequest`, `TableRequest`
  or their parts in your app's source-generated `JsonSerializerContext`: their converters are internal, so the
  generated code doesn't compile. Keep the reflection resolver in the chain, as ASP.NET does by default. This is also
  why native AOT isn't supported (decision 128).
- A `field` is checked by `IQueryShaper`, not at binding, in filters and orders alike (decision 062). Binding only
  requires a string; anything wrong with the selector itself (its syntax, an unknown function or property, a hidden
  member, the selector limits) is a `QueryRequestException` at that field, such as `filters[1].filters[0].field`. So
  a UI can outline the field in error from `Path` alone. A `JsonException` means the body's shape is wrong.

**`IQueryShaper`.** Methods named `Query…` build a checked query that hasn't run; the extensions named by what they
return (`Page`, `CursorPage`, `Table`, and the EF add-on's `…Async` forms) run it and return the result (decision 086).

| Method | Does |
|---|---|
| `Query<T>(source, request)` | search → filters → order; the query hasn't run |
| `Query<TIn, TOut>(source, request)` | the same, then the map |
| `Search`, `Filter`, `Order`, `Map` | one part on its own, with the same checks |
| `Page` / `PageAsync` (EF add-on) | `Query`, making sure the rows have an order (the EF add-on falls back to the primary key), then reads the page. A request with no page gets page 1 at the default size, so it never returns every row. Throws `InvalidOperationException` if nothing orders the rows (see [Default order](#default-order)) |
| `CursorPage` / `CursorPageAsync` (EF add-on) | search → filters → order ending in a unique key (the EF add-on adds the primary key) → the rows after `page.after`, then reads the page: a `CursorPage<T>`; see [Cursor paging](#cursor-paging) |
| `QueryTable`, `Table` / `TableAsync` (EF add-on) | a [table](#tables-custom-reports), without and with its page |

The steps those extensions use to finish a request (`ForPaging`, `ForCursor`, `ResolvePage`, `ResolveGroupPage`)
are on `IQueryShaperPipeline` in `Steverzag.QueryShaper.Extensibility`, which the registered shaper implements. An
endpoint doesn't call them; a hand-written shaper or a decorator implements them to support the extensions.

Selectors name the **source** type's properties, and the map runs last.

**Errors.** Every error in a request, whether in a selector, a value, a condition or the page, is a
`QueryRequestException`, so a server maps one type to a 400. It has:
- `Path`: where the error is, relative to what the method received. `filters[1].filters[0].field` from `Query`,
  `[1].filters[0].field` from `Filter`, `page.size` from `Page`.
- `Detail`: the message without the path. `InnerException` is the original error.

Each selector is first parsed against the source type, so a type mismatch is caught before anything is built, and
its position is in the whole selector. A non-blank `search` on a type with no search configured stays an
`InvalidOperationException`: that's a server bug, not a bad request.

There are three kinds of error (decision 119):
- **The request's**, found before anything runs: a `QueryRequestException` at the request's path.
- **The app's**, such as a configuration mistake: an `InvalidOperationException` or `ArgumentException`, at startup
  wherever it can be found there.
- **The data's**, found while the query runs: a number past its type (`DataError.Overflow`) or a date past its type
  (`DataError.DateOutOfRange`). The EF add-on's readers turn one into a `QueryRequestException` at path `""` that
  names it and lists the parts of the request that can cause it. The preset's `RecognizeDataError` recognizes its
  database's errors (SQL Server's error numbers), on top of the SQL standard's codes (SQLSTATE `22003`, `22008`) and
  .NET's (`OverflowException`, date arithmetic past `DateTime.MaxValue`). A `let` value computed in memory maps the
  same way, at its path. Division by zero isn't an error: it gives `null` (decision 120).

What's left as a 500 is the server's: a lost connection, a timeout, a database without a preset.

**Messages.** A client reads only text the libraries wrote (decision 121): a .NET exception's own message never
reaches `Detail`, which then says what the value couldn't be used for ("This value can't be used with 'Price'."),
and the original stays in `InnerException` for logs. Every message follows one style: one or two sentences, what's
wrong and then what to do, names and values in single quotes, paths as the request writes them
(`filters[0].value`).

**Options** (`QueryShaperOptions`, set through `AddQueryShaper(o => …)` or the standard options pattern):

| Option | Default |
|---|---|
| `DefaultPageSize` | 10 |
| `MaxPageSize` | 100. A larger size is rejected, not clamped. |
| `MaxGroupPageSize` | Not set: a table with `groupBy` uses `MaxPageSize`. Set it to let reports ask for more groups per page than grids ask for rows, such as `500` for a 12 months × 24 categories report, without raising the grids' cap. |
| `DefaultGroupPageSize` | Not set: a table with `groupBy` uses `DefaultPageSize`, or `MaxGroupPageSize` if that's smaller. Can't be more than the grouped maximum (checked at startup). |
| `MaxFilters` | 50. Every node of `filters` counts, groups included, so the cap also bounds how deep groups nest. One more is a `QueryRequestException` at `filters`: "A request can have at most 50 filters, groups included." The count is checked before any selector is parsed, and stops at the first node over the cap. |
| `MaxListValues` | 100. The most values in one `In`, `NotIn`, `ContainsAny` or `ContainsAll` list; each list is counted on its own. One more is a `QueryRequestException` at that condition's value (`filters[1].filters[0].value`): "A list can have at most 100 values, not 101." |
| `MaxOrders` | 10. One more is a `QueryRequestException` at `order`: "A request can have at most 10 orders, not 11." Checked before any field is parsed. |
| `MaxSearchLength` | 200 characters. A longer `search`, whitespace included, is a `QueryRequestException` at `search`: "The search can be at most 200 characters long, not 201." |
| `MaxValueLength` | 1,000 characters. A longer text in a filter's `value`, each text of a list on its own, is a `QueryRequestException` at that `value`: "A value can be at most 1000 characters long, not 1001." |
| `MaxGroupKeys` | 5, and at most 21 (`GroupByKeys.MaxKeys`). The most `groupBy` keys in a [table](#tables-custom-reports). |
| `MaxColumns` | 20. The most `columns` in a [table](#tables-custom-reports), with or without `groupBy`. One more is a `QueryRequestException` at `columns`. |
| `MaxVariables` | 10. The most variables in a request's `let` (see [Request variables](#request-variables-let)). One more is a `QueryRequestException` at `let`: "A request can have at most 10 variables, not 11." |
| `MemberFilter` | `MemberFilter.All`. Every `field` in `filters` and `order` is parsed through it, so a selector that reaches a hidden member is a `QueryRequestException` at that field's path. Use `MemberFilter.Portable` to accept only date and time members that translate on SQLite, SQL Server and PostgreSQL, or the EF add-on's preset for your provider (below), and `Hide<T>`, `For<T>` or per-entity `MemberRules<T>` classes to hide your own members (see PropertySelectors → "Member filters"). A search configured from lookups skips the lookups it hides; a search written as an expression and the mapper are server configuration and aren't filtered (see [Security](#security)). For a filter per role or tenant, see [A member filter per request](#a-member-filter-per-request). |
| `UnsortableTypes` | Empty. An `order` field whose built type (nullable unwrapped) is in the set is a `QueryRequestException` at `order[i].field`: "'Price' can't be ordered: the database can't sort decimal values." Without it, the database throws when the query runs, which a server reports as a 500. Fill it from the EF add-on: `o.UnsortableTypes.UnionWith(ProviderUnsortableTypes.Sqlite)`. Filters on those types aren't affected. Whatever the set, an order on a collection (`Tags`, `Reviews.Stars`) or an object (`Category`) is rejected the same way, with a hint: "'Tags' can't be ordered: it's a collection of string values. Order by one value per row, such as 'Tags\|Count()'." A `byte[]` counts as one value. |
| `UnsupportedConditions` | Empty. A filter (in `filters` or a table's `having`) whose field's built type (nullable unwrapped) and condition are in the set is a `QueryRequestException` at `filters[i].condition`: "'CreatedAt' can't use GreaterThan: the database can't run it on DateTimeOffset values." Without it, the database throws when the query runs (a 500) or returns the wrong rows. Fill it from the EF add-on: `o.UnsupportedConditions.UnionWith(ProviderUnsupportedConditions.Sqlite)`. A collection's element conditions (`ContainsAny`, …) aren't checked. |
| `OrderNulls` | `null`: the database decides, and providers differ. `NullsPosition.First` or `.Last` puts null values there in every order the shaper builds, whatever the direction, on every provider. See [Empty values in an order](#empty-values-in-an-order). |

Invalid options (a page size or any `Max…` cap below 1, a default above the maximum, `MaxGroupKeys` above 21, or a null `MemberFilter`, `UnsortableTypes` or `UnsupportedConditions`) fail when `IQueryShaper` is first resolved.

**Provider presets** (`ProviderMemberFilters` in `Steverzag.QueryShaper.EntityFrameworkCore`, decision 044) allow the
date and time members that filter correctly on one provider. Each preset is one date/time member deep, like `Portable`,
hides the members of `Guid` and `decimal` (`Variant`, `Version`, `Scale`), which no provider translates, and leaves your
own types alone. Combine a preset with your own rules as usual:
`ProviderMemberFilters.SqlServer.ApplyFromAssembly(…)`. `For(context)` or `For(providerName)` picks the preset from
`Database.ProviderName`, and throws `NotSupportedException` for any other provider.

**Only what the EF model maps** (`MappedOnly`, in the EF add-on, decision 055). QueryShaper's core can't see the EF
model (006), so by default every public property looks queryable: a domain-event list on an entity base class, a
computed getter, a `[NotMapped]` property. A filter on one parses, then fails in EF when the query runs, which is a
500. `filter.MappedOnly(model)` narrows any filter to what the model maps, so those are rejected up front like a
missing member (a 400), and they leave the field tree too:

```csharp
builder.Services.AddOptions<QueryShaperOptions>().Configure<IServiceScopeFactory>((o, scopes) =>
{
    using var scope = scopes.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    o.MemberFilter = ProviderMemberFilters.For(db).MappedOnly(db.Model);   // or .MappedOnly(db)
});
```

| Member | With `MappedOnly` |
|---|---|
| a mapped property, navigation, owned or complex property (`Total`, `Customer.Name`, `Customer.Address.City`, `Lines.Quantity`), with or without a setter: a getter-only navigation EF maps through its backing field (`IReadOnlyList<Order> Orders => _orders`) stays | allowed |
| a CLR property the model doesn't map (`DomainEvents`, a computed `Display => …`, `[NotMapped] Note`), also through a navigation | hidden |
| a member of a property with a value converter (`Total.Amount` when `Total` is a `Money` stored as `decimal`) | hidden; `Total` itself stays allowed |
| a member of a type the model doesn't know (`CreatedAt.Year`, `Name.Length`) | left to the filter it narrows, such as the provider preset |
| a member the server declares: a relation between named sources (`Purchases`), a `SelectorMembers` member | allowed; the fields read through it keep these rules. Hide one with `Except` |

The model is read once, when the filter is created. Per-role filters from `IQueryShaperFactory` add on top of it.

**Several `DbContext`s** (sources registered on a composite context, as for [blends](#blends) across databases):
chain one `MappedOnly` per model. Each call hides only the unmapped members of the types its own model knows and
leaves the rest to the filter it narrows, so the chain hides every model's unmapped members, and a type both models
map is narrowed by both:

```csharp
o.MemberFilter = ProviderMemberFilters.For(sales).MappedOnly(sales.Model).MappedOnly(events.Model);
```

The provider presets (`ProviderMemberFilters`, `ProviderUnsortableTypes`, `ProviderUnsupportedConditions`) are one
provider's each, and an app has one set of options, so this assumes every context uses the same provider. With mixed
providers, use the narrowest: `MemberFilter.Portable` and the union of each provider's sets.

A complex property itself (`Customer.Contact`, configured with `ComplexProperty`) stays allowed, since its members are
reached through it, and `IsEmpty` / `IsNotEmpty` on it run: EF Core 10 translates comparing a complex property to
`null`, and an optional one (`Contact?`) matches exactly the rows without it.

The member filter presets per provider (`MemberFilter.Portable` doesn't depend on EF and stays as measured on EF Core
9, so it leaves out `DateOnly.DayNumber`, which all three allow since EF Core 10):

| Type | `Sqlite` | `SqlServer` | `PostgreSql` |
|---|---|---|---|
| `DateTime` | Year, Month, Day, Hour, Minute, Second, Millisecond, Date, DayOfWeek, DayOfYear | Year, Month, Day, Hour, Minute, Second, Millisecond, Microsecond, Nanosecond, Date, DayOfYear, TimeOfDay | Year, Month, Day, Hour, Minute, Date, DayOfWeek, DayOfYear, TimeOfDay |
| `DateTimeOffset` | none | Year, Month, Day, Hour, Minute, Second, Millisecond, Microsecond, Nanosecond, Date, DayOfYear, TimeOfDay | Year, Month, Day, Hour, Minute, Date, DayOfWeek, DayOfYear, TimeOfDay, DateTime, UtcDateTime |
| `DateOnly` | Year, Month, Day, DayOfWeek, DayOfYear, DayNumber | Year, Month, Day, DayOfYear, DayNumber | Year, Month, Day, DayOfWeek, DayOfYear, DayNumber |
| `TimeOnly` | none | Hour, Minute, Second, Millisecond, Microsecond, Nanosecond | Hour, Minute |
| `TimeSpan` | none | Hours, Minutes, Seconds, Milliseconds, Microseconds, Nanoseconds | Days, Hours, Minutes, Milliseconds, TotalDays, TotalHours, TotalSeconds, TotalMilliseconds |

Measured on EF Core 10 with SQLite, SQL Server 2022 and PostgreSQL 17 (decision 094). The provider tests fail if an update changes
what translates, in either direction. Things to know:
- On PostgreSQL, `Second` (and `TimeSpan.Seconds`) is out because it rounds the fractional second instead of
  truncating it.
- PostgreSQL's `timestamptz` stores only UTC, so `DateTimeOffset.Hour` there is the UTC hour. On SQL Server it's the
  hour at the stored offset.
- `DateTimeOffset.LocalDateTime` is out on every provider. In memory it converts to the app machine's time zone, but
  in SQL to the database session's (PostgreSQL), so it's right only where the two happen to match.
- The SQL Server `TimeSpan` results only cover values under a day, since SQL Server stores a `TimeSpan` as `time`.
- On SQLite, a whole `DateTimeOffset` or `TimeSpan` value can only be compared with `==`: no `>`, `<` or ordering.

**Unsortable types per provider** (`ProviderUnsortableTypes`, decision 045). These are the probed types each provider can't `ORDER BY`. `For(context)` and `For(providerName)` work as for the member filters.

| `Sqlite` | `SqlServer` | `PostgreSql` |
|---|---|---|
| `ulong`, `DateTimeOffset`, `TimeSpan` (`NotSupportedException` from EF). `decimal` sorts since EF Core 10 | none | none |

The probed types: `bool`, `byte`, `short`, `int`, `long`, `ulong`, `float`, `double`, `decimal`, `char`, `string`, `Guid`, an enum, `byte[]` and the five date and time types.

Some types sort, but not in .NET's order, so the guard doesn't block them:
- SQL Server orders `Guid` by its own `uniqueidentifier` byte order.
- PostgreSQL puts nulls last in ascending order and first in descending order; .NET, SQL Server and SQLite do the
  opposite (see [Empty values in an order](#empty-values-in-an-order)).

**Unsupported conditions per provider** (`ProviderUnsupportedConditions`, decision 071). These are the filter
conditions each provider can't run correctly on a type, found by running every value condition on every probed type
through the filter builder and comparing the rows with the same filter in memory.

| `Sqlite` | `SqlServer` | `PostgreSql` |
|---|---|---|
| `DateTimeOffset`: the four comparisons (don't translate) and `Equals` / `NotEquals` (compare the stored text, so they miss the same instant stored at another offset) | none | none |

`In` / `NotIn` on a `DateTimeOffset` and `IsEmpty` / `IsNotEmpty` run correctly on SQLite and aren't in the set, nor, since EF Core 10, `In` / `NotIn` on a `ulong`.

A typical setup:
```csharp
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o =>
{
    o.MemberFilter = ProviderMemberFilters.Sqlite.ApplyFromAssembly(typeof(Program).Assembly);
    o.UnsortableTypes.UnionWith(ProviderUnsortableTypes.Sqlite);
    o.UnsupportedConditions.UnionWith(ProviderUnsupportedConditions.Sqlite);
});
```

### Request variables (`let`)

A request can name values its fields use as `:name` (decision 083), the way a spreadsheet column refers to a total
kept in one cell. A variable is a **literal** or an **aggregate over the rows**:

```json
{
  "let": {
    "min":   "50",
    "avg":   { "selector": "Average(Price)", "over": "all" },
    "total": "Sum(Quantity)"
  },
  "filters": [ { "field": "Price > :avg", "condition": "Equals", "value": true } ],
  "order":   [ { "field": "Quantity / :total", "direction": "Descending" } ]
}
```

- **A literal** (or anything else that doesn't read the rows, such as `DateTime("2026-01-01")` or `50 * 2`) is
  computed on the server and sent as a query parameter. Its type is the literal's own, as if written inline: `50` is
  `int`, `50m` `decimal`, `2.5` `double`, `"x"` `string`; operators widen as usual, so `Price > :min` compares a
  `decimal` with an `int`.
- **An aggregate** is read on the rows as a whole, like a grouped table's column: `Sum(Quantity)`, `Count()`,
  `Average(Price)`, `Max(CreatedAt)`. It must be one value; `"Quantity"` is "'Quantity' is a collection of int
  values. A variable is one value: …".
- **`over`** picks the rows: `"filtered"` (the default, "share of what I'm looking at") is computed after the search
  and the filters; `"all"` ("share of the whole") over the whole source the server passed, so its own restrictions
  (a tenant, soft deletes) still apply. Both are computed before the cursor's `after` and the page, so a total is
  the same on every page.
- **One query.** An aggregate is a subquery that doesn't depend on the row, which SQLite (`SCALAR SUBQUERY`),
  PostgreSQL (`InitPlan`) and SQL Server (one execution) compute once, not per row. A literal adds no query.
- **Filters** can use literals and `over: "all"` variables. A filtered variable depends on the filters themselves,
  so it's a `QueryRequestException` at that field: "':total' is computed over the filtered rows, so a filter can't
  use it. Give it "over": "all" to compute it over every row." Orders can use any variable.
- **Checks.** A variable's selector goes through the member filter and the selector limits, and its errors are at
  `let.<name>`. A name is a letter or `_`, then letters, digits or `_`, and case-sensitive. A field that uses an
  undefined name is "Unknown name ':x'." at that field. A variable can't use another variable yet. At most
  `MaxVariables` (10).
- **No rows:** over an empty set `Sum` and `Count` are 0, `Average`, `Min` and `Max` null (decision 014). A division
  by a zero total follows the database: SQLite gives null; SQL Server and PostgreSQL fail. With no rows there's
  nothing to divide, but `If(:total == 0, 0, Quantity / :total)` guards a total that sums to 0.
- **Cursor paging:** the cursor carries the variables' definitions, so a next page asked with different `let` is
  rejected at `page.after`, like a different order.
- **Not yet:** the server's map (`ForMember`) can't use variables, and the server
  can't supply variables of its own (the current user, a tenant); see decision 083.
- **Tables** take `let` too, in their `filters`, `columns`, `groupBy` and `having`: see [Tables](#tables-custom-reports).

### Tables (custom reports)

A report built in a UI, where the user picks the columns, takes a `TableRequest` (decision 083). It binds from JSON
like a `QueryRequest`, and returns a table: the columns once, then one array of values per row. With `groupBy` it
gives one row per group ("revenue per vendor, top 10"); without it, one row per source row ("each order line with its
share of the total"). A report builder that toggles "group by" keeps one request type and one renderer. For a report
whose columns the server fixes, use a DTO and `Page<TIn, TOut>` instead.

```json
{
  "let":     { "total": "Sum(Quantity)" },
  "filters": [{ "field": "Order.Status", "condition": "Equals", "value": "Delivered" }],
  "columns": ["Product.Name", "Quantity", "Quantity * 100 / :total"],
  "order":   [{ "column": 2, "direction": "Descending" }],
  "page":    { "index": 1, "size": 20 }
}
```

```json
{
  "search":  "…",
  "filters": [{ "field": "Order.Status", "condition": "Equals", "value": "Delivered" }],
  "groupBy": ["Product.Vendor.Name"],
  "columns": ["Sum(Quantity * UnitPrice)", "Count()"],
  "having":  [{ "field": "Count()", "condition": "GreaterThan", "value": 5 }],
  "order":   [{ "column": 1, "direction": "Descending" }],
  "page":    { "index": 1, "size": 10 }
}
```

```csharp
app.MapPost("/reports/custom", async (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    await shaper.TableAsync(db.OrderLines, request, ct));   // EF add-on; Table is the sync one
```

The parts apply in this order, and all of it runs in the database:

| Part | Read on | Means |
|---|---|---|
| `let` | the rows as a whole | variables, as in a `QueryRequest` (see [Request variables](#request-variables-let)), usable in `filters`, `columns`, `groupBy` and `having` |
| `search`, `filters` | the rows (`T`) | as in a `QueryRequest` (SQL `WHERE`) |
| `groupBy` | the rows | optional, up to `MaxGroupKeys` selectors, each one value per row: a collection (`Tags`, `Reviews.Stars`) or an object (`Category`) is rejected |
| `columns` | a row, or a group's rows | without `groupBy`, 1 to `MaxColumns` selectors, each one value per row: `Product.Name`, `Quantity * 100 / :total`, `Reviews\|Count()`. If no column reads the row (`2.7m`, `:total`), the database reads only the first default-order field (the primary key in `TableAsync`) to give one row per source row; with neither it's a 400 at `columns`. With `groupBy`, 0 to `MaxColumns`, each one value per group: `Count()`, `Price\|Average()`, `Sum(Quantity * UnitPrice)` |
| `having` | a group's rows | only with `groupBy`: filters on the groups, in the `filters` format (SQL `HAVING`). They needn't be columns, and they can use any variable. `MaxFilters` counts them on their own |
| `order` | the columns, or any value | each a `column` (its number: the keys first, then `columns`) or a `field` (a selector read as a column would be, shown or not: `{ "field": "CreatedAt" }`, with `groupBy` a key as `groupBy` writes it or a value on the group like `Count()`; decision 100). Exactly one; the result shows only the columns. With `groupBy`, the keys not ordered already follow, ascending. Without it, the default order (`ConfigureDefaultOrder`; the primary key in `TableAsync`) breaks ties, so pages are stable |
| `page` | the rows or groups | as in a `QueryRequest`. With `groupBy`, the group caps when set: `DefaultGroupPageSize`, `MaxGroupPageSize` |

The result is a `TablePage`:

```json
{
  "columns": [
    { "selector": "Product.Name", "kind": "Value", "typeName": "string" },
    { "selector": "Quantity", "kind": "Value", "typeName": "int" },
    { "selector": "Quantity * 100 / :total", "kind": "Value", "typeName": "int" }
  ],
  "rows": [["Rake", 200, 57], ["Hammer", 100, 28]],
  "pageIndex": 1, "pageSize": 20, "totalCount": 4, "totalPages": 1
}
```

A column's `kind` is `Value` (a per-row column), `Key` or `Aggregate`. Each value keeps its .NET type
(`TableColumn.Type`, written to JSON as `typeName`). How an enum is written is the app's JSON setting: by number
unless the enum or the serializer has a string converter.

`IQueryShaper.QueryTable(source, request, fallbackOrder)` does the same without the page: it returns the `Columns` and
the ordered `Rows` query. Without `groupBy`, the rows need an order, as `Page`'s do: the request's, the
source's, the default order or `fallbackOrder`; with none, `InvalidOperationException`. The trusted-code
`GroupBy` / `Having` / `SelectValues` (see [Grouping and aggregates](#grouping-and-aggregates)) build the
same queries without the checks.

**A total in a per-row column goes in `let`.** Without `groupBy`, a column is read on one row, so `Sum(Quantity)` as
a column is rejected with a hint: name it in `let` and use `:total`, which is computed once (see
[Request variables](#request-variables-let)), or group the rows. An aggregate over a row's own collection, such as
`Reviews|Count()`, is one value per row and fine.

**A date literal as a column is filled in after reading.** A column (or a `let` variable used as one) that is a literal
of a type other than a number, string or `bool`, such as `DateOnly("2026-01-01")`, `DateTimeOffset("…")`, a
`TimeSpan`, a `Guid` or an enum, isn't sent to the database: SQL Server writes such a literal as text and EF can't read
it back as the type, and Npgsql rejects a `DateTime` literal there. Each row gets the value as it was parsed,
on every provider. Like a `Previous` column, it makes `TableQuery.Rows` throw `NotSupportedException`; `Table`,
`TableAsync`, `ForPage` and the cursor tables read it. Numbers, strings and `bool` stay in the query. Inside an
expression (`Coalesce(ShippedOn, DateOnly("2026-01-01"))`) or a filter, a literal runs in the database as before.
A `groupBy` key that is such a literal works the same way: it puts every row in the same group, as any constant key
does (`"groupBy": ["\"All\""]` gives one row over the whole result), the database groups by a stand-in, and the key
column is filled in after reading. Ordering by it changes nothing, so it's skipped.

**Errors**, each a `QueryRequestException` at its part:

| Request | Path | Detail |
|---|---|---|
| no `columns` and no `groupBy` | `columns` | "A table without 'groupBy' needs between 1 and 20 columns, not 0." |
| `"columns": ["Sum(Quantity)"]` without `groupBy` | `columns[0]` | "'Sum(Quantity)' is read over all the rows, and a table without 'groupBy' has one value per row. Name it in 'let' and use it as ':name', or group the rows." |
| `"columns": ["Tags"]` without `groupBy` | `columns[0]` | "'Tags' can't be a column: it's a collection of string values. A column is one value per row: aggregate it, for example 'Tags\|Count()'." |
| `"columns": ["Category"]` without `groupBy` | `columns[0]` | "'Category' can't be a column: it's an object (Category). Pick one of its members." |
| `having` without `groupBy` | `having` | "'having' filters groups, and this table has no 'groupBy'. Filter the rows in 'filters'." |
| more than `MaxGroupKeys` keys | `groupBy` | "A table can group by at most 5 keys, not 6." |
| `"groupBy": ["Tags"]` | `groupBy[0]` | "'Tags' can't be a key: it's a collection of string values. Group by one value per row." |
| `"columns": ["Quantity"]` with `groupBy` | `columns[0]` | "'Quantity' gives one value per row (IEnumerable<int>), not one per group. Aggregate it, for example 'Quantity\|Sum()'." |
| `"columns": ["Key.GroupKey0"]` with `groupBy` | `columns[0]` | "'Key.GroupKey0' reads the group's key. With 'groupBy', columns are read on the group's rows, and the keys are already columns." |
| a key in `having` | `having[0].field` | "'Key.GroupKey0' reads the group's key. Filter the keys in 'filters', before grouping." |
| `"order": [{ "column": 3 }]` with 3 columns | `order[0].column` | "The column must be one of the keys or columns, from 0 to 2, not 3." (without `groupBy`: "one of the columns") |
| the same column twice | `order[1].column` | "Column 0 is already ordered by order[0]." |
| an order with neither, or both | `order[0]` | "An order needs a 'column' (its index) or a 'field' (a selector)." / "An order takes a 'column' or a 'field', not both." |
| `"order": [{ "field": "Tags" }]` | `order[0].field` | "'Tags' can't be ordered: it's a collection of string values. Order by one value per row, such as 'Tags\|Count()'." |
| an unsortable column (a type in `UnsortableTypes`) | `order[0].column` | "'Price\|Sum()' can't be ordered: the database can't sort decimal values." |
| a filtered variable in `filters` | `filters[0].field` | "':total' is computed over the filtered rows, so a filter can't use it. …" |

A hidden member is "not found" in every part, as in a grid request, and a factory-created shaper checks against its
own filter.

A key whose type is in `UnsortableTypes` is grouped by, but left out of the tie-breakers. If every key is unsortable
and the request has no order, the pages have no stable order. SQLite also can't compute `MIN` / `MAX` on a `decimal`
(EF's `NotSupportedException` when the query runs).

#### Values from neighbor rows: `Previous(n)` and `Next(n)`

A column can compare a row with the rows around it (decisions 084 and 088): `Amount|Previous()` is the row before's
amount, `Sum(Amount)|Previous(4)` over `groupBy: ["Year", "Quarter"]` the same quarter last year, and the percent
change is built with the usual grammar:

```json
{
  "groupBy": ["Year", "Quarter"],
  "columns": ["Sum(Amount)", "((Sum(Amount) - Sum(Amount)|Previous()) / Sum(Amount)|Previous() * 100)|Round(1)"]
}
```

- **Computed after reading.** EF Core doesn't translate `LAG` / `LEAD`, so the database reads each part once
  (`Sum(Amount)` above, however often it appears), and the rest of the column runs in memory, functions after a
  `Previous` included. `n` is an integer literal from 1 (default 1).
- **Nulls.** A row with no neighbor at that offset (the first `n` rows of the whole result for `Previous`, the last `n`
  for `Next`) gives `null`, and so does a division by zero in the in-memory part. The column's type is nullable.
- **Order.** Neighbors follow the table's order: the request's, then the default order (without `groupBy`) or the keys
  in `groupBy` order (with it), so a grouped table needs no explicit order.
- **Paging.** `Table` and `TableAsync` read `n` rows before and after the page, and the counts are those of the whole
  result. `QueryShaperOptions.MaxNeighborOffset` (12) caps how far a column may reach, nesting included
  (`Previous(7)|Previous(6)` reaches 13).
- **Columns only.** Filters, orders and `having` run in the database, before the values exist, so they don't accept
  `Previous` / `Next` ("'Previous' can't be used here. It's computed after the rows are read, so it can only be used
  in a table's columns."). Ordering by a
  computed column is a 400, and so is using one inside an aggregate's argument (`Sum(Amount|Previous())`). A DTO map
  can't use them either: `ForMember(…, "Amount|Previous()")` fails when the map is registered.
- **Reading.** `TableQuery.Rows` can't hold these values, so it throws `NotSupportedException` for such a table. A
  reader for another provider uses `table.ForPage(page)`: count its `Count`, read its `Rows` (the page and the rows
  around it), and pass both to `ToPage(rows, total)`. `Table` and `TableAsync` do exactly that, for every table.

| Request | Path | Message |
|---|---|---|
| `"order": [{ "column": 1 }]` on `Amount\|Previous()` | `order[0].column` | "'Amount\|Previous()' is computed after the rows are read, so it can't be ordered. Order by a column it's computed from." |
| `Amount\|Previous(13)` | `columns[0]` | "'Amount\|Previous(13)' reads a row 13 rows away, and a column can read at most 12 rows away." |
| `Amount\|Previous(0)` | `columns[0]` | "Previous counts rows from 1: 'Previous(0)' isn't one." |
| `Sum(Amount\|Previous())` with `groupBy` | `columns[0]` | "… can't be a column: a function that runs after reading can't be used inside the argument of one that runs in the database." |

#### In-memory functions

`Previous` and `Next` are QueryShaper's in-memory functions. An app adds its own, for per-row work the database can't
do, such as formatting a date: they run on each row's own values after reading, in table columns only, under the same
rules as above.

```csharp
public static readonly IReadOnlyList<FunctionSignature> MonthTable =
[
    new([ArgumentConstraint.StringLiteral], (_, _) => typeof(string), p => target => Expression.Call(target!,
        typeof(DateTime).GetMethod(nameof(DateTime.ToString), [typeof(string), typeof(IFormatProvider)])!,
        SelectorExpressions.ResolveArgument(target, p[0]), Expression.Constant(CultureInfo.InvariantCulture, typeof(IFormatProvider))))
    { Target = ArgumentConstraint.Of(typeof(DateTime)) },
];

builder.AddInMemoryFunction("Month", MonthTable);   // "columns": ["OrderedAt|Month(\"yyyy-MM\")"]
builder.AddInMemoryFunctions(typeof(Program).Assembly); // types implementing IInMemoryFunctionSelector
```

- The function is written like any other (see "Extending: custom functions" in `property-selectors.md`). QueryShaper
  wraps each overload: its arguments and piped value are read from the database, literal arguments are passed as
  written, and the function's own expression runs in memory. It can't read the row itself, only those values.
- A function across rows isn't possible: `Previous` and `Next` are QueryShaper's own, and their names are taken.
- They live in PropertySelectors' function set keyed by `IInMemoryFunctionSelector` (`Steverzag.QueryShaper.Extensibility`),
  so `FunctionCatalog` and `Complete` don't list them, and their names can't also be in the main registry. Register
  them through QueryShaper, not the set directly, or they'd run in the database.
- **Completion.** `shaper.CompleteWithInMemory<T>(prefix)` (and the `Type` form) completes a table column: it parses
  a prefix that already uses one (`Sum(Amount)|Previous()|`) and lists every function valid there. A suggestion runs
  in memory when `match.Set == SelectorRegistry.Set<IInMemoryFunctionSelector>()`; send that as a flag, not the set.
  `Complete` stays the one for filters, orders and `having`.

**Conversions (decision 093.7).** QueryShaper's own in-memory functions read text and write it, for data that arrives
as text (a row set, below) or a report that wants a formatted value:

| Function | On | Gives |
| --- | --- | --- |
| `ParseInt(culture?)`, `ParseLong(culture?)` | text | `int?`, `long?` (thousands separators allowed) |
| `ParseDecimal(culture?)`, `ParseDouble(culture?)` | text | `decimal?`, `double?` |
| `ParseDate(format?, culture?)` | text | `DateOnly?`: with a format, an exact match (`"MMM yyyy"` reads `Jan 2026` as the 1st); without, the culture's parsing, time of day dropped |
| `Format(format, culture?)` | a number or a date | text, with .NET's format strings (`"N2"`, `"MMM yyyy"`) |

The text is trimmed, and empty or unparsable text gives `null`, never an error: `"n/a"|ParseDecimal()` is `null`. The
culture is invariant by default; `"es-ES"` reads `1.234,50`. An unknown culture, a bad format or an empty date format
is a 400 at the column, when the request is read. On a database source they run in table columns only, like any
in-memory function; on a row set they work everywhere. Their names are taken. Completion lists them under
`FunctionCategory.Conversion`, with the casts.

The casts (`ToInt()`, `ToLong()`, `ToDouble()`, `ToDecimal()`, `ToText()`) are PropertySelectors functions, translated
by the database, and take numbers (and `ToText()` a `bool`), never text: parse text first (`Budget|ParseDecimal()|ToInt()`).
On a row set or a blend's top layer, a cast whose value is out of range (`ToInt()` on 9,000,000,000) is a 400 where it's
written: `columns[1]`, `groupBy`, `filters`, `having` or `order`, and a side's column
(`dataSource.blend[0].columns.Small`). On a database, the EF add-on's readers (`TableAsync`, `PageAsync`,
`CursorPageAsync`) turn the database's overflow error into a 400 at path `""`, since the database doesn't say which
part overflowed. The detail lists the request's `ToInt()` and `ToLong()` casts with their paths (up to five: "The
request's casts: 'Subtotal|ToInt()' at columns[0], '(Subtotal * 10000000)|ToInt()' at columns[1]."), and lists none
when only the arithmetic can have overflowed. A date past its type's range ("A date is out of range in the
database: …") lists the request's date functions (`AddYears()` and the rest) the same way. A query you run yourself
gets the provider's exception. SQLite doesn't always fail: arithmetic past a `long` becomes a real, its cast to a
`long` saturates, and date arithmetic past its range gives `null`.

### Named sources

A report builder with no data source fixed per report lets the request choose the table (decision 089). The server
registers each table a request may read once, under a name, with the row restrictions it always applies (tenant, soft
delete); a request names one in its `dataSource` and never anything else:

```csharp
public class ReportsConfig : QueryShaperConfiguration
{
    protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
        .AddSource("Leads", (AppDb db) => db.Leads.Where(l => l.TenantId == db.TenantId))
        .AddSource("Tours", (AppDb db) => db.Tours.Where(t => t.TenantId == db.TenantId));
}

app.MapPost("/reports", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct)
    => shaper.WithContext(db).TableAsync(request, ct));
```

```json
{ "dataSource": { "source": "Leads" }, "filters": [{ "field": "Status", "condition": "Equals", "value": "Won" }], "columns": ["RepId", "CreatedAt"] }
```

- **The context.** `IQueryShaper` is a singleton and a source needs the request's `DbContext`, so the endpoint binds the
  shaper per request with `WithContext(context)`, and each source's factory gets that context. The context is any
  type: an app whose tenant isn't on the `DbContext` registers its sources for its own
  (`record ReportContext(AppDb Db, Guid Tenant)`) and binds that. The bound shaper is cheap, keeps the member filter
  (`shapers.Create(filter).WithContext(db)`), and lives for the request only.
- **The rest is unchanged.** The source's type gets its search, default order and member filter, as when the endpoint
  passes the query; on EF Core `TableAsync` falls back to the source's primary key. Names ignore case.
- **The data source.** `dataSource` (`TableDataSource`) holds what decides the rows: a `source` with its `join` list
  (see "Joins"), or a `union` (see "Unions"). The rest of the request (`let`, `search`, `filters`, …) stays outside
  it.
- **Errors.** No `dataSource`, or one sent to an unbound shaper, is a 400 at `dataSource`; no `source` or an unknown
  one is a 400 at `dataSource.source`, and the message never lists the catalog, so a client can't probe for table
  names. A `dataSource` sent to an endpoint that passes its own query (`TableAsync(db.Leads, request)`) is a 400 at
  `dataSource` too. A source registered for another context type than the bound one is an
  `InvalidOperationException`, and a duplicate name throws at startup.
- **Describing the catalog.** `shaper.DescribeSources()` lists each source's name and fields under the member filter,
  as `DescribeFields` does, and `shaper.DescribeSource(name, from)` goes one level deeper. Neither needs a context.
  For a data source with joins, see "Completing and describing a data source" below.
- **Checking.** `shaper.WithContext(db).Validate(request)` checks a request that names its source.
- **A factory that awaits.** When a source's rows depend on something read first, such as the ids that scope it from
  another database, register it with an async factory, so the read doesn't block a thread:

  ```csharp
  .AddSource("WebEvents", async (ReportContext ctx, CancellationToken ct) =>
  {
      var ids = await ctx.Sales.Customers.Where(c => c.Region == ctx.Region).Select(c => c.Id).ToListAsync(ct);
      return ctx.Events.WebEvents.Where(e => ids.Contains(e.CustomerId));
  })
  ```

  The factory runs once per read, before the request is planned. Such a source is read only through the async entry
  points (`TableAsync`, `QueryTableAsync`, `CursorTableAsync`, `QueryCursorTableAsync`, `ValidateAsync`, and
  `DescribeSourceAsync` / `CompleteAsync` with joins); the sync ones throw for it, as for a row set. A request may name
  it as its source, a union branch's or a blend side's, and join from it. A relation can't target it (startup throws):
  a relation reads its target inside the query. Relations from its rows are checked across contexts when it's read
  (see "One context" under Relations). `DescribeSources` and `DescribeSource(name)` need only its type.

Only table requests name sources; a `QueryRequest` maps to a DTO, which a source chosen by the client wouldn't have.

#### Unions

A report over several tables at once ("leads, tours and contracts since June, counted by kind") sends a `union` of
sources as its `dataSource`, instead of one source. Each branch has a `dataSource` of its own, a source with optional
joins (a branch can't be a union), and fills the union's columns with selectors on its rows; the
union is the set of rows the rest of the request (`let`, `filters`, `groupBy`, `columns`, `having`, `order`, `page`)
runs on, unchanged:

```json
{
  "dataSource": { "union": [
    { "dataSource": { "source": "Leads" },     "columns": { "Kind": "\"Leads\"",     "At": "CreatedAt", "Rep": "RepId" },
      "filters": [{ "field": "Status", "condition": "Equals", "value": "Won" }] },
    { "dataSource": { "source": "Tours" },     "columns": { "Kind": "\"Tours\"",     "At": "Date",      "Rep": "RepId" } },
    { "dataSource": { "source": "Contracts" }, "columns": { "Kind": "\"Contracts\"", "At": "SignedAt",  "Rep": "RepId" } }
  ] },
  "filters": [{ "field": "At", "condition": "GreaterThanOrEqual", "value": "2026-06-01" }],
  "groupBy": ["Kind"],
  "columns": ["Count()"]
}
```

- **Rows are appended** (`UNION ALL`), never deduplicated, so counts are right.
- **Columns by alias.** Every branch fills the same names; write `null` to leave one empty in a branch. The rest of the
  request uses the names like properties (`At`, `Rep|Max()`, `Sum(Money)`), and errors and the result's columns use
  them too. A name that isn't a column is a 400 at the part that uses it.
- **One type per column**, settled across the branches by family and made nullable: two branches filling `N` with
  `int` give `long?`, and `At` with a non-nullable `DateTimeOffset` gives `DateTimeOffset?`; a `decimal` with a
  `double` is a 400 at `dataSource.union[i].columns.Name`. The rules are in
  [Column types of unions and blends](#column-types-of-unions-and-blends). A column is text, a number, a Boolean, a
  date or time, or a `Guid`.
- **Each branch is checked as its source:** its columns and `filters` use the source's own fields, under the member
  filter, with the usual caps. A branch's `filters` apply before its rows are appended ("won leads and all tours");
  the request's `filters` apply to the union. A branch is read in the database, so an in-memory function there
  (`Previous`, `Next`, `Format`, an app's own) is a 400 at its column that names the function and points to the
  union's columns, which are computed after the branches are stacked and ordered (decision 106).
- **A branch has only `dataSource`, `columns` and `filters`.** Any other field is a 400 at it
  (`dataSource.union[i].having`), a misspelled one included. The request's own fields get advice: `groupBy`, `having`,
  `order` and `page` belong to the request, which runs them on the union; `search` is the request's, applied in each
  branch; and a `let` value is written in the branch's columns or the request's `let`.
- **`search`** applies inside each branch with that source's own search configuration; a source with none is a 400 at
  `search`.
- **Order and pages.** A union read row by row is ordered by the request's order, then by branch, then by each
  source's key: the primary key on EF Core (`TableAsync`), otherwise the source type's default order. A source with
  neither is a 400 at `dataSource.union[i].dataSource.source` there; group the rows instead. A grouped union is ordered by its keys.
- **A branch of literals only** (`{ "Kind": "\"Tours\"" }`, to count a table) needs its source's key too, which the
  database reads to append the branch's rows; without one it's a 400 at `dataSource.union[i].columns`.
- **One context.** A union is one query, so every branch's source comes from the first branch's context. A branch read
  from another `DbContext` is a 400 at `dataSource.union[i].dataSource.source`, inside a blend side too; read such
  sources side by side in a [blend](#blends).
- **Caps:** `MaxUnionColumns` (20, which is also the most) and `MaxUnionBranches` (10), both in `QueryLimits`.
- Literals in branch columns are sent as parameters, so a report builder's variations share one query plan. A
  `DateTimeOffset` literal is sent as the same instant at UTC (`+02:00` comes back as `+00:00`), since PostgreSQL
  only takes a `timestamptz` parameter at offset 0. A `DateTime` literal needs `Z` on PostgreSQL, as everywhere there
  (see the date/time literal in the PropertySelectors grammar).

#### Relations

Two sources the model doesn't relate can be combined side by side when the server declares a relation between them
(decision 090): "how many visits come from each contact", "the email of each visit's contact". A relation gives a row
type a member, written like a navigation, that reads the rows of a registered source whose key matches the row's own:

```csharp
protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
    .AddSource("Contacts",  (CrmDb db) => db.Contacts.Where(c => c.TenantId == db.TenantId))
    .AddSource("WebVisits", (CrmDb db) => db.WebVisits.Where(v => v.TenantId == db.TenantId))
    .AddRelationMany("Visits",  to: "WebVisits", (Contact c) => c.Id,         (WebVisit v) => v.ContactId)
    .AddRelationOne ("Contact", to: "Contacts",  (WebVisit v) => v.ContactId, (Contact c) => c.Id);
```

```json
{ "dataSource": { "source": "Contacts" }, "columns": ["Email", "Visits|Count()", "Visits|Max(At)"] }
{ "dataSource": { "source": "WebVisits" }, "groupBy": ["Contact.Source"], "columns": ["Count()"] }
```

- **Many and one.** `AddRelationMany` gives a collection (`Visits|Count()`, `Visits|Sum(Seconds)`, `Visits.Page`);
  `AddRelationOne` gives the first matching row or `null` (`Contact.Email`, null-propagated as an optional
  navigation). A row never disappears through a relation: a contact with no visits has `Visits|Count()` = 0, a visit
  with no contact has `Contact.Email` = `null`. Key a one-to-one relation on a unique value, such as the target's
  primary key.
- **Anywhere a field goes:** columns, `filters`, `order`, `groupBy`, aggregates and `having`, `let`, union branches,
  and chained (`Contact.Visits|Count()`, `Visits|First()|Contact.Email`). Each relation is a correlated subquery on
  the keys.
- **Row restrictions.** The related rows come from the target source, so its restrictions apply: a relation never
  reaches a row its source wouldn't return. A relation to a source registered for another context type than the
  bound one isn't offered.
- **One context.** A relation is a subquery, so its rows come from the same context as the row it starts from. On a
  composite context (`record ReportContext(SalesDb Sales, EventsDb Events)`), a relation from Customers (SalesDb) to
  WebEvents (EventsDb) is still described and completed, but using it is a 400 at the field, from validation as from a
  read: "'Visits' reads the source 'WebEvents' from another context than 'Customers', and one query reads one
  context. Read them side by side in a blend." Join across contexts with a [blend](#blends) instead. Two sources are
  one context when their queries share a provider; a relation is checked against the sources registered with its row
  type, and if those come from several contexts it's offered as usual. To decide this, a bound shaper creates the
  queries of the relations' targets and of those sources when it's bound (nothing is read).
- **Bound shapers only.** A relation needs the request's context, so only a shaper bound with `WithContext` has
  relations; an unbound one reports a relation as an unknown field. DTO maps and base search lookups, configured at
  startup, can't use them.
- **Keyed by row type.** A relation belongs to its row type (and types derived from it), wherever the row appears;
  only the target is a named source, which may be registered after the relation. Keys may differ only in
  nullability (`int` and `int?`, lifted for you); a `null` key matches nothing.
- **Startup errors.** A name that isn't an identifier, is a property of the row type or is declared twice on it
  (ignoring case), and keys of different types, throw when registering; a target that isn't registered or whose rows
  aren't the declared type throws when `IQueryShaper` is first resolved.
- **Hiding one.** The member filter sees a relation as a property of its row type, so
  `shapers.Create(MemberFilter.All.Except(c => c.Property.Name == "Visits"))` hides it at an endpoint, and fields of
  the related type keep their own rules through it.
- **Depth.** `MaxRelationDepth` (3, also in `QueryLimits`) caps how many relations one field nests:
  `Visits|First()|Contact|Visits` and `Visits|Sum(Contact|Visits|Count())` nest three. Past it is a 400 at the field.
- **Descriptions.** A bound shaper's `DescribeSource` and `DescribeFields` list relations as fields with
  `Relation = RelationKind.Many` or `RelationKind.One` (`null` for a plain member), and `Complete` offers them.

#### Joins

A relation gives each row its related rows as a member, so it never adds rows. A report that needs one row per matched
pair ("each contact with each of its visits"), or a contact with no visit as a row of its own, joins instead
(decision 091). The `join` list of a request's `dataSource` follows relations and model navigations from the source, each under an
alias the rest of the request uses as a prefix:

```json
{
  "dataSource": {
    "source": "Contacts",
    "join": [
      { "relation": "Visits",      "as": "v" },
      { "relation": "v.Campaign",  "as": "c" },
      { "relation": "Submissions", "as": "f", "kind": "left" }
    ]
  },
  "columns": ["Email", "v.Page", "c.Name", "f.FormName"]
}
```

- **What a join follows.** A relation (`AddRelationMany`, `AddRelationOne`) or a model navigation, a collection
  (`Orders`) or a reference (`Order.Product`), from the source (`Visits`) or from an earlier alias (`v.Campaign`), one
  step per entry. A relation's rows come from its target source, with its row restrictions; a navigation's carry only
  what the provider applies (EF global query filters), as `Orders|Sum(Quantity)` does. An app that needs restrictions
  on a navigation declares a relation instead. Two tables with no foreign key join through a relation.
- **Navigations from the model.** On its own, QueryShaper takes any class-typed member (or collection of classes) as a
  navigation, so a complex or owned member such as `Customer.Contact` gets through and fails later ("has no key…").
  On EF Core, set `QueryShaperOptions.Navigations` from the model, one call per context:
  `o.NavigationsOf(sales.Model).NavigationsOf(events.Model)`. Then only navigations, skip navigations and owned
  collections join, and any other member is a 400 at `dataSource.join[i].relation`: "'Contact' isn't a navigation or a
  relation of Customer, so it can't be joined. Read it on its row instead, as 'Contact.Email'." Relations always join.
- **Aliases.** The source's fields stay unprefixed (`Email`); a joined side's fields are `alias.Field` (`v.Page`,
  `Sum(v.Seconds)`, `v.Contact|Visits|Count()`). An alias is a letter or `_`, then letters, digits or `_`, unique in
  the request and not a member of the source (both ignoring case), so `v.Page` reads one way only. The result's
  columns and every error use the client's text: `'v.Nope'`, with the position in it.
- **`kind`** is `inner` (the default, as SQL's bare `JOIN`), which drops a row with no match, or `left`, which keeps it
  once with the side `null`: its fields read `null`, as through an optional navigation. So only a `left` join's side
  turns a column's type nullable (`v.Seconds` is `int?`); the source's fields and an inner join's keep theirs (`int`). In a grouped table `Count()`
  counts that row, as `COUNT(*)`, so a contact with no visit counts 1; to count each contact's visits, use the
  relation's aggregate (`Visits|Count()`, 0 for none) without joining.
- **Joins multiply, as in SQL.** A contact with 5 visits and 3 submissions, joined to both, gives 15 rows. For counts
  per contact, use a relation's aggregates (`Submissions|Count()`) instead. A one-to-one relation joins one row per
  match too, so key it on a unique value.
- **Everything else runs on the joined rows:** `filters`, `let`, `groupBy`, `columns`, `having`, `order` and `page`,
  with fields of any side. `search` uses the source's own search configuration, before the join ("contacts matching
  'jose', with their visits"); search a side with filters (`v.Page` `Contains`).
- **Rules per side.** Each side is checked as its type: the member filter's rules for that type apply through the
  join, and a hidden navigation or relation is a 400 at `dataSource.join[i].relation`, a hidden field a 400 at the part that
  uses it. `MaxRelationDepth` counts relations within a field from its alias; the join itself doesn't count.
- **Order and pages.** Rows read row by row are ordered by the request's order, then by each side's key in join order
  (the source's, then each join's): the primary key on EF Core (`TableAsync`), otherwise the type's default order. A
  `left` join's unmatched row has a `null` key, placed by `OrderNulls`. A side with no key is a 400 at
  `dataSource.join[i].relation` there (the source's at `dataSource.source`); a grouped table is ordered by its keys and needs none. A joined
  table pages by cursor too (see [Tables by cursor](#cursor-paging)), each side's key ending the order.
- **Unions.** A union branch may join, with aliases of its own, and fill the union's columns from any side
  (`"Detail": "c.Name"`); its rows are keyed by every side's key. A `join` next to `union` is a 400 at `dataSource.join`: join
  inside each branch instead.
- **One context.** A joined relation's target must come from the source's context; one from another `DbContext` is a
  400 at `dataSource.join[i].relation` (see Relations, "One context"). Blend them instead.
- **Named sources only.** Joins start from a named source; an endpoint that passes its own query rejects any
  `dataSource` with a 400 at `dataSource`.
- **The cap.** `MaxJoins` (3, also in `QueryLimits`) caps the joins of one source: the request's, or each union
  branch's on its own. Past it is a 400 at the first join over it (`dataSource.join[3]`); `MaxJoins = 0` turns joins off.
- **The SQL.** Each join is one `INNER JOIN` or `LEFT JOIN` (a relation joins a subquery with its target's
  restrictions). Reading a one-to-one relation's members (`Contact.Email`, `Contact.Source`) runs a subquery per
  member; joining it (`{ "relation": "Contact", "as": "ct", "kind": "left" }`, then `ct.Email`, `ct.Source`) gives the
  same rows with one join.

#### Completing and describing a data source

A report builder offers the fields of the rows it's building, aliases included. A bound shaper takes the request's
`dataSource` (only its `source` and `join`, or its `union`, are read) and answers in the client's terms, never the joined row's:

```csharp
app.MapPost("/reports/complete", (CompleteBody body, AppDb db, IQueryShaper shaper)
    => shaper.WithContext(db).Complete(body.DataSource, body.Prefix));

record CompleteBody(TableDataSource DataSource, string Prefix);
```

- **`Complete(dataSource, prefix)`** (and `CompleteWithInMemory` for a table column) offers, at the start of a
  selector, the source's fields and each alias, as a member of its side's type; after `v.`, the side's fields under
  the member filter. Prefixes, members and types are the client's (`v`, `WebVisit`); a piped aggregate's arguments
  are its elements' (`Visits|Sum(`). A bad join is the request's 400 (`dataSource.join[0].relation`), and text that
  doesn't parse is a 400 at `prefix`.
- **Grouped columns.** A grouped table's columns and `having` are read on a group of rows, so complete them with
  `grouped: true`: the text starts on the group, where each field is a collection (`Name|Max()`, `v.Seconds|Sum()`), and
  an aggregate's arguments start on its rows, so `Average(v.` offers the side's fields. Without it, `Average(v.`
  offers nothing, as on one row.
- **`DescribeSource(dataSource, from, depth)`** describes the source as `DescribeSource(name)` does, plus one field per
  alias, marked with `FieldDescription.Join` (`Inner` or `Left`; `null` on any other field), whose fields are the
  side's (`v.Page`). `from: "v"` or `"v.Campaign"` describes a side; `Root` stays the source's type.
- **What can be joined.** Every field has `Joinable`: whether a join from its row would follow it (a relation, or a
  navigation as `Navigations` judges it, by its shape when that isn't set). A join picker offers the source's joinable
  fields, then an alias's (`Orders` from the source, then `o.Lines` from the alias `o`).
- **Without joins** both answer as for the source's type. A data source with joins needs a shaper bound with
  `WithContext`.
- **A union** (its `union` is read, with each branch's `dataSource`, `columns` and `filters`) is described as its
  columns, in the order of the first branch, with the types its branches settle (see [Unions](#unions)): `Kind`
  `string`, `At` `DateTime?`, `N` `long?`. `from` takes any selector on them (`At.Year`, `N + P`), and `Complete`
  offers the columns, then what follows them (`At.` gives `Year`, `Month`, …), `grouped: true` included. A branch
  that wouldn't run is the same 400 a read gives (`dataSource.union[1].columns.At` for a type clash), and a name that
  isn't a column is a 400 at `from` or `prefix`. `Root` is QueryShaper's own row type. Needs a shaper bound with
  `WithContext`; `CompleteAsync` and `DescribeSourceAsync` answer the same.

#### Row sets

Data the database doesn't hold, such as a sheet a user uploaded, comes in as a row set (decision 093): text rows the
app hands over, read by key. QueryShaper knows nothing of sheets or uploads; the app gives it column names and rows.

```csharp
builder.AddRowSets(async (ReportContext ctx, string key, CancellationToken ct) =>
    key.StartsWith("upload:") && await ctx.Uploads.FindAsync(ctx.UserId, key[7..], ct) is { } sheet
        ? new RowSet(sheet.Header, sheet.Lines)     // IReadOnlyList<string>, IEnumerable<string?[]>
        : null);
```

```json
{ "dataSource": { "rowSet": "upload:spends-2026" },
  "filters": [{ "field": "Spend|ParseDecimal()", "condition": "GreaterThan", "value": 1000 }],
  "columns": ["Month", "Spend|ParseDecimal()"] }
```

- **The key is the app's.** It comes from the client as it is; the resolver gives it meaning and decides whether the
  caller may read it. `null` is a 400 at `dataSource.rowSet` ("There's no row set 'x'."), the same whether it's
  missing or not allowed. One resolver per configuration; `TContext` is whatever the endpoint binds with `WithContext`.
- **The columns are text, named by the app.** Each name is an identifier, unique ignoring case, at most
  `MaxRowSetColumns` (64) of them, and every row has one value per name; a row set that breaks this is an
  `InvalidOperationException` (the app's bug, not a 400). Every column is usable: leave out one a client shouldn't see.
  Read numbers and dates with the Parse family; everything on a row set runs in memory, so it works in filters,
  `groupBy`, `having`, `let` and orders as well as columns (`Previous`/`Next` stay in columns).
- **Text is compared ordinally**, by character code, the same on every server whatever its culture: in the order
  ("Tools" before "apple"), in `Min` and `Max`, in `Compare`, and in `StartsWith`, `EndsWith` and `IndexOf`, as
  functions or filter conditions. To order ignoring case, order by a `Column|ToLower()` column.
- **Async only.** The rows are read through `TableAsync(request)` (EF add-on) or `QueryTableAsync`, completion and
  descriptions through `CompleteAsync`, `CompleteWithInMemoryAsync` and `DescribeSourceAsync`. The sync forms throw for
  a row set. The async forms serve every other data source too, so an endpoint can use them throughout.
  `DescribeSourceAsync` lists the columns, and with a `from` describes any selector on them, as a filter or column
  would read it (`Spend|ParseDecimal()`, `Budget|ParseInt() * 2`): its type, conditions and the functions that can
  follow, the Parse family included. A bad `from` is the 400 a read gives.
- **Size.** A read takes up to `MaxRowSetRows` (50,000) rows and stops at the next one, a 400 at `dataSource.rowSet`.
  Completion and descriptions read only the columns. Both caps are also in `QueryLimits`, so an upload form can refuse
  a file before sending it; `shaper.Limits` gives them with no description to read first.
- **Order, search, paging.** With no order the rows keep the app's order, which also breaks ties. `search` looks for
  the text in every column, ignoring case. Paging is by number; a cursor is a 400, as on unions and joins.
- **Not combined.** `rowSet` takes no `source`, `union` or `join` (400s at `dataSource` and `dataSource.join`), and a
  union branch can't be one. To join a row set with a report, use a blend (below).
- **Typed rows** the app already has go through `AddSource` with a CLR list (`list.AsQueryable()`), which works today.

#### Blends

A blend joins data sources rather than sources (decision 093, as Looker Studio's blends): each side is read on its
own to its final rows, the sides are joined in memory on their columns, and the rest of the request runs on the joined
rows. A side can be any data source (`source` with its joins, `union`, `rowSet`), so a database report can be joined
with an uploaded sheet, or with a report from another database.

```json
{ "dataSource": { "blend": [
    { "as": "sales", "dataSource": { "source": "Orders" }, "groupBy": ["Month"],
      "columns": { "Month": "Month", "Sales": "Sum(Amount)" } },
    { "as": "s", "kind": "full", "on": [["sales.Month", "s.Month"]],
      "dataSource": { "rowSet": "upload:spends-2026" },
      "columns": { "Month": "Month|ParseDate(\"MMM yyyy\")", "Spend": "Spend|ParseDecimal()" } } ] },
  "columns": ["sales.Month|Format(\"MMM yyyy\")", "sales.Sales", "s.Spend", "sales.Sales - s.Spend"] }
```

- **A side** (`BlendSide`) has an alias (`as`), a `dataSource`, named `columns`, and `filters`, `search`, `groupBy` and
  `having` as a table request does; no order or page, since it's read whole (an `order` or `page` on a side is a 400
  at `dataSource.blend[i].order` or `.page`; order and page the blended rows with the request's own `order` and
  `page`). Any other field a side doesn't have is a 400 at it too, a misspelled one included; a `let` is told to write
  the value in the side's columns or the request's `let`. `groupBy` lists the names of the columns
  that are its keys: those are read on each row, the others on each group. A key on a database side can't use an
  in-memory function (the database groups); on a row-set side it can. A side's columns run the in-memory functions,
  but not `Previous` or `Next`: a side has no order of its own, so a neighbor is a 400 at its column; use it in the
  blend's columns, which follow the request's order (decision 106). A side can't be a blend.
- **The join.** From the second side on, `on` lists pairs of an earlier side's column and this side's, all of which
  must be equal; `kind` is `inner` (the default), `left`, `right` or `full`, and a side with no match has empty
  columns. The pair's types must match (integers of any width match; a date and text don't, so convert on a side with
  `ParseDate` or `Format`), else a 400 at `dataSource.blend[i].on[m]`. An empty key never matches. `right` and `full`
  are for blends only; a request's `join` stays `inner` or `left`.
- **A side's column types** follow [Column types of unions and blends](#column-types-of-unions-and-blends): so
  `{ "S": "Status", "N": "Count()" }` gives `o.S` as `string` (`o.S == "Delivered"` filters it) and `o.N` as `long?`,
  where the same side read on its own gives `OrderStatus` and `int`. `DescribeSourceAsync` reports these types.
- **The top layer** is the rest of the request, run in memory: `columns`, `filters`, `groupBy`, `having`, `let`,
  `order` and `page`, with every in-memory function. Every column is `alias.Column`, the first side's too; a bare name
  is a 400 even when only one side has it, so a column added to another side later can't break a saved report. With no
  order, rows keep the sides' order: each side's own (its keys, its default order or primary key, a row set's order),
  joined left to right, with a `right` or `full` side's unmatched rows last. `search` on the top layer is a 400 (search
  each side), and so is a cursor.
- **Errors** point into the side: a side's column is `dataSource.blend[0].columns.Sales`, its source
  `dataSource.blend[0].dataSource.source`.
- **Blends are off by default** (decision 122): a blend holds its sides in server memory, so until the app sets
  `MaxBlendSides` (`o.MaxBlendSides = 4`) one is a 400 at `dataSource.blend`, "This endpoint doesn't blend data
  sources."
- **Limits:** `MaxBlendSides` (0, off), `MaxBlendSideRows` (10,000 per side: a 400 at the side, "group or filter
  it"), `MaxBlendRows` (20,000 joined rows: a 400 at the side's `on`, usually keys that aren't unique), all three also
  in `QueryLimits`. Each side holds at most `MaxUnionColumns` columns of one type. A blend row takes about 1 KB, so
  at the defaults one request holds some 30–50 MB at worst (four full sides and a full join); raising a limit raises
  that in proportion.
- **Text is compared ordinally** in the top layer, as in a row set (order, `Min`/`Max`, `Compare`, `StartsWith`,
  `EndsWith`, `IndexOf`): by character code, so uppercase before lowercase ("Tools" before "apple"), the same on every
  server. A side read from a database compares text as the database does.
- **Async only,** as row sets: `TableAsync(request)` / `QueryTableAsync`, `CompleteAsync` and `DescribeSourceAsync`.
  `ValidateAsync` checks a blend without reading its sides. `DescribeSourceAsync` lists each alias (with its `Join` kind) and its columns with their types; `from` may be an
  alias, `alias.Column`, or any selector of the top layer (`s.Spend / o.Orders`), described with the type it builds.
  `CompleteAsync` offers the aliases, then a side's columns after `alias.`.
- **Several databases.** `WithContext` binds one object, which needn't be a `DbContext`: bind the app's own composite
  (`record ReportContext(SalesDb Sales, HrDb Hr)`) and register sources and row sets on it. One side is one query:
  joins, relations and unions inside a side can't cross contexts (a 400 at the part that crosses, as on a table). Across
  sides any mix works; sides are read one after another.

#### Column types of unions and blends

A union's columns and a blend side's columns are held in one fixed row class with a slot per family of values, since
EF needs one CLR type on both sides of a `Concat` and the columns are known only per request (decision 089). So a
column's type is its family's, made nullable, whatever the source declares:

| The source gives | The column is |
|---|---|
| any integer (`byte`, `short`, `int`, `long`, unsigned too) | `long?` |
| `float` or `double` | `double?` |
| `decimal` | `decimal?` |
| an enum | its member name, a `string` (it orders alphabetically, not as declared) |
| `string`, `bool`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid` | the same type, nullable |

- **The values don't change**, and neither does the JSON: `42` is `42` as an `int` or a `long`. Descriptions, the
  result's column types and everything the request does with the column (filters, arithmetic, casts, aggregates) see
  the family's type: `Sum` of a `long?` column doesn't overflow at `int.MaxValue`.
- **Every column is nullable:** a union branch can leave a column `null`, and a blend side can have no match.
- **A `DateTimeOffset` is an instant.** Comparisons and filters work on the instant, and a `DateTimeOffset` literal
  in a union column is sent as the same instant at UTC, so it reads back at `+00:00`. A value read from the database
  keeps its offset only where the provider stores one: SQL Server and SQLite do; PostgreSQL's `timestamptz` doesn't,
  and reads back at UTC.
- **Across a union's branches,** a column settles on one type: the same family is fine (`int` and `long`, `T` and
  `T?`), an integer with a `decimal` is `decimal?`, and anything else, a `decimal` with a `double` included, is a 400
  at `dataSource.union[i].columns.Name`, since precision would be lost silently.
- **Across a blend's join,** an `on` pair's types must match the same way: integers of any width match; a date and
  text don't (convert on a side with `ParseDate` or `Format`).

### Checking a request without running it

`shaper.Validate(source, request)` checks a `QueryRequest` as `Page` / `PageAsync` would, and
`shaper.Validate(source, tableRequest)` checks a `TableRequest` as `Table` / `TableAsync` would, page included. Nothing is read from `source`: it only gives the row type, and the variables, filters and columns are
built on it and dropped. A problem is the same `QueryRequestException`, at the same path, that the request would get
when it runs, so a saved view can be checked when it's stored:

```csharp
app.MapPost("/views", async (SavedView view, AppDb db, IQueryShaper shaper) =>
{
    shaper.Validate(db.OrderLines, view.Table);   // a 400 at "columns[1]", "page.size", …
    db.Views.Add(view);
    await db.SaveChangesAsync();
    return Results.Created($"/views/{view.Id}", view);
});
```

Only the request is checked. Whether the server can order the rows (a default order, or the primary key the EF
add-on adds) doesn't depend on the request, so `Validate` doesn't report it. It checks against `Page`, which pages by
number, so a request with `page.after` is rejected there as `Page` would reject it.

A request that names its data source is checked with `await shaper.WithContext(ctx).ValidateAsync(request, ct)`, which
covers every kind, row sets and blends included (the sync `Validate(request)` throws for those, as `Table` does). Still
no rows are read: a row set's resolver is called for its columns, and its rows aren't enumerated; a blend's sides are
built, not read, and the top layer is checked against their columns. So the limits on rows (`MaxRowSetRows`,
`MaxBlendSideRows`, `MaxBlendRows`) aren't checked: they depend on the data, not the request.

### A member filter per request

`QueryShaperOptions.MemberFilter` is one filter for every caller. When what a client may name depends on who it is (a
role, a tenant), inject `IQueryShaperFactory`, which `AddQueryShaper` registers, and create a shaper for the request
(decision 052):

```csharp
// startup: the rules every caller shares
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.MemberFilter = ProviderMemberFilters.PostgreSql);

// what vendors may not reach
static readonly MemberFilter Vendor = MemberFilter.All
    .Hide<Product>(p => p.CostPrice)
    .Hide<Customer>(c => c.Email, c => c.Phone)
    .Hide<Category>(c => c.Products);

app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaperFactory shapers, ClaimsPrincipal user) =>
{
    var shaper = shapers.Create(user.IsInRole("admin") ? MemberFilter.All : Vendor);
    var page = shaper.Page<Product, ProductRow>(db.Products, request);
    return new { items = page, page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages };
});
```

- **The filter adds to the global one.** A member must pass both, so a request filter can only hide more, and the
  global filter keeps the provider preset. `Create(MemberFilter.All)` is the same as the injected `IQueryShaper`.
- **Everything else is shared:** options, caps, maps, searches and default orders.
- **The same scope as the global filter:** the `field` of filters and orders, and the lookups of the configured
  search, which skips the hidden ones (see [Security](#security)). The maps aren't filtered: for output, map each role
  to its own DTO.
- Creating a shaper is cheap. Create one per request; don't cache one per role unless the filters are fixed.

**With several endpoints, register it once.** `Create` in every endpoint works until an endpoint injects
`IQueryShaper` instead: it runs with the global filter only, and nothing fails. `AddScopedQueryShaper` makes the
injected `IQueryShaper` the request's own, so every endpoint gets the filter:

```csharp
builder.Services
    .AddQueryShaper<ReportConfig>(o => o.MemberFilter = ProviderMemberFilters.SqlServer)
    .AddScopedQueryShaper<ReportContext>(sp => RoleFilters.For(sp.GetRequiredService<CurrentUser>()));

app.MapPost("/reports/table", (TableRequest request, IQueryShaper shaper, CancellationToken ct) =>
    shaper.TableAsync(request, ct));   // the caller's filter, bound to the request's ReportContext
```

- **`AddScopedQueryShaper<TContext>(filter)`** also binds the shaper to the request's `TContext` (resolved from the
  request's services), so endpoints read named sources, relations, row sets and blends without `WithContext`.
  **`AddScopedQueryShaper(filter)`** only adds the filter; endpoints that read named sources bind it themselves.
- Call it after `AddQueryShaper` (before it, it throws). It replaces the singleton registration; `IQueryShaperFactory`
  stays, for code that wants another filter.
- A singleton that injects `IQueryShaper` can't use the scoped one: with scope validation on (the default in
  Development, or `ValidateOnBuild`) the app fails at startup, naming it. Inject the factory there.
- **Binding changes what a typed endpoint accepts.** A bound shaper offers the relations on a query the endpoint passes
  (`shaper.Table(db.Products, request)` accepts `ReviewRows|Count()`), and `DescribeSources` lists them. Use the
  unbound form, or the factory, where an endpoint shouldn't offer them.
- **Cost:** a few microseconds a request. Creating the filtered shaper is one object; binding with three relations
  measured about 5 µs, and 10–30 µs more on a request that wouldn't have bound (a typed table, a completion), against
  a database round trip in milliseconds. Only requests that inject `IQueryShaper` create it.

### Describing what a client may send

A UI that builds filter and sort controls needs each field's selector, its conditions and whether it can be ordered,
under the filter its requests will be checked against. `shaper.DescribeFields<T>()` answers that from the shaper itself
(decision 058), so a factory-created shaper describes under its own filter and nothing has to be recomposed:

```csharp
app.MapGet("/products/fields", (string? from, IQueryShaperFactory shapers, ClaimsPrincipal user) =>
{
    var shaper = shapers.Create(user.IsInRole("admin") ? MemberFilter.All : Vendor);
    var d = shaper.DescribeFields<Product>(from);
    return new
    {
        d.Limits, d.Searchable,
        fields = d.Fields.Select(f => new { f.Selector, f.Conditions, f.Sortable, f.HasMore,
                                           functions = f.Functions.Select(m => m.Function.Name) }),
    };
});
```

- **Each field** has `Selector` (text to send as `field`), `MemberType` and `ChainType` (as in `filter.Next`:
  `Reviews.Stars` is an `int` member and builds `IEnumerable<int>`), `Conditions` (`FilterConditions.For(ChainType)`),
  `Sortable`, the `Functions` that can follow a `|`, the `Operators` a [condition field](#condition-fields) can use
  after it (`OperatorCatalog.After(ChainType)`: `>` on a number, `&&` on a `bool`, `==` / `!=` on a string), and its
  `Fields`. The description itself has the same `Operators` for `from`.
- **The tree is loaded lazily.** `depth` (2 by default) counts member levels below `from`. A field cut by the depth,
  or whose type is already on the way down (`Category.Parent`), has `HasMore`; call again with its selector as
  `from`. `from` can also end in a function: `DescribeFields<Product>("Reviews|First()")` lists a review's fields as
  `Reviews|First()|Stars`. A `from` that doesn't parse under the filter, hidden members included, is a
  `QueryRequestException` with path `from`.
- **`depth: 0`** describes the field at `from` alone: its type, conditions, order, functions and operators, with no
  `Fields`, which is what a filter builder needs for one selector. It needs a `from`. A `depth` that's negative, past
  `MaxDescribeDepth` (5, also in `Limits`), or 0 with no `from` is a `QueryRequestException` with path `depth`, on
  every describe call (`DescribeFields`, `DescribeSource`, `DescribeSourceAsync`, `DescribeSources`, which takes 1 or
  more).
- **`Kind`** says what rows are described: `Source`, `Union`, `RowSet` or `Blend` (by name in JSON). For the last
  three `Root` is QueryShaper's own row type (`UnionRow`, `TextRow`), not one to show: label those rows from `Kind`
  and what the app already knows, such as the upload's name.
- **A field under a collection is a collection.** `Reviews.Stars` offers the collection conditions (`ContainsAny`, …),
  isn't sortable, and lists the aggregates in `Functions`; `DescribeFields<Product>("Reviews.Stars|Sum()")`
  describes the sum (`ChainType` `int`, sortable, comparisons).
- **`Sortable`** is a single value (not a collection or an object; a `byte[]` counts as one value) whose type isn't in `UnsortableTypes`: exactly what `Order` accepts.
- **`Groupable`** is a single value, whatever `UnsortableTypes` holds: exactly what a [table](#tables-custom-reports)
  accepts in `groupBy`. A `decimal` on SQLite is a key but not `Sortable`.
- **`Limits`** has the caps a request is checked against, a table's `MaxGroupKeys`, `MaxColumns`,
  `MaxGroupPageSize` and `DefaultGroupPageSize` included (the grid values when those aren't set), and `MaxVariables`.
  The same limits are on the shaper as `shaper.Limits`, for a client that needs them before describing anything
  (`app.MapGet("/reports/limits", (IQueryShaper shaper) => shaper.Limits)`).
- **What it doesn't promise:** like `FilterConditions` (decision 054), a listed condition or order builds; whether the
  provider translates it is the provider presets' job.
- **For a grid over a DTO**, `shaper.DescribeColumns<TIn, TOut>()` lists every column the map fills (a property of
  `TOut`, not a database column; it works the same over in-memory data) with its `Selector`, and
  whether this shaper accepts it: `Queryable`, then `Conditions` and `Sortable` (decision 059). A column whose
  selector reaches a hidden member is still listed, since the map's output isn't filtered, with `Queryable` unset;
  map each role to its own DTO to drop it from the output. `IMapper.Describe<TIn, TOut>()` is the same list without
  the filter. A column's own fields or functions: `shaper.DescribeFields<TIn>(column.Selector)`.
- **Completing a selector as it's typed:** `shaper.Complete<T>(prefix)` (or `shaper.Complete(type, prefix)`) returns what
  `MemberFilter.Complete` returns, the members, functions and operators that can follow, under this shaper's filter (decision 075,
  Shapely Shop finding N2). A factory-created shaper suggests exactly what its requests accept, so the app doesn't
  rebuild the factory's "must pass both filters" rule. A prefix that doesn't parse under the filter, hidden members
  included, is a `QueryRequestException` with path `prefix`:
  ```csharp
  var next = shapers.Create(Vendor).Complete<Product>("Category.");   // Category's members a vendor may use
  ```
- All three are default interface members: a hand-written `IQueryShaper` throws `NotSupportedException`.

### Serving the description to a UI

The library describes; the app serves. There's no endpoint package (decision 070): grid names, routes, how the
caller's filter is chosen, labels and column order are the app's, and the endpoint that joins them is a few lines:

```csharp
// the app's grids: a name per map
static readonly Dictionary<string, Func<IQueryShaper, ColumnsDescription>> Grids = new()
{
    ["products"] = s => s.DescribeColumns<Product, ProductRow>(),
    ["orders"]   = s => s.DescribeColumns<Order, OrderRow>(),
};

app.MapGet("/grids/{grid}", (string grid, IQueryShaperFactory shapers, ClaimsPrincipal user) =>
{
    if (!Grids.TryGetValue(grid, out var describe)) return Results.NotFound();
    var d = describe(shapers.Create(user.IsInRole("admin") ? MemberFilter.All : Vendor));
    return Results.Ok(new
    {
        d.Limits, d.Searchable,
        columns = d.Columns.Select(c => new { c.Name, c.Selector, c.Queryable, c.Conditions, c.Sortable,
                                              type = TypeDisplay.Name(c.Member.SourceValueType) }),
    });
});

// every request error is a QueryRequestException: one handler turns it into a 400
app.UseExceptionHandler(e => e.Run(async http =>
{
    var error = http.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (error is not QueryRequestException q) { http.Response.StatusCode = 500; return; }
    await Results.Problem(q.Detail, statusCode: 400, extensions: new Dictionary<string, object?> { ["path"] = q.Path })
        .ExecuteAsync(http);
}));
```

- **Project before serializing.** The descriptions hold `Type`s and `PropertyInfo`s, which `System.Text.Json` can't
  write; pick the members the UI needs and name types with `TypeDisplay.Name`. `FilterCondition` is written by name.
- **The JSON shape is the app's contract**, not the library's: rename, add labels or hide columns there.
- **Value types for the client are the app's too.** `TypeDisplay.Name` (and a table's `typeName`) is a C# name, meant
  as a label, not for a client to parse. To tell a client how to show a value (a number to right-align, an enum, a
  date), map the `Type` (`TableColumn.Type`, `FieldDescription.ChainType`) to the client's own kinds in the
  projection: a `switch` on the type with `Nullable.GetUnderlyingType` and `IsEnum` covers it.
- A column's fields and functions come from a second call, `shaper.DescribeFields<TIn>(column.Selector)`, served the
  same way (see the `/products/fields` example above).

## Security

A `QueryRequest` comes from a client, so treat everything in it as untrusted. A client controls which fields are
filtered and ordered, the conditions and values, the search text and the page. It doesn't control the source query,
the configured search, the maps, or the options. This section lists what QueryShaper guards against, and what is
still yours to do.

**What QueryShaper guards against.**

| Risk | Guard |
|---|---|
| SQL injection | No SQL text is built. Selectors become expression trees, and only registered functions can be called. Every client value is sent as a query parameter, never spliced into SQL (decision 028). |
| Breaking out of your own filters | `Filter` adds its own `Where`, which the database ANDs with any `Where` already on the source. An `Or` in the request can't widen a scope you applied first. |
| A selector that crashes the process | `SelectorLimits.MaxLength` (2,000 characters) and `MaxDepth` (32) are checked on every parse (PropertySelectors → "Limits"). |
| Huge or deeply nested filter trees | `MaxFilters` (50 nodes, groups included). Checked before any selector is parsed. |
| Long lists, values, searches and orders | `MaxListValues` (100 per list condition), `MaxValueLength` (1,000 characters per value), `MaxSearchLength` (200 characters), `MaxOrders` (10). |
| Returning every row | `MaxPageSize` (100). `Page` always pages, at `DefaultPageSize` when the request has no page. |
| Reports that read whole tables | A table pages its rows or groups like a grid, caps `MaxGroupKeys` (5) and `MaxColumns` (20), and rejects a column that isn't one value per row or per group. |
| Reading members a client shouldn't see | `MemberFilter`. Off by default: see below. |
| A 500 from an order the database can't run | `UnsortableTypes`. Empty by default: fill it from `ProviderUnsortableTypes`. |
| A 500 or wrong rows from a filter the database can't run | `UnsupportedConditions`. Empty by default: fill it from `ProviderUnsupportedConditions`. |

These guards apply only through `IQueryShaper`. The extension methods have none (see
[Two layers](#two-layers-client-requests-and-trusted-code)).

**What is yours to do.**

- **Scope the source before shaping it.** Row-level access (tenant, owner, soft delete) belongs on the source:
  `shaper.Page(db.Orders.Where(o => o.TenantId == tenant), request)`. QueryShaper has no notion of who is
  asking.
- **A scoped source doesn't scope its navigations.** The `Where` limits the root rows only. A client can walk from
  an in-scope row to rows outside the scope and filter, order or aggregate over them. With
  `db.Products.Where(p => p.VendorId == me)`, a vendor can still reach every vendor's products in the same category:
  `Category.Products.Price|Average()` is the competitors' average price, and from an order,
  `Customer.Orders.Subtotal|Sum()` is what a shared customer spent with every vendor. Ordering by such a value
  leaks it without returning it. EF Core's global query filters (`HasQueryFilter`) do apply inside navigations, so a
  tenant filter defined there closes this. Otherwise, hide every navigation that leads out of the scope with the
  `MemberFilter` (`MemberFilter.All.Hide<Category>(c => c.Products)`, or an `Only<T>` allow-list that leaves it out), so a request that names
  one is rejected like a missing member, also when reached through another navigation
  (`OrderLines.Product.Category.Products`).
- **Hide sensitive members with a `MemberFilter`.** The default, `MemberFilter.All`, lets a client name **every
  public property reachable from the source**, through navigations too (`Customer.PasswordHash`). Leaving a
  property out of the output DTO doesn't protect it. A filter or an order reveals values without returning them:
  `PasswordHash` `StartsWith` `"a"`, then `"ab"`, and so on, recovers the value one character at a time, and the
  order of the results leaks it too. Hide such members with `Hide<T>`, `Only<T>` or `MemberRules<T>`, and set
  `QueryShaperOptions.MemberFilter`. An allow-list (`Only<T>`) is safer than a deny-list for entities that grow.
  When what a client may see depends on who it is, add a filter per request with `IQueryShaperFactory` (see
  [A member filter per request](#a-member-filter-per-request)).
- **The configured search looks only in the lookups the filter allows** (decision 060). With
  `ConfigureSearch<Customer>(["Name", "Email"])` and `Email` hidden from vendors, a vendor's search looks in `Name`
  only, so searching for `"mike@example.net"` can't confirm that customer's email, or recover it one character at a
  time like the `StartsWith` attack above. A lookup is hidden when it doesn't parse under the filter, through
  navigations and function arguments too (`Category.Name`, `Notes|Coalesce("")`). If every lookup is hidden, a
  non-blank search is a `QueryRequestException` at `search` ("Searching Customer isn't allowed.") and `DescribeFields`
  reports `Searchable = false`.
- **A search written as an expression isn't checked.** `ConfigureSearch<T>((c, s) => …)` can read anything, so the
  shaper can't tell what it reveals; prefer lookups. The `WhereSearch` extensions are for trusted code and
  aren't checked either. If a role needs a search over different members than the configured one, apply it yourself
  and clear `Search` from the request:

  ```csharp
  var source = db.Customers.Where(c => c.VendorId == vendorId);
  if (caller.IsVendor)
  {
      // WhereSearch is a trusted-code extension, so it doesn't check MaxSearchLength: check it here.
      if (request.Search?.Length > options.MaxSearchLength)
          return Results.BadRequest(/* "search" */);
      source = source.WhereSearch(["Name", "City"], request.Search);
      request = request with { Search = null };
  }
  return shaper.Page(source, request);
  ```
- **A hidden member looks like a missing one** (decision 047). The client gets "Property 'PasswordHash' was not
  found on type 'Account'.", the same message, position and token as for a name that doesn't exist, and a wrongly
  cased name gets no case hint pointing at a hidden member. The real reason ("… is not allowed.") is the
  `InnerException` of the `SelectorParseException`, so log the exception, but send only `Path` and `Detail` to the
  client.
- **Error messages name your model.** `QueryRequestException` messages are written to be sent to the client, and
  they name types, properties and functions (`Property 'Missing' was not found on type 'Product'.`). If your
  entity names are sensitive, return `Path` and a generic message instead of `Detail`.
- **Bound the request body.** A filter value is capped by `MaxValueLength` (1,000 characters) and a list by
  `MaxListValues`, but the body as a whole only by the server: set its request size limit (Kestrel's
  `MaxRequestBodySize`, 30 MB by default) to what your endpoints need.
- **Limit query cost.** A valid request can still be expensive. Examples are a string condition on an unindexed
  column, an aggregate over a collection navigation (`Orders.Total|Sum()`, a correlated subquery) or a
  function that stops the database from using an index. The member filter doesn't cover functions. Set a command
  timeout on the database (`CommandTimeout`), and add rate limiting for public endpoints.
- **Custom functions are callable by every client.** `SelectorRegistry.RegisterAssembly` registers functions
  globally, so any function you register can be used in any request. Register only functions that are safe to run
  on client input.
- **Map the error types.** `QueryRequestException` and `JsonException` (from binding) are client errors (400).
  `InvalidOperationException` (for example, a search on a type with none configured) is a server bug: let it be a
  500.

## What the libraries leave to you

QueryShaper turns a request into a query and guards what the request can reach; it isn't a host, a store or an
authorization system. What it leaves to the app, beyond the security list above:

| Yours | Why it isn't the library's |
|---|---|
| **HTTP.** Turn `QueryRequestException` and `SelectorParseException` into a 400 (`ProblemDetails`, say), with the exception's `Path` and `Detail` (see "Map the error types" above). | Hosting. The exception already carries the path into the request. |
| **Who's asking.** Scope each source to the caller (tenant, owner) in its query or `AddSource` factory, and pick a member filter per role with `IQueryShaperFactory`. | QueryShaper has no notion of a user (see [Security](#security)). |
| **Saved reports.** Store them, and check one again with `Validate` when it's loaded: the model or the options may have changed since it was saved. | Persistence. |
| **Uploads.** Store and parse files, and hand their rows over through your `AddRowSets` resolver. | Storage and file formats. |
| **Export and caching.** CSV or Excel output, caching descriptions or results. | Output and hosting. |
| **Endpoint contracts.** "This endpoint needs a `groupBy`", "this one never pages past 10": one `if` before calling the shaper. | A one-line check isn't worth an option (decision 087). |
| **Client types.** TypeScript (or other) types for the request and the result. | The libraries are plain C#; the JSON shape is documented here. |
| **Time, rate and size.** A command timeout on the database (EF's `CommandTimeout`), rate limiting (ASP.NET's `AddRateLimiter`), and a request body limit (Kestrel's `MaxRequestBodySize`). | They're the host's and EF's settings; the libraries cap what one request asks for, not how long it runs or how often it comes. |

## Building blocks

| Feature | Entry point | Input model |
|---|---|---|
| Logic filters | `query.Where(nodes)` | `FilterNode` = `ConditionNode { Field, Condition, Value }` or `GroupNode { Filters[] }`, both with `Connector` |
| Base (global) search | `query.WhereSearch(searchValue, config)` or `WhereSearch(lookups, value)` | configured with `ConfigureSearch<T>(…)` |
| Combined | `query.WhereSearch(lookups, searchValue).Where(nodes)` | |
| Ordering | `query.OrderBy(orderParameters)` | `OrderParameters(string Field, OrderDirection Direction = Ascending)` |
| Pagination | `query.Paginate(page, size)` or `Paginate(PageRequest)` (sync, core) / `query.PaginateAsync(…, ct)` (from `Steverzag.QueryShaper.EntityFrameworkCore`) | returns `PaginatedList<T>` (see [Pagination](#pagination)) |
| Grouping / aggregation | `query.GroupBy(keys).Having(filters).SelectValues(aggregates)` | `GroupByKeys`, `SelectResult` |
| Mapping | `query.Map<TIn, TOut>(mapper)` | `AddMap<TIn,TOut>(m => m.ForMember(d => d.X, "Selector"))` |

`FilterCondition` values: `Equals`, `NotEquals`, `GreaterThan(OrEqual)`, `LessThan(OrEqual)`,
`StartsWith`, `DoesNotStartWith`, `EndsWith`, `DoesNotEndWith`, `IsEmpty`, `IsNotEmpty`, `In`, `NotIn`,
`Contains`, `DoesNotContain`, `ContainsAny`, `DoesNotContainAny`, `ContainsAll`, `DoesNotContainAll`.

## Combining filters

Each `FilterNode` carries a `Connector` (`And` / `Or`) that says how it joins **everything
before it**:

- **Strictly left to right, with no precedence.** `A`, `Or B`, `And C` means `(A or B) and C`, not
  `A or (B and C)` as in SQL or C#. The first node's connector is ignored.
- **A node is a condition or a group** (decision 011). `FilterNode` is abstract, and its only two kinds are
  `ConditionNode` (one test on a field) and `GroupNode` (parentheses). A group has no field, condition or value
  of its own, so decision 009.5 holds by construction.
- **Groups are parentheses.** A `GroupNode`'s children combine with the same rules, and its own connector joins the
  whole group to what came before. Groups nest to any depth. To get `A or (B and C)`, write
  `A`, `Or GroupNode [B, And C]`.
- **Invariants are checked when a node is built**, also through `with`. A group needs at least one child and no
  `null` children (`ArgumentException`), and it copies the list it is given. A condition needs a
  `Field` (`ArgumentNullException`).
- An empty list leaves the query unchanged; a `null` list throws `ArgumentNullException`, and a `null` node in
  the list throws `ArgumentException`.

These rules are pinned by `tests/Steverzag.QueryShaper.Tests/Filtering/FilterNodeLogicTests.cs`.

## Condition fields

A selector can be a condition (PropertySelectors decision 079): `Price > Cost`, `Status == "Active" && Reviews|Count()
> 2`, `ShippedAt == null`. It's a `bool` field like any other, so a request can filter by it (`Equals true`), order by
it, group by it, and a map can fill a `bool` column from it (`ForMember(d => d.IsProfitable, "Price > Cost")`). Its
operands are still selectors, so the member filter and `SelectorLimits` apply to them, and its literals reach SQL as
parameters, like filter values.

**When to use which.** The `FilterNode` tree and condition fields overlap; they serve different needs:

| Use the `FilterNode` tree when | Use a condition field when |
|---|---|
| a user picks a field, an operator and a value in a filter UI | the test compares two fields (`Price > Cost`) or computed values (`Price * 1.21m > Cost + 5`) |
| the value comes from the user: it travels as a typed `FilterValue`, checked against the field and converted (decision 008) | the condition is part of what a column or a group means: a flag in a map, a bucket in `groupBy`, a custom sort (`Status == "Open"` first) |
| you need what conditions don't have: `Contains`, `StartsWith`, `In`, `IsEmpty`, collection conditions, `[Flags]` tests | the whole test is fixed text a client stores and sends back, such as a saved view |
| the server should describe the choices (`FieldDescription.Conditions`) | |

Prefer the tree for anything a user types a value into: the value stays out of the selector text, so it can't change
what the selector reaches, and its errors point at `filters[i].value`. A filter on a condition field is still a
`ConditionNode`, so both combine in one request: `{ field: "Price > Cost", condition: "Equals", value: true }` next to
`{ field: "Name", condition: "Contains", value: "rake" }`.

Two semantics to know: and/or in a condition follow C#'s precedence (`&&` before `||`), while the tree combines
strictly left to right ([Combining filters](#combining-filters)); and a nullable operand compares as in C#
(`Rating > 3` is false when `Rating` is null, `OptionalStatus != "Active"` is true when it's null), which matches the
tree's `NotEquals` on a nullable field.

## Filter values

A `ConditionNode.Value` (a `FilterValue`) is converted to the property's type when the filter is built (decision 008). Every
rejection below happens before the query runs.

**Which conditions each type accepts** (decision 054). `FilterConditions.For(type)` answers it in code, from the same
rules the filter builder uses (a test checks the two agree for every type and condition), so a UI can offer only the
conditions that work. The type is the one the field's selector produces: `double?` for `Reviews.Stars|Average()`.

| Field type | Conditions |
|---|---|
| `string` | `Equals`, `NotEquals`, `StartsWith`, `DoesNotStartWith`, `EndsWith`, `DoesNotEndWith`, `Contains`, `DoesNotContain`, `IsEmpty`, `IsNotEmpty`, `In`, `NotIn` |
| `byte`, `short`, `int`, `long`, `float`, `double`, `decimal` (and nullable) | `Equals`, `NotEquals`, the four comparisons, `IsEmpty`, `IsNotEmpty`, `In`, `NotIn` |
| `DateTime`, `DateOnly`, `TimeOnly`, `DateTimeOffset` | `Equals`, `NotEquals`, the four comparisons, `In`, `NotIn`; `IsEmpty` / `IsNotEmpty` on the nullable form only |
| `Guid`, `bool`, an enum | `Equals`, `NotEquals`, `In`, `NotIn`; `IsEmpty` / `IsNotEmpty` on the nullable form only |
| `sbyte`, `ushort`, `uint`, `ulong`, `char`, `TimeSpan` (and nullable) | `In`, `NotIn` |
| a collection of scalars (`List<int>`, `Guid[]`, …) | `IsEmpty`, `IsNotEmpty`, `ContainsAny`, `DoesNotContainAny`, `ContainsAll`, `DoesNotContainAll`; with `string` elements also `Contains`, `DoesNotContain` |
| an entity, or a collection of entities | `IsEmpty`, `IsNotEmpty` |

It says what the library builds, not what every database runs: on SQLite a `DateTimeOffset` comparison builds but
fails when the query runs (see `DateTimeOffset` below). `MappedMember.Conditions` gives the same list for a mapped
column (see "Describing a map"). `DescribeFields` and `DescribeColumns` list the same conditions without the
shaper's `UnsupportedConditions`.

**Numbers.** Single values and lists (`In`, `NotIn`, `ContainsAny`, `ContainsAll`) follow the same rules
(decision 013):
- Any number converts to the property's type if it fits: `50L` or `50.0` for an `int`, `1` for a `double` or `decimal`.
- A fractional part, NaN, infinity or an out-of-range value for an integer property throws
  `FilterConditionAndValueNotSupportedException`. The value is never truncated or wrapped.
- A value too large for a `float` or `decimal` property throws the same exception.
- A non-number (a numeric string, `bool`, a number for a `char` property) throws `InvalidCastException`.

**Enums.** Single values and lists follow the same rules:
- Accepted: the underlying number, a member name (case-sensitive), a numeric string, or, for a `[Flags]` enum,
  comma-separated names (`"Waterproof, Cordless"`).
- An undefined value or an unknown name throws `FilterConditionAndValueNotSupportedException`. A `[Flags]` enum accepts
  any combination of declared bits, including 0.
- Other kinds of values (`bool`, `double`, `Guid`, …) throw `FilterConditionAndValueNotSupportedException`.

**Text for dates, times, `Guid` and `char`** (decision 041.4). JSON has no date type, so a string value is converted
to the property's type when the filter is built, for single values and list elements alike. Parsing is strict and
culture-invariant:

| Property | Accepted text |
|---|---|
| `DateTime` | `2026-11-27`, `2026-11-27T14:30`, `…T14:30:00`, `…T14:30:00.1234567`. With `Z` or an offset (`+02:00`), the value is converted to UTC. Without one, it's taken as written. |
| `DateTimeOffset` | the same, and `Z` or an offset is required |
| `DateOnly` | `2026-11-27` |
| `TimeOnly` | `14:30`, `14:30:00`, `14:30:00.1234567` (24-hour) |
| `TimeSpan` | `[-][d.]hh:mm:ss[.fffffff]`: `01:30:00`, `2.01:30:00` |
| `Guid` | any format `Guid.TryParse` accepts |
| `char` | exactly one character |

Anything else (`15/03/2024`, a space instead of `T`, `9:30`, `24:00`) throws
`FilterConditionAndValueNotSupportedException` naming the field and the expected format. A value typed in code
(`DateTime`, …) is used as before. `TimeSpan` and `char` have no single-value filter branch yet, so for them this
only applies inside lists (`In`, `NotIn`, the collection conditions).

**`DateTimeOffset`** takes the same conditions as `DateTime`: the comparisons, `Equals`, `NotEquals`, and on
`DateTimeOffset?` also `IsEmpty` / `IsNotEmpty`. Values compare as instants, so `2026-11-01T00:00:00Z` and
`2026-11-01T02:00:00+02:00` give the same rows. The value is converted to UTC before it is sent, because Npgsql
accepts only UTC for `timestamptz`. Per provider:

| Provider | Comparisons (`GreaterThan`, …) | `Equals` / `NotEquals` |
|---|---|---|
| SQL Server, PostgreSQL | yes | yes, as instants |
| SQLite | no: EF Core throws `InvalidOperationException` when the query runs | compares the stored text, so it only matches rows stored at UTC |

On SQLite, `ProviderUnsupportedConditions.Sqlite` turns both into a 400 at `filters[i].condition`. `In`, `NotIn`, `IsEmpty` and `IsNotEmpty` run correctly there.

**A missing value** (`Value = null`, or a `FilterValue` that holds null) works only with `IsEmpty` and
`IsNotEmpty`. With `Equals`, `NotEquals` or a comparison it throws `FilterConditionAndValueNotSupportedException`,
for every property type and also on nullable properties (decision 013). To match nulls, use `IsEmpty`. A missing
value is never read as 0 or `false`. A non-nullable enum also rejects `IsEmpty`, because it has no empty state.

**Nulls in lists.** A list may contain `null` when the property is nullable (`int?`). `NotIn` counts rows whose value
is null as "not in" the list. A `null` in the list for a non-nullable property throws
`FilterConditionAndValueNotSupportedException`.

**List conditions.**
- `In`/`NotIn` and the collection conditions work on scalar types (numbers, `string`, `char`, `bool`, `Guid`, dates,
  enums, and their nullable forms). On entities or nested collections they throw `FilterNotSupportedException`.
- An empty list throws `ArgumentException`.

**Values are SQL parameters** (decision 028). A filter value, a value list and the base search text reach the
database as parameters (`@Value`), not as literals. So the same filter with another value reuses the query EF
Core already compiled. EF Core 10 sends a list as one parameter per value (`IN (@Value1, @Value2)`). Two
exceptions: lists of `TimeOnly` and `DateTimeOffset` are
inlined, because EF Core's SQLite provider compares those JSON elements in the wrong text format; a list of `TimeSpan`
is one scalar parameter per value (`x = @p0 OR x = @p1 …`), since it has the same JSON problem and Npgsql writes a
negative inlined interval wrongly (decision 072).

## What "empty" means

`IsEmpty` / `IsNotEmpty` test for "no meaningful value", not just for null (decision 008):

| Property type | `IsEmpty` matches |
|---|---|
| `string` | null or `""` |
| number (`int`, `decimal`, …) | 0 |
| nullable number (`int?`, …) | null or 0 |
| other nullable types (`Guid?`, `bool?`, dates, enums) | null |
| collection | no elements |
| reference navigation (an entity, such as `Order.Shipment`) | null: there is no related row |

For non-nullable `Guid`, `bool`, date and enum properties, `IsEmpty` is not supported and throws. A reference
navigation supports only `IsEmpty` / `IsNotEmpty`; any other condition throws `FilterNotSupportedException`.

## Base search

`WhereSearch(value, configuration)` applies the search configured for `T` (`ConfigureSearch<T>(…)` or
`BaseSearchConfiguration.Configure<T>(…)`). The configuration is required: inject the `IBaseSearchConfiguration`
that `AddQueryShaper` registers. There is no ambient fallback (decision 038).

- A blank value (`null`, `""`, whitespace) leaves the query unchanged, even for a type with no search configured.
- A non-blank value on a type with no search configured throws `InvalidOperationException` (decision 010), before
  the query runs. It used to return every row, which hid the missing configuration.
- A `null` configuration throws `ArgumentNullException`.

`WhereSearch(lookups, value)` builds the search from the given lookups instead and needs no configuration.

These extensions don't check the lookups against a `MemberFilter`, so search only members every caller may see.
Through `IQueryShaper`, a search configured from lookups skips the ones its filter hides (see [Security](#security)).

**Case is ignored by default** (decision 050). A lookup matches when it contains the text as written, or when its
lowercase form contains the text's: `Name.Contains(s) || Name.ToLower().Contains(s.ToLowerInvariant())`. Pass
`caseSensitive: true` to `ConfigureSearch<T>(lookups, …)`, `Configure<T>(lookups, …)` or `WhereSearch(lookups, value, …)`
to match only the text as written. A search written as an expression compares as its author wrote it. The database
lowercases the column, so what folds depends on the provider:

| | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| ASCII letters (`phone` finds "Phone") | folded | folded | folded |
| Other letters (`ángel` finds "Ángel") | **not folded**: SQLite's `lower()` is ASCII-only. The text as written still matches. | folded | folded |
| `caseSensitive: true` | compares case | **still ignores case** under the default `_CI_` collation | compares case |

Measured on EF Core 10 with SQLite, SQL Server 2022 and PostgreSQL 17 (`SearchCaseProviderTests`).

**Accents are compared by default; ignoring them is opt-in** (decision 067). Pass `ignoreAccents: true` to the
three-argument overloads, so `jose` finds "José", `muller` "Müller" and `lodz` "Łódź":

```csharp
b.ConfigureSearch<Customer>(["Name", "City"], caseSensitive: false, ignoreAccents: true);
query.WhereSearch(["Name", "City"], "jose", caseSensitive: false, ignoreAccents: true);
```

Each lookup and the text are wrapped in `SearchText.FoldAccents`, and the case rule above applies on top. In memory
it drops combining marks and replaces the Latin letters that don't decompose (`ß`→`ss`, `æ`→`ae`, `œ`→`oe`, `ø`, `ł`,
`đ`, `ð`, `þ`→`th`, `ħ`, `ŧ`, `ı`). On EF Core, register the add-on's interceptor:

```csharp
options.UseNpgsql(connectionString).UseAccentInsensitiveSearch();
```

| | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| Without `UseAccentInsensitiveSearch()` | **no**: "could not be translated" | **no** | **no** |
| With it, the column becomes | **no**: `NotSupportedException` | `x COLLATE Latin1_General_100_CS_AI` | `unaccent(x)`; needs `CREATE EXTENSION unaccent` (or `HasPostgresExtension("unaccent")`) |
| `ł`, `ø`, `ß` (`lodz` finds "Łódź", `strasse` "Straße") | | folded | folded |
| `caseSensitive: true` | | **compares case**, unlike the table above, since the collation is `_CS_` | compares case |

Measured on EF Core 10 (`AccentSearchProviderTests`). EF evaluates `FoldAccents` on the search text in .NET before the
query is sent, so only the column is folded in SQL; the .NET replacements match `unaccent`'s so both sides agree. A
search written as an expression can call `SearchText.FoldAccents` too, and the interceptor rewrites it the same way.
An index on the column isn't used, as for any `LIKE '%x%'`. Register the interceptor for every context of a type, as
EF caches a query by its original expression.

**Lookups must be strings** (decision 040). Each lookup is a selector whose type must be `string`; anything else
(`int`, `DateTime`, `Guid`, an enum, a collection such as `List<string>`) throws `ArgumentException`:
"Search lookups must be strings: 'Quantity' is int on Product." A selector that produces a string is fine
(`Description|Coalesce("")`, `Name|ToLower()`). Non-strings used to be searched through `ToString()`,
whose text depends on the provider (a date reads differently on SQLite, SQL Server and in memory), so a search
could silently match nothing.

- A configured search (`ConfigureSearch<T>`, `BaseSearchConfiguration.Configure<T>`) checks its lookups when it's
  configured, so `AddQueryShaper` fails at startup.
- Ad-hoc lookups are checked when the search is built, which is skipped for a blank value or an empty lookup list.
- A search written as an expression (`Configure<T>((x, s) => …)`) isn't checked: what it does is up to its author.

## Pagination

`Paginate(page, size)` and `PaginateAsync(page, size, ct)` run two queries: a count, then the page's rows. Order the
query first, or the pages are not deterministic. Both return a `PaginatedList<T>`: a read-only `IReadOnlyList<T>` of
the page's items (`Count` is the number on this page), plus:

| Property | Means |
|---|---|
| `PageIndex` | the requested page, 1-based |
| `PageSize` | the requested size (the last page may hold fewer items) |
| `TotalCount` | the number of rows in the whole (filtered) source |
| `TotalPages` | `ceil(TotalCount / PageSize)`; 0 for an empty source |
| `HasPreviousPage` / `HasNextPage` | `PageIndex > 1` / `PageIndex < TotalPages` |

Arguments are checked before any query runs (decision 009). A page or size below 1 throws
`ArgumentOutOfRangeException`, and a `null` source throws `ArgumentNullException`. A page after the last one is
**not** an error: it comes back empty, with the real `TotalCount` and `TotalPages`, so a client can tell where the
data ends. That includes pages so far out that the offset doesn't fit in an `int`, where the row query is skipped.

The page can't be changed after it's built (decision 012), so its items always agree with `TotalCount` and
`TotalPages`. Because it is a collection, System.Text.Json serializes it as a plain JSON array of the items, without
the paging properties. To send those to a client, wrap the page in your own response type:

```csharp
var page = await query.PaginateAsync(request.Page, request.Size, ct);
return new { items = page, page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages };
```

### Default order

Pages need a stable order: without `ORDER BY`, SQL can return rows in any order, so a row can repeat or go missing
between pages. Rows that tie on the request's order (many products in one category) have the same problem. So
`IQueryShaper` gives every type an order to page by (decision 051):

1. **The request's `order`**, validated as usual,
2. **then a tie-breaker**, added last: the default configured with `ConfigureDefaultOrder<T>`, or, when none is, the
   fallback passed to `ForPaging`. The EF add-on's `PageAsync` passes the entity's primary key. An entry the
   request already orders by isn't repeated.

With no request `order`, a source the caller already ordered (`db.Products.OrderBy(p => p.Name)`) keeps its order;
otherwise the tie-breaker alone orders it. A request's `order` replaces the caller's.

```csharp
b.ConfigureDefaultOrder<Product>([new("CreatedAt", OrderDirection.Descending), new("Id")]);
```

- End a default with a unique key, such as `Id`, so no two rows tie.
- It's server configuration: the `MemberFilter` and `MaxOrders` don't apply to it, and its fields are checked at
  startup (`ArgumentException` from `AddQueryShaper`). Configuring a type again replaces its default.
- `Query` and `Order` use the default too, but not the fallback, and leave a query with nothing to order by
  unordered, since they don't page.

**When nothing orders the rows**, `Page`, `PageAsync` and `ForPaging` throw `InvalidOperationException`:
"Product can't be paged in a stable order: the request has no 'order', the source isn't ordered, and no default order
is configured. Configure one with `ConfigureDefaultOrder<Product>(…)`, or order the source." It's a server error, like a
search with no configuration. It happens only with no request order, an unordered source, no default, and no key:

- the core's sync `Page`, which can't see EF's model (006), so configure a default for each type it pages;
- `PageAsync` on a keyless entity, a key with a shadow property, or a source projected to another type
  (`db.Orders.Select(o => o.Customer)`).

### Cursor paging

Paging by number (`Skip`/`Take`) reads and discards every earlier row on a deep page, and when rows are added or
removed between calls, a client sees a row twice or misses one. Paging by cursor (keyset) starts each page right
after the last row of the previous one, by comparing the order values, so an index takes the database straight there
and the pages don't shift (decision 081). Use it for infinite scroll, feeds, exports and syncs; keep page numbers for
grids that jump to "page 7 of 40". The mode is the endpoint's choice, by the method it calls:

```csharp
app.MapPost("/feed", (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.CursorPageAsync<Post, PostDto>(db.Posts, request, ct));
```

```json
{ "filters": [ … ], "order": [ { "field": "CreatedAt", "direction": "Descending" } ], "page": { "size": 20 } }
{ "filters": [ … ], "order": [ { "field": "CreatedAt", "direction": "Descending" } ], "page": { "size": 20, "after": "eyJvIjoi…" } }
```

The response is a `CursorPage<T>`, written as `{ "items": [ … ], "nextCursor": "…", "hasMore": true, "pageSize": 20 }`.
`nextCursor` is null on the last page. There's no total count: not counting is part of what this mode saves. It reads
`size + 1` rows to know whether more follow, in one query.

- **The order ends in a unique key.** Keyset paging skips rows that tie where a page ends, so the order is the
  request's, then the default order, then the key. `CursorPageAsync` adds the primary key unless the order
  already has it. The core's `CursorPage` can't see EF's model, so it needs a default order that ends in a
  unique field (`ConfigureDefaultOrder<T>`), and throws `InvalidOperationException` without one. The source's own
  order is replaced.
- **Nulls** go where `OrderNulls` says, or **last** when it's unset (decision 073 leaves them to the database, but a
  cursor needs to know where they are). A field that can be null is ordered by "is null" first, which a plain index
  doesn't serve; strings count, since their type can't say whether the column allows null.
- **The cursor** is opaque text: the last row's order values and a fingerprint of the order they belong to. The values
  go back to the database as parameters, checked against each field's type. A cursor sent with a different order,
  or under different `OrderNulls`, is a 400 at `page.after`; so is text that isn't a cursor. Filters and search may
  change between calls: the next page starts after the same row, under the new filters.
- **A cursor isn't secret or signed.** It's base64 of JSON, so whoever holds it can read the last row's order values,
  including the default order's and the primary key's, whatever the member filter hides. Editing it only moves where
  the page starts, which a filter could do too. Don't page by cursor over a hidden field whose values are sensitive.
- **The page** has a size and an `after`, never an index: `index` other than 1 is a 400 at `page.index`. An empty
  `after` is the first page. An endpoint that pages by number rejects `after` (a 400 at `page.after`), so a client
  can't mix the modes up.
- **Mapped rows** (`CursorPage<TIn, TOut>`) read the order values next to the mapped row, so the order fields
  needn't be in the DTO. It needs the registered `IMapper` to project with one `Select`, as the built-in `Mapper` does.
- **Computed fields** work (`Reviews|Average()`, a condition, `If(…)`), but no index helps them, so a deep page costs
  more than over a column. Binary values (`byte[]`) can't be compared, so ordering by one is a 400.
- Not yet: a previous page (`before`).

**Tables by cursor.** A table pages by cursor through `CursorTable` (core) or, on EF Core, `CursorTableAsync`, with a
source or on a named source (decision 104):

```csharp
app.MapPost("/reports/scroll", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.WithContext(db).CursorTableAsync(request, ct));   // { columns, rows, nextCursor, hasMore, pageSize }
```

A cursor is for stable paging: no row repeated or skipped when data changes between pages, and one paging style for
an infinite scroll, grouped or not. The cursor carries the order's values, a `field` order's too, not the columns'.

- **Per row:** the request's order, then the default order, then (on EF Core) the primary key.
- **Grouped:** the request's order, then the keys together, which are the unique key. The cursor's condition applies
  to the groups, after `having`. A key that can't be ordered (`UnsortableTypes`) is a 400 at `groupBy[i]`.
- **Joined:** the request's order, then each side's key in join order (its default order, or the primary key on EF
  Core). A side with no key is the same `InvalidOperationException` as a source with none.

An order that can't be compared (binary values) is a 400 at its `order[i]`. Page by number (`Table`, `TableAsync`)
what a cursor doesn't follow, each a 400: a row set or blend (at `dataSource.rowSet`, `.blend`), read whole in memory
and unchanged between pages, so paging by number is already stable; a union, not yet (at `dataSource.union`); and a
column that reads neighbor rows, `Previous` or `Next` (at `columns`), since the rows before the page aren't read.
Other in-memory functions work.

**Trusted code by cursor.** `CursorPaginate` (and `CursorPaginateAsync` in the EF add-on), in
`Steverzag.QueryShaper.Linq`, page a query you built by cursor (decision 105). They take the order themselves, as
`Paginate` takes the page, and apply it; empty values sort last:

```csharp
var page = await db.Orders.Where(o => o.CustomerId == id)
    .CursorPaginateAsync([new("PlacedAt", OrderDirection.Descending), new("Id")], 20, after, ct);
```

The order must end in a unique field, and checking that is your part: no default order is added. A cursor made for
another order is a `QueryRequestException`, since a client sent it. `ForCursor` gives what to read without reading
it, for another provider.

## Empty values in an order

Where rows with an empty (null) value go in an `order` is the database's choice, and the providers differ:

| | `Ascending` | `Descending` |
|---|---|---|
| SQL Server, SQLite, in memory | nulls first | nulls last |
| PostgreSQL | nulls last | **nulls first** |

So the same request can give a different first page on PostgreSQL. A "best rated" list,
`{ "field": "Reviews.Stars|Average()", "direction": "Descending" }`, starts with the products that have no reviews
there, and with the 5-star ones on SQL Server and SQLite.

**`OrderNulls` puts them where the server says, on every provider** (decision 073, Shapely Shop finding N5). It's
configuration, so clients send nothing new:

```csharp
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.OrderNulls = NullsPosition.Last);
```

With that, "best rated" (`Descending`) ends with the unrated products, and an `Ascending` order ends with them too.

- `NullsPosition.First` or `NullsPosition.Last`, whatever the direction. `null`, the default, leaves it to the database
  as before.
- It applies to every order `IQueryShaper` builds: a request's `order`, the default order and its tie-breaker, and a
  table's `order` and key tie-breakers. A factory-created shaper shares it. The trusted-code extensions
  (`OrderBy`) have no options and leave it to the database.
- It's built as a first sort on "is the value null", then the value (`OrderBy(x => x == null).ThenBy(x)`), which every
  provider translates. A value that can't be null is ordered as without it. The type is what counts: a value reached
  through an optional navigation (`Shipment.ShippedAt` on a `DateTimeOffset`) is typed as not null, so it doesn't move
  the rows without a shipment (Shapely Shop finding N4).

Checked on every provider in `NullOrderProviderTests`, `DateTimeOffset` included (SQL Server and PostgreSQL).

For one order that needs the other end, a client can still coalesce its field to a value past that end
(`Reviews.Stars|Average()|Coalesce(0)` puts unrated products after every rating). It needs a value no real row
can have, and a date literal needs a trailing `Z` on PostgreSQL `timestamptz`. A `DateTimeOffset` has its own literal
(Grammar 0.8): `ShippedAt|Coalesce(DateTimeOffset("9999-12-31T00:00:00Z"))` puts the unshipped orders last in an
ascending order. Write it at `Z` there too.

## Grouping and aggregates

These are the trusted-code extensions. For a client's report, use `IQueryShaper.QueryTable` (see
[Tables](#tables-custom-reports)), which checks the request and runs the order and page in the database.

`GroupBy(keys)` groups by 1 to 21 selectors (`GroupByKeys.MaxKeys`). An empty key list, more than 21 keys,
or a `null` key throws `ArgumentException` when the grouping is built, before the query runs (decision 009).
`SelectValues(selectors)` on the grouped query then returns
one `SelectResult` per group, and its selectors resolve against the **group**:

| Selector | Means |
|---|---|
| `Key.GroupKey0`, `Key.GroupKey1`, … | the value of the 1st, 2nd, … grouping key (keys are not returned unless selected) |
| `Count()` | number of rows in the group |
| `Quantity\|Sum()` (also `MIN`, `MAX`, `AVG`) | aggregate of a property over the group's rows |
| `Sum(Quantity * Price)` (also `MIN`, `MAX`, `AVG`) | aggregate of a value computed on each row (decision 063) |
| `Reviews.Stars\|Average()` | aggregate over a nested collection, flattened across the group |

Each `SelectValue.Selector` is the selector text exactly as passed in.

**Every selector must give one value per group.** A row property on its own (`Quantity`, `Category.Name`) is a
collection over the group's rows: it would return the whole column for every group, loaded into memory. So a
selector whose type is a collection (other than `string`) throws `ArgumentException` (`aggregateSelectors`) before
the query runs: "'Quantity' gives one value per row (IEnumerable<int>), not one per group. Aggregate it, for example
'Quantity|Sum()'." The example suggests `SUM` for numbers and `COUNT` for anything else.

The selectors are parsed as `PropertySelector<IGrouping<GroupByKeys, T>>`, so a mistake is caught when the
selector is parsed, and the error points at it in the whole selector: `Key|Missing` gives "Property 'Missing' was
not found on type 'GroupByKeys'." at position 4. A property is looked up on the grouping first (`Key`) and then on
the rows (`Quantity`), so a typo in a row property names the row type: "…'Quantiy' was not found on type
'Product'." (decision 023).

```csharp
var totals = db.Products
    .GroupBy(["Category.Name"])
    .SelectValues(["Key.GroupKey0", "Count()", "Quantity|Sum()"])
    .ToList();
```

**Filtering the groups.** `Having(filters)` keeps the groups that pass, as SQL `HAVING`. It goes between
`GroupBy` and `SelectValues`, and takes the same `FilterNode` lists as `Where`, with fields read on
the group like `SelectValues`'s selectors (`Count()`, `Quantity|Sum()`, `Sum(Quantity * Price)`).
They needn't be selected. A row property that isn't aggregated (`Quantity`) or a key (`Key.GroupKey0`, an `object`)
throws `FilterNotSupportedException`: filter keys on the rows, before grouping. It's the trusted-code form of a
table's `having`, with no member filter and no caps.

```csharp
var busy = db.OrderLines
    .Where([new ConditionNode { Field = "Order.Status", Condition = FilterCondition.Equals, Value = "Delivered" }])
    .GroupBy(["Product.Category.Name"])
    .Having([new ConditionNode { Field = "Count()", Condition = FilterCondition.GreaterThan, Value = 5 }])
    .SelectValues(["Key.GroupKey0", "Sum(Quantity * UnitPrice)"])
    .ToList();
```

## Example

```csharp
var page = await db.Persons
    .Where([
        new ConditionNode { Field = "Phones.PhoneType", Condition = FilterCondition.ContainsAll,
                Value = new List<object> { PhoneType.Home, PhoneType.Work } },
        new GroupNode
        {
            Connector = LogicalConnector.And,
            Filters =
            [
                new ConditionNode { Field = "Phones.Id|" + SelectorDefaults.AvgAggregateFunction,
                        Condition = FilterCondition.GreaterThan, Value = 100 },
                new ConditionNode { Field = "Email", Condition = FilterCondition.IsEmpty,
                        Connector = LogicalConnector.Or },
            ],
        },
    ])
    .OrderBy([new OrderParameters("Name", OrderDirection.Ascending)])
    .PaginateAsync(1, 50);
```

## Configuration

```csharp
public class AppQueryShaperConfig : QueryShaperConfiguration
{
    protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
        .AddMap<AppPerson, PersonDto>(m => m.ForMember(d => d.PhoneCount, "Phones|Count()"))
        .ConfigureSearch<AppPerson>(["Name", "Email", "Address.State"])
        .ConfigureDefaultOrder<AppPerson>([new("Name"), new("Id")]);
}

services.AddQueryShaper<AppQueryShaperConfig>();   // multiple configurations merge into one registry

// For a client request: inject IQueryShaper (see Client requests)
app.MapPost("/people/query", (QueryRequest request, AppDb db, IQueryShaper shaper) =>
{
    var page = shaper.Page<AppPerson, PersonDto>(db.People, request);
    return new { items = page, page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages };
});

// For code-built queries: inject what AddQueryShaper registered and pass it (decision 038)
app.MapGet("/people", (AppDb db, IMapper mapper) => db.People.Map<AppPerson, PersonDto>(mapper));
```

**How a map fills the destination.** Each public property of the destination is filled from its `ForMember`
selector if one is registered. Otherwise it's filled from the source property with the **same name** (case-sensitive,
decision 010), or left at its default. Values are converted when the types differ (e.g. `int` → `long`). Only
properties directly on the destination can be mapped (`d => d.X`, not `d => d.Inner.X`).

**Maps are checked when registered.** A conversion that doesn't exist (e.g. `int` → `string`) throws
`InvalidOperationException`. So does a nullable value into a non-nullable one (`int?` → `int`, or `int?` → `long`),
whether it comes from `ForMember` or the same-name rule (decision 010): make the destination nullable instead.
The reverse (`int` → `int?`) is fine. `MIN`, `MAX` and `AVG` are declared nullable (`Reviews.Stars|Max()` is
`int?`, decision 014), because over an empty collection they are `NULL` in SQL. So the same check rejects mapping
them into a non-nullable destination; a nullable destination receives `null` for a row with an empty collection.

**Describing a map** (decision 053). Filters and orders name **source** selectors, so to sort a `ReviewCount`
column a client sends `Reviews|Count()`, not `ReviewCount`. `IMapper.Describe<TIn, TOut>()` gives a UI that
table straight from the map, so it isn't repeated by hand:

```csharp
app.MapGet("/grids/products/columns", (IMapper mapper) =>
    mapper.Describe<Product, ProductRow>().Members
        .Select(m => new { column = m.Name, field = m.Selector, type = m.SourceValueType.Name }));
// [ { "column": "Id", "field": "Id", "type": "Int32" },
//   { "column": "ReviewCount", "field": "Reviews|Count()", "type": "Int32" }, … ]
```

Each `MappedMember` has the destination `Name`, `Property` and `Type`; the `Selector` text a client can send as a
`field` (a `ForMember` selector written canonically, or the property name for the same-name rule); the
`SourceValueType` that selector produces, which is what a filter on it compares (`int` for an `int` mapped into a
`long`); `MappedBy` (`ForMember` or `SameName`); and `Conditions`, the filter conditions that selector accepts
(`FilterConditions.For(SourceValueType)`, see "Filter values"). A destination property the map leaves at its default
isn't listed. The description is server configuration and isn't member-filtered: a listed selector that reaches a member
hidden from a client is still rejected when that client sends it. A `field` can't name the DTO member itself
(`"field": "ReviewCount"`); that's a possible later addition.

### Possible settings (not implemented)

Ideas for settings, recorded so they're considered as `QueryShaperOptions` grows (decision 041.8). None of them
exist yet.

| Setting | Default | What it would do |
|---|---|---|
| Allow field access in selectors | off | Today selectors read only public properties, in both forms: a public field, a `ValueTuple`'s `Item1`/`Item2` or a struct's public field is "not found" (decided 2026-11-25). Turning it on would let both forms read public fields too, with the declared type taken from the field, the same way in both forms so they can't disagree again. It belongs to PropertySelectors (a global setting like `SelectorLimits`), with QueryShaper exposing it in its configuration. Keep it off by default: EF Core translates mapped properties, so a field would mostly be useful for in-memory queries, and it widens what a client can reach. |

## Math functions per provider

Measured on EF Core 10 with SQLite, SQL Server 2022 and PostgreSQL 17, for every math function on `double`, `float`,
`decimal` and `int` (`MathTranslationProviderTests`, which fails if a provider update changes this):

| | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| `CEILING`, `FLOOR`, `ROUND`, `ROUND(n)`, `TRUNCATE` on a `decimal` | **no**: register `UseDecimalMathAsDouble()` | yes | yes |
| `ROUND(n)` on a `double`, `float` or integer (all build `Math.Round(double, int)`) | yes | yes | **no**: register `UseDoubleRoundingAsDecimal()` |
| every other math function (`SIGN`, `POW`, `SQRT`, `EXP`, `LOG`, trigonometry, `MAX`, `MIN`, and the rest on any type) | yes | yes | yes |

Without the fallback, a query that uses one of the "no" cells fails when it runs with "could not be translated", which
a server reports as a 500. Both fallbacks are EF query interceptors in `Steverzag.QueryShaper.EntityFrameworkCore`.
EF caches a query by its original expression, so register a fallback for every context of a type.

### `ROUND` with digits on PostgreSQL

PostgreSQL has `round(numeric, int)` but no `round(double precision, int)`, so rounding an average
(`Reviews.Stars|Average()|Round(2)`: the average of an `int` is a `double`), a date difference or a
`SQRT` fails there. Register:

```csharp
options.UseNpgsql(connectionString).UseDoubleRoundingAsDecimal();
```

It rewrites `Math.Round(double, digits)` to `(double)Math.Round((decimal)value, digits)` before EF compiles the query,
so PostgreSQL runs `round(x::numeric, 2)::double precision`. It does nothing on other providers, which translate that
overload already. In `numeric`, PostgreSQL rounds a half away from zero: `10.25` to one digit is `10.3`, where .NET
rounds it to even (`10.2`).

### Decimal math on SQLite

`ROUND`, `CEILING`, `FLOOR` and `TRUNCATE` over a `decimal` build .NET's exact `decimal` overloads (decision 024).
SQL Server and PostgreSQL translate them exactly. EF's SQLite provider can't, so a query that uses one fails with
"could not be translated". On SQLite, register the fallback from `Steverzag.QueryShaper.EntityFrameworkCore`:

```csharp
options.UseSqlite(connection).UseDecimalMathAsDouble();
```

It's an EF query interceptor that rewrites those calls to `(decimal)Math.X((double)value)` before EF compiles the
query, so SQLite runs `round(CAST(Price AS REAL), 2)`. Comparisons with the result stay numeric. The rounding itself
happens in `REAL`, so on SQLite it has `double` precision (`0.5015` rounds to `0.501`). Don't register it on other
providers: there it would turn exact SQL into `float` SQL. Ordering by a `decimal` is a separate EF limitation on
SQLite, and the fallback doesn't change it.

## Date differences per provider

`DiffDays`, `DiffHours`, `DiffMinutes`, `DiffSeconds` and `DiffWeeks` build `(end - start).TotalDays` and
friends, and `(end.DayNumber - start.DayNumber)` on a `DateOnly` (decision 065). `DiffMonths` and `DiffYears` are built
from `Year`, `Month`, `Day` and `TimeOfDay`, with a `DateTimeOffset` read through `UtcDateTime` (decision 066).
Measured on EF Core 10 with SQLite, SQL Server 2022 and PostgreSQL 17, with each function filtered and ordered against
the same values computed in memory (`DateDifferenceProviderTests`):

| | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| Weeks to seconds, two `DateTime` | **no**; with `UseDateDifferenceTranslation()`, yes, to about a millisecond | **no**; with the fallback, yes, exact | yes, exact |
| Weeks to seconds, two `DateTimeOffset` | **no**, with or without the fallback | **no**; with the fallback, yes, exact | yes, exact |
| Weeks to seconds, two `DateOnly` | yes (since EF Core 10) | yes (since EF Core 10) | yes |
| Months and years, two `DateTime` | **no**; with the fallback, yes | yes | yes |
| Months and years, two `DateTimeOffset` | **no**, with or without the fallback | **no**; with the fallback, yes (`AT TIME ZONE 'UTC'`) | yes |
| Months and years, two `DateOnly` | yes | yes | yes |
| `Now()` against a column | as `DateTime` | as `DateTime` | **no**: `DateTime.Now` is a `timestamp`, a UTC column a `timestamptz`; use `UtcNow()` |
| `NowOffset()` against a column | **no** (`DateTimeOffset`) | as `DateTimeOffset` | **no**: "Cannot translate DateTimeOffset.Now - use UtcNow."; use `UtcNowOffset()` |

Register the fallback on any provider; it does nothing on PostgreSQL and on providers it doesn't know:

```csharp
options.UseSqlServer(connectionString).UseDateDifferenceTranslation();
```

On SQL Server it rewrites a `DateTime` or `DateTimeOffset` difference to `DATEDIFF(minute, start, end) * 60` plus
`DATEDIFF(microsecond, …)` over the remainder: exact to the microsecond, and without the overflow that
`DATEDIFF(second, …)` hits past 68 years. A `DateOnly` difference becomes `DATEDIFF(day, start, end)`. For months and
years, SQL Server has no `UtcDateTime`, so it reads a `DateTimeOffset`'s parts `AT TIME ZONE 'UTC'`.

On SQLite it rewrites a `DateTime` difference through `Ticks`, which EF reads with `julianday()`, so it's accurate to
about a millisecond, and compares two times of day (for months and years) as ticks since midnight. SQLite stores a
`DateTimeOffset` as text that EF can't do this arithmetic on, so it still fails there, as `DateTimeOffset`
comparisons do (see "Filter values"). A `DateOnly` difference needs no fallback since EF Core 10, which translates
`DayNumber` on every provider.

The rewrites apply to every matching expression in a query, written by a selector or not. EF caches a query by its
original expression, so register the fallback for every context of a type.

Without the fallback, a "no" cell fails when the query runs with "could not be translated", which a server reports as
a 500.

## Status

QueryShaper and the EF Core add-on are in preview: the latest release is `0.15.0-preview` (2026-12-09), with date literal columns and group
keys on every provider and `DateTimeOffset` literals in unions, on `net10.0` and EF Core 10, on top of
`0.14.0-preview`, with the Shapely Lens fixes (tables by cursor, relations across contexts as a 400, describing unions,
row sets and blends, `depth: 0`, the joinable fields, `AddScopedQueryShaper`, async source factories), on top of
`0.13.0-preview`, which makes a field a union branch or blend side doesn't have a 400, with the Shapely Shop fixes against `0.12.0-preview` (a blend
side's `page` message, the casts listed with an overflow) and against `0.11.0-preview` (column types through joins, overflows and all-constant tables), on top
of joins (decision 091), the table request's `dataSource` (decision 092, which breaks the request's JSON) and row sets, blends
and conversions (decision 093), on top of relations between named sources (decision 090), named sources and unions
(decision 089), `Previous(n)` / `Next(n)` and in-memory functions (decision 088) and `Validate` (decision 087), for
PropertySelectors `0.11.0-preview` (Grammar 0.8: the `DateTimeOffset("…")` literal and `ToDateOnly()`). Every feature (client
requests, filtering, base search, ordering, paging, grouping, select, mapping and the descriptions) is covered by
tests on SQLite, and the provider tests run on SQLite, SQL Server and PostgreSQL. The public API was shaped in Phase 4
and is checked against the last release, but as a `0.x` preview it can still change between minor versions; breaking
changes are listed in each package's CHANGELOG. See [ROADMAP.md](ROADMAP.md) for what's next.
