# Configuring your types

Everything the server decides about a type goes in a configuration class: how a request searches it, its default
order, the DTO maps, your own functions, and for a report builder its stores (named sources and relations), row sets and in-memory
functions.

```csharp
public class AppQueryShaperConfig : QueryShaperConfiguration
{
    protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
        .AddMap<Person, PersonDto>(m => m.ForMember(d => d.PhoneCount, "Phones|Count()"))
        .ConfigureSearch<Person>(["Name", "Email", "Address.State"])
        .ConfigureDefaultOrder<Person>([new("Name"), new("Id")]);
}

builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.QueryPreset = SqlitePresets.Default.MappedOnly<AppDb>());
```

Several configurations merge into one: call `AddQueryShaper<T>` once per class. A store is the exception: it's
registered in one place, and [extension methods](report-builder.md#splitting-a-large-store) split it.

## When the checks run

Everything here is checked at startup, so a mistake stops the app instead of failing the first request that hits it:

- **Inside `AddQueryShaper`**: what the configuration alone shows, such as a map that can't convert a value, a search
  lookup that isn't a string, or two sources with one name.
- **When the host starts**, before it serves requests: what needs the final options or the app's services, such as
  invalid options, or a map or default order the preset can't run. `MappedOnly<TDbContext>()` builds the EF model
  here; that runs your `DbContext`'s configuration, not a query.

With no generic host (a `ServiceProvider` you build yourself), the second group runs when `IQueryShaper` or
`IQueryShaperFactory` is first resolved. Resolve one right after building the provider.

## Your own functions

`AddFunction` adds a function written as C# lambdas, one per type
([how to write one](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/guides/custom-functions.md#write-it-as-lambdas)). Every selector this shaper
parses can then call it: in any part of a request, in any store, row set or blend, and in your maps, searches and default
orders. Descriptions and completion list it.

```csharp
public static readonly SelectorFunction RoundAway = SelectorFunction
    .Define("RoundAway", (decimal value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero))
    .Overload((double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero));

b.AddFunction(RoundAway)        // "Total|RoundAway(1)"
 .AddMap<Order, OrderDto>(m => m.ForMember(d => d.Total, "Total|RoundAway(1)"));
```

- **Cover each type a request can pipe into it.** A `double` column, or a piped number such as `2.5|RoundAway(0)`, is a
  `double`: with only the `decimal` overload it's a 400.
- **Add functions first.** Maps, searches and default orders are checked when they're registered, so one that comes before
  its function fails with "Unknown function".
- **Clients can call it**, as they can a built-in. To hide it, use
  [`ExceptFunctions`](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/guides/selector-policies.md#functions-and-operators) in `o.SelectorPolicy`: your maps and
  default orders still can call it, and a search skips a lookup that does. Hidden by a preset, it's hidden from them too.
- **Make it safe for any value.** In a row set or a blend, an exception the lambda throws is a server error, except
  rounding digits out of range, which are a 400 at the column.

### When a database needs something else

A lambda runs in SQL only if EF Core translates it, and nothing checks that at startup: a filter that calls one it can't
translate fails when the query runs. Where a database can't run it, or runs it differently, override it in the preset:

```csharp
b.Store((AppDb db) => db,
    SqlServerPresets.Default
        .OverrideFunction(RoundAway, (decimal value, int digits) => Math.Round(value, digits))
        .OverrideFunction(RoundAway, (double value, int digits) => Math.Round(value, digits)),
    s => …);
```

- With no override, the function's own lambda is used, so write one only where it's needed. The app-wide
  `o.QueryPreset` takes overrides too.
- It applies to that preset's database only. In memory, and in a call that reads no row, the function's own lambda runs.
- An override can use what EF Core translates, `EF.Functions` included. A SQL function EF Core doesn't know must be mapped in
  your `DbContext`.
- Overriding a function that wasn't added stops the app at startup.

For half away from zero on the three databases:

| Database | `decimal` | `double` |
|---|---|---|
| SQL Server | `Math.Round(value, digits)` | `Math.Round(value, digits)` |
| PostgreSQL | `Math.Round(value, digits)` | `(double)Math.Round((decimal)value, digits)` |
| SQLite | `(decimal)Math.Round((double)value, digits)` | `Math.Round(value, digits)` |

## Maps

A map turns a row into the DTO you return, in the query, so only the columns the DTO needs are read.

- Each public property of the DTO is filled from its `ForMember` selector, or from the source property with the
  **same name** (case-sensitive), or left at its default. Only properties directly on the DTO can be mapped
  (`d => d.X`, not `d => d.Inner.X`).
- Values are converted when the types differ (`int` → `long`). A conversion that doesn't exist (`int` → `string`)
  throws at startup, and so does a nullable value into a non-nullable one (`int?` → `int`): make the DTO property
  nullable. `Min`, `Max` and `Average` are nullable, since over an empty collection they're `NULL` in SQL.
- A `ForMember` selector is any [selector](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/grammar.md): `"Reviews|Count()"`,
  `"FirstName + \" \" + LastName"`, `"Reviews.Stars|Average()|Round(1)"`.
- A map is server configuration, so the caller's policy doesn't filter it: map each role to its own DTO to drop a
  member from the output.
- The preset does apply, as to a client's selectors: a map's selectors get the database's versions of the built-ins
  (`Round` runs in the SQL), and one that reads a member or function the preset hides stops the shaper at startup. A
  `[NotMapped]` property under `MappedOnly` is such a member: write its computation as the selector instead. See
  [providers](../reference/providers.md#what-the-preset-covers).
- Filters and orders name **source** selectors, not DTO properties. `IMapper.Describe<TIn, TOut>()` and
  `DescribeColumns` give a UI the selector behind each column; see [describing fields](describing-fields.md).

Code that maps a query it built itself injects `IMapper`, which `AddQueryShaper` registers:

```csharp
app.MapGet("/people", (AppDb db, IMapper mapper) => db.People.Map<Person, PersonDto>(mapper));
```

### Which preset a map uses

A map belongs to no store. It's built under the preset of the query it's in, so one map can serve several databases, each with its own
version of a function:

```csharp
b.AddFunction(RoundAway)
 .AddMap<Product, ProductRow>(m => m.ForMember(r => r.Price, "Price|RoundAway(1)"))
 .Store("Shop",  (ShopDb db) => db,  shopPreset,  s => …)    // each preset overrides RoundAway for its database
 .Store("Sales", (SalesDb db) => db, salesPreset, s => …);
```

| Call | Preset |
|---|---|
| `shaper.InStore("Shop").Map<Product, ProductRow>(…)` | the store's |
| `shaper.WithContext(shopDb).Map<Product, ProductRow>(…)` | the store's, when `ShopDb` is the database of exactly one store |
| `shaper.WithContext(reports).Map<Product, ProductRow>(…)`, a context that holds several databases | `o.QueryPreset`; add `InStore` to pick one |
| `shaper.Map<Product, ProductRow>(…)` | `o.QueryPreset` |
| `IMapper` | `o.QueryPreset`, always |
| any of them on the shaper, over a list in memory | none: a function's own lambda runs |

- With no override in that preset, the function's own lambda is used.
- `InStore` needs no bound context to map, so it's the direct way to say which preset.
- `IMapper` can't know which database you read. With several, map with the shaper, in the store.
- Under the wrong preset, the query fails if it uses something the database doesn't have, or EF Core computes the member in .NET
  after reading the row.

## Search

`ConfigureSearch<T>(lookups)` says where a request's `search` looks for `T`. A client can't choose the lookups.

```csharp
b.ConfigureSearch<Customer>(["Name", "City", "Notes|Coalesce(\"\")"]);
b.ConfigureSearch<Customer>(["Name", "City"], caseSensitive: false, ignoreAccents: true);
```

- **Lookups must be strings.** Each is a selector whose type is `string`; anything else (`int`, a date, a list) throws
  at startup: "Search lookups must be strings: 'Quantity' is int on Product." A selector that produces a string is
  fine (`Description|Coalesce("")`). Searching a number through its text would depend on the database.
- **Case** is ignored by default; `caseSensitive: true` matches only the text as written. **Accents** are compared by
  default; `ignoreAccents: true` folds them through the preset, and fails at startup on a preset that can't (SQLite).
  What each database folds is in [providers](../reference/providers.md#search).
- **The caller's policy applies.** A search looks only in the lookups the caller may name, so a hidden `Email` can't be
  recovered by searching for it. If every lookup is hidden, a search is a 400 at `search`.
- **A search written as an expression** (`ConfigureSearch<T>((c, s) => …)`) can do anything, so the shaper can't
  check what it reveals. Prefer lookups.
- A type with no search configured refuses a non-blank `search`: a 400 at `search`, whose inner exception says how to configure one. A
  blank search does nothing. `Searchable` in a source's description tells a UI whether to offer a search.

## Default order

`ConfigureDefaultOrder<T>(order)` orders the rows of `T` when the request doesn't, and breaks ties when it does. End it
with a unique key. See [ordering and paging](../concepts/ordering-and-paging.md).

```csharp
b.ConfigureDefaultOrder<Product>([new("CreatedAt", OrderDirection.Descending), new("Id")]);
```

On EF Core the primary key breaks ties without one, so a default order is for the order you want, not for stability.
Like a map, a default order is parsed under the preset and checked at startup.

## Report builder

The rest of the builder serves [the report builder](report-builder.md):

| Method | Registers |
|---|---|
| `Store(database, preset, s => …)` | a [store](report-builder.md#stores): one database's sources and relations, under its preset |
| `s.AddSource(name, factory)` | in a store, a [named source](report-builder.md#named-sources) a request may read, with its row restrictions |
| `s.AddRelationMany`, `s.AddRelationOne` | in a store, [relations](report-builder.md#relations) between its rows |
| `AddRowSets(resolver)` | [row sets](report-builder.md#row-sets): text rows the app hands over by key |
| `AddInMemoryFunction`, `AddInMemoryFunctions` | [in-memory functions](report-builder.md#in-memory-functions) for table columns |

## Options

Limits and rules that apply to every request are `QueryShaperOptions`, set in `AddQueryShaper(o => …)`; see
[options and limits](../reference/options-and-limits.md). What the database can run is `o.QueryPreset`,
or the store's preset in a store ([providers](../reference/providers.md)); what clients may name is `o.SelectorPolicy`.

They combine as an intersection, in no order: a client's selector must pass the preset, `o.SelectorPolicy`, and, for a
shaper from `IQueryShaperFactory.Create(policy)`, that caller's policy too ([rules per caller](rules-per-caller.md)).
Each can only hide more, so a per-caller policy never brings back what the preset or `o.SelectorPolicy` hides. The
preset's versions of built-ins (`Round`, date differences) and its overrides of your functions apply under all of them. Selectors your own code writes
(maps, default orders) get the preset and your functions only ([what the preset covers](../reference/providers.md#what-the-preset-covers)).
`shaper.Policy` is your rules with `o.QueryPreset`, or with the [current store's](report-builder.md#a-query-of-your-own-in-a-store)
preset: for what a named source accepts, read its description's `Functions`.
