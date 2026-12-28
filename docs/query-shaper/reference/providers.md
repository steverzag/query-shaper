# Providers and presets

QueryShaper builds LINQ expressions; EF Core's provider turns them into SQL. Not every database runs every expression
the same way, so each provider package ships a **preset**, a `QueryPreset` that says what its database can run:

| Package | Preset |
|---|---|
| `Steverzag.QueryShaper.EntityFrameworkCore.Sqlite` | `SqlitePresets.Default` |
| `Steverzag.QueryShaper.EntityFrameworkCore.SqlServer` | `SqlServerPresets.Default` |
| `Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql` | `PostgreSqlPresets.Default` |

```csharp
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.QueryPreset = SqlServerPresets.Default.MappedOnly<AppDb>());
```

With a preset, **a request either runs right or is a 400** that says why. Without one, a request that needs something
the database can't do fails when the query runs (a 500) or, in a few cases, returns the wrong rows.

Everything on this page was measured on EF Core 10 with SQLite, SQL Server 2022 and PostgreSQL 17. The provider tests
(the `…Specification.Tests` kit) hold each preset to it, and fail if a provider update changes what translates, in
either direction.

## What a preset holds

| `QueryPreset` member | Means |
|---|---|
| `Policy` | The members, functions and operators the database runs, and its versions of the built-ins it runs another way. Combined with your `SelectorPolicy`. |
| `UnsortableTypes` | The types it can't `ORDER BY`. An order on one is a 400 at `order[i].field`. |
| `UnsupportedConditions` | The filter conditions it can't run correctly on a type. A filter that uses one is a 400 at `filters[i].condition`. |
| `FoldAccents` | How it folds accents for a search configured with `ignoreAccents`; `null` when it can't, and then a shaper with such a search fails to start. |
| `Navigations` | Which members a join may follow. Set by `MappedOnly`. |
| `DateTimeKindOf` | For a database that refuses one kind of `DateTime`: which one a field is compared with. Filter values are converted to it. Only PostgreSQL's preset sets it. |
| `ComparableDateTime` | The form of a `DateTime` field to compare with a filter value, and to read in a column or key. PostgreSQL's preset reads `.DateTime` of a `DateTimeOffset` as `UtcDateTime`, the same moment there, and reads it back as a UTC `DateTime`. |
| `FullDateTime` | The form of a `DateTime` that keeps its time. SQL Server's preset gives a `datetime2` for a union's `.Date` column, since a function that needs a time can't run on a `date`, and for a `DateTime("…")` literal with a time beside a `.Date`, which would lose it. |
| `RecognizeDataError` | Recognizes the database's own errors for a failure caused by the data (an overflow), so a read turns it into a 400. See [errors](../concepts/errors.md#the-datas). |

A preset is a record: change one part with `with`.

```csharp
o.QueryPreset = SqlitePresets.Default with
{
    UnsortableTypes = new HashSet<Type>(SqlitePresets.Default.UnsortableTypes) { typeof(MyType) },
};
```

With no provider, start from `new QueryPreset { … }`.

### A preset chosen by app settings

A configuration class is created without arguments, so a store's preset that depends on the app's settings is chosen in
a startup step, which gets the app's services:

```csharp
static readonly QueryPreset FromSettings = new QueryPreset().AtStartup((services, _) =>
    services.GetRequiredService<IConfiguration>()["Database"] switch
    {
        "sqlserver" => SqlServerPresets.Default.MappedOnly<AppDb>(),
        "postgres" => PostgreSqlPresets.Default.MappedOnly<AppDb>(),
        var other => throw new InvalidOperationException($"No preset for the database '{other}'."),
    });

b.Store((AppDb db) => db, FromSettings, s => s.AddSource("Leads", db => db.Leads));
```

### What the preset covers

Every selector the shaper builds is parsed under a preset: a client's, with your `SelectorPolicy` on top, and the ones
your code writes (a map's members, default orders, and the fallback orders and unique keys you pass), without it.
So the same text builds the same SQL wherever it's written. Maps and default orders are checked when the host starts:
one that reads a member or function the preset hides stops it, naming the map and member or the order, and saying that the
preset hides it. A client that names a hidden member only reads that it "was not found", as for a misspelled one.

The preset is the [current store's](../guides/report-builder.md#a-query-of-your-own-in-a-store), and in no store, `o.QueryPreset`. It's
the same for a client's selectors and your code's: `IQueryShaper.Map` and a default order use a store's preset only when you pick the
store, and `IMapper`, which is in no store, always uses `o.QueryPreset`. A map or default order whose type is in a store is checked at
startup under that store's preset, and under `o.QueryPreset` when it's used. The trusted layer (`Steverzag.QueryShaper.Linq` on your own
`IQueryable`) has no preset; parse with `preset.Policy.Parse<T>(text)` to get its versions there.

An in-memory source (`list.AsQueryable()`, or a named source over one) is read under your rules with no preset, as
row sets and blends are: a preset is for its database. And a preset's versions leave a call that reads no row alone
(`Round(2.5)`), since EF computes it in .NET: it gives the built-in's, C#'s, result. Where a database's function means
something else than C#'s, the [function notes](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/function-notes.md) say so: `Round` on a
column is the database's `ROUND`, which rounds a half away from zero. The same holds for a preset's
[overrides of your own functions](../guides/configuration.md#when-a-database-needs-something-else).

## Only what the model maps: `MappedOnly`

QueryShaper's core can't see the EF model, so on its own every public property looks queryable: a domain-event list on
an entity base class, a computed getter, a `[NotMapped]` property. A filter on one parses, then fails in EF when the
query runs. `MappedOnly` narrows the preset to what the model maps, so those are rejected up front like a missing
member, and they leave the field descriptions too:

```csharp
o.QueryPreset = SqlitePresets.Default.MappedOnly<AppDb>();   // reads AppDb's model from the app's services, once
o.QueryPreset = SqlitePresets.Default.MappedOnly(model);     // a model at hand, such as a compiled model
```

| Member | With `MappedOnly` |
|---|---|
| a mapped property, navigation, owned or complex property (`Total`, `Customer.Name`, `Customer.Address.City`, `Lines.Quantity`), with or without a setter | allowed |
| a CLR property the model doesn't map (`DomainEvents`, a computed `Display => …`, `[NotMapped] Note`), also through a navigation | hidden |
| a member of a property with a value converter (`Total.Amount` when `Total` is a `Money` stored as `decimal`) | hidden; `Total` itself stays allowed |
| a member of a type the model doesn't know (`CreatedAt.Year`, `Name.Length`) | left to the preset's policy |
| a member the server declares: a relation between named sources, a `SelectorMembers` member | allowed |

It also marks the model's optional navigations as [possibly null](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/concepts/null-propagation.md),
so `Shipment.ShippedAt` reads as `DateTime?` where SQL returns null for an order with no shipment, and it sets
`Navigations`, so a join follows only navigations, skip navigations and owned collections: a complex or owned
reference (`Customer.Contact`) is a 400 that says to read it on its row (`Contact.Email`).

A complex property itself (`Customer.Contact`, configured with `ComplexProperty`) stays allowed, since its members are
reached through it, and `IsEmpty` / `IsNotEmpty` on it run: an optional one (`Contact?`) matches exactly the rows
without it. A getter-only navigation EF maps through its backing field (`IReadOnlyList<Order> Orders => _orders`) stays
allowed too.

**Several `DbContext`s** under one preset: chain one call per context, `MappedOnly<SalesDb>().MappedOnly<EventsDb>()`. Each
narrows only the types its own model knows.

## Stores

A preset is set in one of two places:

| For | Set it on |
|---|---|
| requests that name a source, and queries your endpoint passes on a shaper bound to the store's database | the [store](../guides/report-builder.md#stores): `b.Store((AppDb db) => db, preset, s => …)` |
| queries your endpoint passes on a shaper in no store, with their maps and default orders, and `IMapper` | `o.QueryPreset` |

An app whose endpoints always pass their own query needs no store. One that does both with one database uses the same
preset in both places:

```csharp
public static readonly QueryPreset Preset = SqlServerPresets.Default.MappedOnly<AppDb>();

services.AddQueryShaper<ReportsConfig>(o => o.QueryPreset = ReportsConfig.Preset);   // and Store((AppDb db) => db, Preset, …) in ReportsConfig
```

A preset set only on the store leaves an unbound shaper (`shaper.PageAsync(db.Leads, …)`) with no database rules, and
one set only on `o.QueryPreset` doesn't reach named sources. Without rules, a selector the database can't run is a 500, whose
message [names the store to pick](../concepts/errors.md).

| Your app | Use |
|---|---|
| One database, one `DbContext` | One store, `Store((AppDb db) => db, …)` |
| One database, several `DbContext`s | A store each: one query reads one `DbContext`, since EF can't combine two |
| Several databases | A store each, with its engine's preset, and a blend to report on them together |
| In-memory lists | A store with `new QueryPreset()` |

A union across stores is a 400 when the request is planned, and describing and completing offer only what a query on
the source's store can read. A store whose database is your own composite (`(ReportContext c) => c`) can hold sources of
two contexts; a relation, join or union between those is a 400 too.

## Members

Each preset allows the date and time members its database translates, one member deep (`CreatedAt.Date` yes,
`CreatedAt.Date.Hour` no, since the second member's translation depends on the database type of the first's result),
hides the members of `Guid` and `decimal` (`Variant`, `Version`, `Scale`), which no database translates, and leaves your
own types alone.

| Type | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| `DateTime` | Year, Month, Day, Hour, Minute, Second, Millisecond, Date, DayOfWeek, DayOfYear | Year, Month, Day, Hour, Minute, Second, Millisecond, Microsecond, Nanosecond, Date, DayOfYear, TimeOfDay | Year, Month, Day, Hour, Minute, Date, DayOfWeek, DayOfYear, TimeOfDay |
| `DateTimeOffset` | none | Year, Month, Day, Hour, Minute, Second, Millisecond, Microsecond, Nanosecond, Date, DayOfYear, TimeOfDay | Year, Month, Day, Hour, Minute, Date, DayOfWeek, DayOfYear, TimeOfDay, DateTime, UtcDateTime |
| `DateOnly` | Year, Month, Day, DayOfWeek, DayOfYear, DayNumber | Year, Month, Day, DayOfYear, DayNumber | Year, Month, Day, DayOfWeek, DayOfYear, DayNumber |
| `TimeOnly` | none | Hour, Minute, Second, Millisecond, Microsecond, Nanosecond | Hour, Minute |
| `TimeSpan` | none | Hours, Minutes, Seconds, Milliseconds, Microseconds, Nanoseconds | Days, Hours, Minutes, Milliseconds, TotalDays, TotalHours, TotalSeconds, TotalMilliseconds |

- On PostgreSQL, `Second` (and `TimeSpan.Seconds`) is out because it rounds the fractional second instead of
  truncating it.
- PostgreSQL's `timestamptz` stores only UTC, so `DateTimeOffset.Hour` there is the UTC hour. On SQL Server it's the
  hour at the stored offset.
- Only PostgreSQL has `DateTimeOffset.UtcDateTime`, so PropertySelectors' `CreatedAt.UtcDateTime|ToDateOnly()`, the date in UTC, is a 400 on SQL Server and
  SQLite. On SQL Server `CreatedAt|ToDateOnly()` is the date at the stored offset. For the one in UTC there, store the values at UTC, or in a `DateTime`.
- On PostgreSQL, a date without a time zone (`.DateTime` or `.Date` of a `DateTimeOffset`, or a `timestamp` column) next to one with it (`.UtcDateTime`, or a
  `timestamp with time zone` column) is read as UTC.
- On PostgreSQL, a `DateTime("…")` literal beside a `timestamp with time zone` is read as UTC, as a filter's value is. For a `DateTime` column the preset needs
  `MappedOnly` to know the column's type.
- PostgreSQL adds days, months and years to a `DateTimeOffset` in the session's time zone: with the session in Mexico City, `PaidAt|AddMonths(1)` on
  `2025-03-01T00:00:00Z` is `2025-03-29`, not `2025-04-01`. `PaidAt.UtcDateTime|AddMonths(1)` doesn't depend on it. Or keep the session in UTC
  (`Timezone=UTC` in the connection string).
- `DateTimeOffset.LocalDateTime` is out everywhere: in memory it converts to the app machine's time zone, in SQL to the
  database session's.
- SQL Server stores a `TimeSpan` as `time`, so its `TimeSpan` members cover values under a day only.

## Sorting

| SQLite | SQL Server | PostgreSQL |
|---|---|---|
| can't sort `ulong`, `DateTimeOffset`, `TimeSpan` | sorts every type | sorts every type |

Some types sort, but not in .NET's order: SQL Server orders a `Guid` by its own `uniqueidentifier` byte order, and
PostgreSQL puts nulls last in ascending order and first in descending order, the opposite of the others (set
`OrderNulls` to make them agree).

## Filter conditions

| SQLite | SQL Server | PostgreSQL |
|---|---|---|
| on a `DateTimeOffset`, refuses the four comparisons (they don't translate) and `Equals`, `NotEquals`, `In` and `NotIn` (SQLite stores it as text, so they'd get the same instant stored at another offset wrong) | runs every condition | runs every condition |

`IsEmpty` and `IsNotEmpty` on a `DateTimeOffset` run correctly on SQLite. To filter by the instant there, store it in a `DateTime` at UTC.

## Functions

The function notes list what each database runs, per function: [math](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/function-notes.md#math),
[dates](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/function-notes.md#dates) and [casts](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/function-notes.md#casts).
In short:

| | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| Rounding a `decimal` | in `double` (SQLite stores it as text) | exact | exact |
| `Round` with digits on a `double` | yes | yes | in `numeric`, as written (`2.675` → 2.68) |
| `Diff…` on `DateTime` | to about a millisecond | exact | exact |
| `Diff…` and `Add…` on `DateTimeOffset` | refused | yes | yes |
| `ToTimeOnly()` | refused | yes | yes, in UTC on a `DateTimeOffset` |
| `ToDateOnly()` on a `DateTimeOffset` | refused | yes | yes, in UTC |
| `<`, `<=`, `>`, `>=` between two `TimeSpan` values (`Duration > TimeSpan("01:30:00")`); `==`, `!=` and `In` run on all three | refused | yes | yes |
| `<`, `<=`, `>`, `>=` between two `DateTimeOffset` values (`CreatedAt > DateTimeOffset("2026-01-01T00:00:00Z")`) | refused | yes | yes |
| `==` and `!=` between two `DateTimeOffset` values; with `null` they run on all three | refused | yes | yes |
| A `TimeSpan` literal below zero, or of 24 hours or more | yes | refused | yes |
| A time of day (`CreatedAt.TimeOfDay`) compared with a `TimeSpan` literal below zero, or past 24 hours | the member is hidden | refused | a 400 when it's read, naming the literal |
| `ToText()` on a `DayOfWeek` | refused | yes, on a column of your own: a date's `DayOfWeek` is hidden | refused |
| `ToText()` on any other enum, or on a `Guid` | yes | yes | yes |
| `Max` and `Min` of a `bool` (any, all) | yes | over 1 and 0 | over 1 and 0 |
| `Max` and `Min` of a `Guid` | yes | yes | refused |
| `DistinctBy(key)` | refused | refused | refused |
| `In` on a `DateTimeOffset` | refused | yes | yes |
| `In` with a collection (`RepId\|In(Contracts\|Select(RepId))`) | yes | yes | yes |
| `Last()` with no `OrderBy` before it, or with a `Distinct()` after that | refused | refused | refused |
| `Count`, `Sum` or `Average` of a join's or a union's distinct rows (`Distinct()\|Count()`, `CountDistinct()`) | refused | refused | refused |
| `Take` and `Skip` with a count read from the row (`Reviews\|Take(Quantity)`) | refused | yes | yes |
| `Take` and `Skip` with a computed count below zero | zero | zero | zero |
| An aggregate of the group inside another function (`Count(Id > $root.Id\|Min())`) | refused if SQLite can't compute it | refused if it can't compute it | refused if it can't compute it |
| `Sum`, `Average`, `Min` or `Max` of a value that reads the element and the row (`Lines\|Sum(Quantity * $root.Rate)`) | yes | refused | yes |

`ToTimeOnly()`, the `TimeSpan` literal, `ToDateOnly()` on a `DateTimeOffset`, and `ToText()` on an enum or a `Guid` need PropertySelectors `1.3.0`. A refused
function is refused everywhere, also in a table's columns, where EF Core could compute it in memory, so a column can always be filtered and sorted.

## Search

Case is ignored by lowering both sides, so what folds depends on the database:

| | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| ASCII letters (`phone` finds "Phone") | folded | folded | folded |
| Other letters (`ángel` finds "Ángel") | **not folded**: SQLite's `lower()` is ASCII-only; the text as written still matches | folded | folded |
| A case-sensitive search | compares case | **still ignores case** under a `_CI_` collation | compares case |

A search configured with `ignoreAccents: true` folds accents through the preset's `FoldAccents`:

| | SQLite | SQL Server | PostgreSQL |
|---|---|---|---|
| The column becomes | **can't**: the shaper fails to start; keep `ignoreAccents` off, or fold into a column you store | `x COLLATE Latin1_General_100_CS_AI` | `unaccent(x)`; needs the `unaccent` extension (`HasPostgresExtension("unaccent")`) |
| `ł`, `ø`, `ß` (`lodz` finds "Łódź", `strasse` "Straße") | | folded | folded |
| A case-sensitive search | | compares case (the collation is `_CS_`) | compares case |

The search text is folded in .NET before it's sent, so only the column is folded in SQL; the .NET replacements match
`unaccent`'s, so both sides agree. In memory, the fold drops combining marks and replaces the Latin letters that don't
decompose (`ß`→`ss`, `æ`→`ae`, `œ`→`oe`, `ø`, `ł`, `đ`, `ð`, `þ`→`th`, `ħ`, `ŧ`, `ı`). No index serves a search, as for
any `LIKE '%x%'`.

## Values

- **Dates on PostgreSQL.** Npgsql writes only a UTC `DateTime` to a `timestamptz`, so without `MappedOnly` a date literal
  beside a column needs `Z` (`DateTime("2026-01-01T00:00:00Z")`) or an offset, which every provider reads in UTC, and `Now()` against a UTC column fails: use `UtcNow()`. A filter value
  works with `Z`, with an offset or with neither: the preset sends it as its field needs, and one with neither is read as UTC. For a
  column, `MappedOnly` reads from the model whether it has a time zone; without it, a column's value is sent as it was written,
  as in a union's own filters.
  See [dates and the user's day](requests.md#dates-and-the-users-day).
- **Decimals on SQL Server.** SQL Server would round a `decimal` parameter to the scale EF gives it (`decimal(18,2)`),
  so `SqlServerPresets.Default` writes `decimal` values into the query instead (`InlineValuesOf(typeof(decimal))`). Each
  distinct value compiles its own query.
- **`DateTimeOffset` in unions and blends** is sent as the same instant at UTC, since PostgreSQL only takes a
  `timestamptz` parameter at offset 0.

## A provider of your own

A preset is plain data, so any EF Core provider can have one. See [adding a provider](../guides/adding-a-provider.md).
