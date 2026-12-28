# Changelog: Steverzag.QueryShaper

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[SemVer](https://semver.org/) as set by decision 032. From `1.0.0`, a release that breaks anything bumps the major, an
additive one bumps the minor and a fix-only one bumps the patch. Before 1.0, a break bumped the minor.

Every break is listed under **Breaking**, whatever the version. Each release names the Steverzag.PropertySelectors
range it depends on. Releases are tagged `queryshaper-v<version>`.

## [Unreleased]

## [1.2.0] - 2026-12-28

Dates and times that give the same result in a database as in memory, and the functions of PropertySelectors `1.2.0` and `1.3.0`. Depends on
Steverzag.PropertySelectors `[1.3.0, 2.0.0)`. Package validation passes against `1.1.0`.

### Added
- `QueryPreset.FullDateTime`: the form of a `DateTime` that keeps its time, for a database that gives `.Date` a narrower type.
- `In` takes a collection, from PropertySelectors `1.2.0`: `SupplierId|In(Lines|Select(SupplierId))`.

### Changed
- `Format` in a request is still QueryShaper's own, computed after the rows are read. The one PropertySelectors `1.2.0` adds, which no database runs, is hidden
  from requests: in a filter, a key, a `having` or a union's branch it would fail as a 500. There it's still the same 400 as in `1.1.0`.
- `Join` over a collection (`Tags|Join(", ")`), new in PropertySelectors `1.2.0`, is hidden from requests on every source: a 400 at its part, with the code
  `FunctionNotAvailable` (decision 165). `Join(", ", Name, City)` works as before.
- `==` and `!=` in a selector follow the preset's `UnsupportedConditions`: on SQLite, `AtOffset == DateTimeOffset("…")` is a 400, as `Equals` and `NotEquals`
  on that field already were. It compared the stored text, and missed rows. A comparison with `null` still runs.

### Fixed
- `ParseDate` keeps the date written in the text. With an offset (`2026-03-01T00:00:00+00:00`) it was moved to the server's time zone, which could give the
  day before or after. One at the first or the last day a date can be is read too, whatever the server's time zone.
- A `DateTime("…")` literal with an offset (`DateTime("2026-03-08T17:30:00+05:30")`) is read in UTC, on every source, as a filter's value is. It was the server's
  local time, and gave wrong rows with no error.
- `ParseDate` with an invalid format (`ParseDate("q")`) is a 400 at its selector. It was a 500.
- A `DateTime("…")` literal in a selector, or in a variable it uses, takes the kind of the field it's compared or combined with (`QueryPreset.DateTimeKindOf`),
  as a filter's value does, and both do on a union's column too. Of two fields of different kinds, the one of no kind is read as UTC.

## [1.1.0] - 2026-12-23

Reads that count only when they have to, telemetry, error codes, and the new selector functions of PropertySelectors `1.1.0` on joins, unions,
row sets and blends. Depends on Steverzag.PropertySelectors `[1.1.0, 2.0.0)`. Package validation passes against `1.0.0`.

### Added
- `DataError.NestedAggregate`: the engine can't compute an aggregate of a group for each of its elements. A preset's `RecognizeDataError` returns it.
- `DataError.AggregateReadsRoot`: the engine can't compute an aggregate of a row's collection whose value reads both the element and `$root`.
- `QueryRequestException.SelectorCode` (decision 161): the kind of error in a selector (`UnknownProperty`, `Syntax`, …), for a client that acts on it
  or translates the message. `null` when the error isn't in a selector. A hidden member has the code of a missing one.
- `QueryRequestException.DataError`: what a value ran into that can't be computed (`Overflow`, `InvalidArgument`, …), in memory or in the database, and
  a constructor that sets it. `null` for any other error.
- `page.countMode` in a request (`PageRequest.CountMode`, decision 163): `None` never counts the rows. One more row than the page is read, so
  `HasNextPage` is still right, and `TotalCount` is the rows known so far.
- `HasExactCount` on `Page<T>` and `TablePage`, and in their JSON: `false` only with `"countMode": "None"`, before the last page.
- `TablePageQuery.TryToPage(rows, out page)`, for a reader for another provider: builds the page when its rows give the total, so `Count` needn't
  run. Reading both and calling `ToPage(rows, total)` still works.
- A trace span and a duration metric (`queryshaper.read.duration`) for `Page`, `CursorPage`, `Table` and `CursorTable` (decision 164), from an
  `ActivitySource` and a `Meter` named `Steverzag.QueryShaper`. Nothing is recorded until the app listens, and never a value, a selector or a name the
  client wrote. `QueryTelemetry`, `QueryRead` and `QueryReadKind`, in `Extensibility`, are for a reader for another provider.

### Changed
- An editor that decides from `FunctionDescriptor.Category` whose fields a function's arguments read needs a change: `Where`, `Any`, `All` and `Select`, new in
  PropertySelectors `1.1.0`, read the element's and are `Filtering` and `Projection`. Use `FunctionDescriptor.Arguments`.
- A `search` on a type with no search configured is a 400 at `search` (decision 160), as it already was in a union. It was an
  `InvalidOperationException`, a 500 any client could cause. That exception, which says how to configure a search, is now the inner one.
  `WhereSearch` and `GetSearchPredicate`, which app code calls, still throw it.
- A whole row of a join, a union, a row set or a blend isn't a value: `First()`, `If(Count() > 1, First())` or `$root` as a column, a key, an order or a
  variable is a 400 that says to name a column of it. It returned the row with internal names (`Left`, `S0`).
- In a database, `Count`, `LongCount`, `Sum` and `Average` of the distinct whole rows of a join or a union (`Distinct()|Count()`, `CountDistinct()`)
  are a 400 at their part. EF Core writes the `DISTINCT` into the aggregate, so they were a 500, or a wrong number with no error:
  `Distinct()|Sum(RepId)` added each value once. `Select(Name)|Distinct()|Count()` runs, as do `Distinct()|Take(2)|Count()` and `Distinct()|Max(Id)`.
- `Page`, `Table` and `Paginate` read the rows first, and count them only when the page doesn't give the total: a page that isn't full, or an empty
  page 1, is one query instead of two. The results are the same.

### Fixed
- A table's column or key computed from an enum's number (`Status|ToInt() * 10`) is a number. EF Core read it as the enum, so its value could be `Won`
  for 3, and its JSON a name with a string enum converter. So is one in `SelectValues`.
- `Distinct()` and `CountDistinct()` on the whole rows of an upload or a blend drop the repeated ones: two rows are the same when all their columns are.
  They dropped none, so `Distinct()|Count()` was `Count()`.
- A message about a whole row names it: "not a joined row", "not a row of the union". It was "not a the joined row", "not an union".
- On a group of joined rows, a function after `Where`, `Take`, `Skip`, `Distinct`, `DistinctBy` or an ordering reads the joined row's fields
  and aliases: `Where(r.Stars > 3)|Sum(r.Stars)`, `OrderBy(r.Stars)|ThenBy(Quantity)`. It was a 400, "Property 'r' was not found".
- On joined rows, `$root` and `$` read the source's fields and the aliases: `Reviews|Count(Stars > $root.r.Stars)`, `Sum($.r.Stars)`,
  `$root|Where(r.Stars > 3)|Count()`. They were a 400. A name after such a chain does too: `Where(Id > 1)|r.Stars|Sum()`.
- Completion on joined rows offers the source's fields and the aliases after `$root.`, `$.` and `Where(…)|`, not `Left` and `Right`, and
  `ElementReferenceType` and `RootReferenceType` are the source's types.
- On a union, a row set and a blend, `$root` and `$` read the columns the request names: `Sum($.N)`, `$root.N`, `Count($.p.Stock > 3)`. So does a
  name after a chain that keeps the rows, `Where(N > 3)|Name|Max()`, and `Select(Name)|Count(Length > 3)` reads the selected value. They were a 400.
- On a join, a union, a row set and a blend, a name after `First()`, `Last()` or `ElementAt()` on the group reads that row:
  `OrderByDescending(v.At)|First()|v.Page`. It was a 400. With no such row it's `null`, so the column's type is nullable.
- Completion offers the columns or the sides after `$root.` and `$.` there too, and on a blend of one side no longer offers internal members (`KeyS0`).
- A field or alias right after `%`, the operator new in PropertySelectors `1.1.0`, is found on a join, a union, a row set and a blend.

## [1.0.0] - 2026-12-18

The first stable release: the API of `0.19.2-preview`, with the change below, now comes under SemVer. Depends on
Steverzag.PropertySelectors `[1.0.0, 2.0.0)`, its first stable release. Targets `net10.0` only. Package validation passes
against `0.19.2-preview`.

Moving from a preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package.

### Changed
- On an upload, a blend or in a value of literals only, `Exp`, `Pow`, `Sum` or `Average` that gives a number past a `double`'s range names
  itself: `Exp() gives a number out of the range of a double.` The message named casts and arithmetic the request didn't have (R41).

## [0.19.2-preview] - 2026-12-18

The fixes from the demos' `0.19.1-preview` reports: PostgreSQL dates of a `DateTimeOffset` in filters, cursors, columns and keys, and
`NaN` or infinity computed in C# as a 400. Depends on Steverzag.PropertySelectors `[0.14.1-preview, 0.15.0-a)`, as before. Targets
`net10.0` only. A patch; package validation passes against `0.19.1-preview`.

### Added
- `QueryPreset.ComparableDateTime` (decision 155): the form of a `DateTime` field a database can compare with a filter value or a cursor's.

### Changed
- A real number computed from finite ones that is `NaN` or infinite, on an upload, a blend or in a value of literals only, is a 400 at its
  part (decision 157): `Sqrt(-1)`, `Log(0)`, `Exp(1000)`, `x * 1e308`, an overflowing `Sum`. It was `NaN` or infinity, which System.Text.Json
  refuses: a 500 in the app. A `let` of literals only gets a column's message.
- `QueryPreset.ComparableDateTime` is read for columns, group keys and union columns too (decision 156), so a database can read them back right.

### Fixed
- A cursor ordered by `UtcDateTime` of a `DateTimeOffset` works on PostgreSQL. It was a 500 on the first page that has a next one.
- On an upload or a blend, a value out of range in a filter, `having`, key or order has the place of that part as its path
  (`filters[1].field`, `having[0].field`, `groupBy[1]`, `order[0].field`), as a wrong selector there does. It was only the list: `filters`. A column
  of a table that uses `Previous` or `Next` has its place too.

## [0.19.1-preview] - 2026-12-17

The fixes from the demos' `0.19.0-preview` reports: values .NET or the database can't compute are a 400 at their part, or the
result the databases give. Depends on Steverzag.PropertySelectors `[0.14.1-preview, 0.15.0-a)`, as before. Targets `net10.0` only. A
patch; package validation passes against `0.19.0-preview`.

### Added
- `QueryPreset.DateTimeKindOf` (decision 152): the kind of `DateTime` a database compares a field with. A filter value is converted to it.
- A preset's rewrite of a built-in can refuse a call by throwing a `SelectorParseException`, in columns, keys and orders too (decision 153).
- `DataError.InvalidArgument` (decision 151): a function got a value it can't take. The square root of a negative number, the logarithm of
  zero and a negative length in `Substring` are a 400 on SQL Server and PostgreSQL, where they were a 500.

### Changed
- On an upload or a blend, a value .NET can't compute for one row no longer fails the whole table with a 500 (decision 151). Where the
  databases agree on a result, it's that one: `Substring` past the end of a text gives the text there is, a null argument gives `null`,
  `Replace` of an empty text changes nothing, and `Contains`, `StartsWith` and `EndsWith` of `null` are `false`. Anything else is a 400 at the part
  that has it: a date or a number out of range, a negative start or length.
- On an upload or a blend, a whole number that overflows (`Quantity * 2000000000`) is a 400 at its part, as on a database (decision 154). It
  wrapped around to a wrong number. So is a column, a key or a `let` computed only from literals, on any source.
- A blend whose columns read no row (`Now()`, `1`) gives them for every row, as an upload does. It was a 400 about the database.

### Fixed
- `Substring` with a start or length that is always `null` (`Substring(0, Number / 0)`) gives `null`, on a database too. It was a 500.
- `Average` of a `decimal`, `double` or `float` that is always `null` gives `null`, as `Min` and `Max` do. It was a 500 on SQL Server and PostgreSQL.
- `Max` or `Min` of an always-`null` value over a row's collection (`Lines|Max(Quantity / 0)`) works as a group key on SQL Server. It was a 500.

## [0.19.0-preview] - 2026-12-17

One rule picks the preset for a whole query, and the fixes from the demos' `0.18.2-preview` reports. Depends on
Steverzag.PropertySelectors `[0.14.1-preview, 0.15.0-a)`, as before. Targets `net10.0` only. One break, in behavior (a minor under
decision 032); no API change, and package validation passes against `0.18.2-preview`.

### Breaking
- Maps, default orders, and the fallback orders and unique keys you pass use the same preset as the rest of the query (decision 150): the
  store's you picked with `WithContext` or `InStore`, otherwise `o.QueryPreset`. In no store, they used the preset of the only store
  with a source of their type, even with `o.QueryPreset` set. If your preset is only on the store, set `o.QueryPreset` too or pick the
  store. `IMapper` always uses `o.QueryPreset`. Requests on a named source don't change.

### Fixed
- `Sum`, `Min` and `Max` of a value that is always `null` (`Sum(Id / 0)`, `Lines|Max(Quantity / 0)`) give `0`, `null` and `null`, as
  in memory, in every part of a request. On SQL Server they were a 500, and some were one on PostgreSQL.
- Over rows in memory (row sets, blends, lists), a table reads the clock once, as a database does: `Now()` as a `groupBy` key gives
  one group, and as a column the same value in every row. It was read once per row.
- A column, key or order that reads no row and can't be computed says what was wrong again ("it doesn't fit in an int", "from 0 to
  28 for a decimal, not 99"), on a database too. `0.18.2-preview` listed every possible cause.

## [0.18.2-preview] - 2026-12-17

Fixes from the demos' `0.18.1-preview` reports. Depends on Steverzag.PropertySelectors `[0.14.1-preview, 0.15.0-a)`, as before.
Targets `net10.0` only. Fixes only (a patch under decision 032); package validation passes against `0.18.1-preview`.

### Fixed
- A `groupBy` key that reads the clock (`Now()`, `Today()|AddDays(1)`) is read in the database again, as the same column is.
  In `0.18.1-preview` it was the app's clock, so with the two in different time zones the key and the column disagreed.
- A value that names a field but is the same for every row (`Id / 0`, `If(1 > 0, 1, Id)`, `Flag || 1 > 0`) works wherever a table
  takes a selector. As the only column it was a 500 on every database, and as a `groupBy` key or an order it was one on SQL Server.
- A column, key or order that reads no row and can't be computed (`2.5m|RoundAway(-1)`, digits out of range in a function of your own)
  fails at its path. A column gave an empty path and, for a function of your own, no name.

### Changed
- The hint for a query that ran with no preset names the type to bind with `WithContext`, and offers it only when binding that
  type picks the store.
- A `groupBy` key that reads no row is computed in .NET only when every call in it is .NET's or these libraries'. One that calls
  your own helper method, from a function you added, is left to the query provider again, as before `0.18.1-preview`.

## [0.18.1-preview] - 2026-12-16

**Update to this version if clients send you requests:** it requires the Steverzag.PropertySelectors that fixes a crash any of them
can cause. Also the fixes from the demos' `0.18.0-preview` reports. Depends on Steverzag.PropertySelectors
`[0.14.1-preview, 0.15.0-a)`. Targets `net10.0` only. Fixes and one additive member (a patch under decision 032); package
validation passes against `0.18.0-preview`.

### Added
- `IQueryShaperPipeline.PresetHint(rowType)`, which the paging extensions ask for what to add to a query that ran with no preset
  and couldn't be translated (decision 149).

### Fixed
- **Security:** a short selector in a request, within the default limits, could end the process with a stack overflow. Fixed in
  Steverzag.PropertySelectors `0.14.1-preview`, now the lowest version accepted.
- A `groupBy` with only keys that read no row and aren't plain literals (`1 > 0`, a `let` literal,
  `DateTime("2026-01-01")|Year`) was a 500 on an EF Core source. Such a key is computed in .NET now, and gives one group, as a
  literal does. One that can't be computed is a 400 at `groupBy[n]`.
- `CompleteAsync` offers nothing inside a function that takes no more arguments (`Count(` with `grouped: true` offered the
  aggregates).
- `Validate` of a table over an in-memory list checked it against the preset; it has none, as when it's read.

### Changed
- Digits out of range in a function of your own are no longer reported as `Round()`'s: "The digits to round to must be from
  0 to 28 for a decimal, not -1."

## [0.18.0-preview] - 2026-12-16

A preview before 1.0. Stores own their sources and relations (decision 144), the shaper's checks stop the host when it
starts (145), and an app can add its own functions (148); plus the fixes from the demos' `0.17.0-preview` reports.
Depends on Steverzag.PropertySelectors `[0.14.0-preview, 0.15.0-a)`. Targets `net10.0` only. A minor release under
decision 032 (it breaks); package validation passes against `0.17.0-preview`, with the changes
listed in `CompatibilitySuppressions.xml`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package. For the
stores, start at its [Stores](../../docs/upgrading-to-1.0.md#stores) section.

### Breaking
- Every named source is in a store. `AddSource`, `AddRelationMany` and `AddRelationOne` move from
  `QueryShaperConfigurationBuilder` to `StoreBuilder<TDb>` (was `StoreBuilder`).
- `Store` takes the function that reads the store's database from the bound context, and the sources' factories get that
  database: `b.Store((ReportContext c) => c.Sales, preset, s => s.AddSource("Leads", db => db.Leads))`. The name is
  optional, the database type's by default. The preset is required: `new QueryPreset()` for no database rules.
- A named source is checked against its store's preset only: `QueryShaperOptions.QueryPreset` no longer reaches one.
- A relation is declared in its store, on a source's handle (`AddSource(name, factory, out var visits)`) or a function
  (`db => db.WebVisits`), instead of a source's name. Its name is unique per row type in the store.
- On a shaper bound to a store's own database, a query an endpoint passes is checked against that store's preset instead of
  `QueryPreset`. Bound to a context that holds several databases, it gets relations only after `InStore`.
- `SourceDescription.Store` is never null.
- `DescribeSource` and `DescribeSourceAsync` take `grouped` and `let` arguments, and `CompleteAsync` and
  `CompleteWithInMemoryAsync` take `let`. A cancellation token passed by position needs its name:
  `CompleteAsync(dataSource, prefix, grouped, cancellationToken: ct)`.
- A configuration the shaper refuses (invalid options, a map or default order the preset can't run, `ignoreAccents` on a
  preset that can't fold accents, a startup step that fails) stops the host when it starts. Before, the app started and
  every request that used the shaper failed (decision 145). `MappedOnly<TDbContext>()` reads the model then too.

### Added
- `AddFunction` (decision 148): a function of your own, written as C# lambdas (`SelectorFunction`), that every selector this
  shaper parses can call, in any store and in your maps, default orders and searches. Add it before the ones that call it.
- `QueryPreset.OverrideFunction` (decision 148): another lambda for one overload of such a function, for a database that
  can't run it as written. It applies to calls that read a row of that preset's stores; memory keeps the function's own.
  An override of a function that wasn't added stops the host when it starts.
- `DescribeSource(…, grouped: true)` and `DescribeSourceAsync(…, grouped: true)` describe a grouped column or a `having` field:
  its type, conditions and functions.
- `CompleteAsync(…, grouped: true)` offers the aggregates (`Count()`, `Sum(`) at the start of a selector.
- Those calls read the request's variables (`let`): `:total|` is completed by its type, `OrderedAt.Date >= :since` can be
  described, and completion lists the variables in `Names`.
- `MappingConfiguration.ForMember` takes the selector as text, so a map can call those functions.
- `IQueryShaper.InStore<TDb>()` and `InStore(name)`: a shaper whose own queries use a store's preset and relations, for
  when the bound context doesn't say which.
- `SourceHandle<TDb, T>`, a registered source to relate rows to.
- A relation to rows that aren't a named source, from a function.
- `DataError.DigitsOutOfRange` (decision 146): a `Round` whose digits, read from a member or computed, are out of
  .NET's range is a 400 where it runs in .NET (a row set, a blend, `Round(2.5, 50 + 49)`), with a rounding mode in a function of your own too. Before, it was a 500. A `switch` over `DataError` needs the new value.

### Changed
- A map, default order, fallback order or unique key that reads a member the preset hides says so: "Property 'Price' on
  'Product' is not allowed. The preset hides it." (decision 147). It said "was not found", as a client still reads.

### Fixed
- Completing a row set follows `o.SelectorPolicy`: it offered functions the policy hides. A request was already refused.

### Removed
- The startup checks of relation targets and of sources without a preset (decision 137): what they caught no longer
  compiles.

## [0.17.0-preview] - 2026-12-11

A preview before 1.0 with the fixes from the demos' `0.16.0-preview` reports (decisions 134–137) and the C#
semantics review. Depends on Steverzag.PropertySelectors `[0.13.0-preview, 0.14.0-a)`. Targets `net10.0` only. A minor
release under decision 032 (it breaks); package validation passes against `0.16.0-preview`, with the changes listed
in `CompatibilitySuppressions.xml`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Breaking
- With stores and no `QueryPreset`, a source in no store or a store with a null preset stops the shaper when it's
  created (decision 137); it ran with no preset. Move the source into a store, or use `new QueryPreset()` for none.
- `PaginatedList<T>` is renamed `Page<T>` (decision 136), next to `CursorPage<T>` and `TablePage`. The JSON is the same.
- A map or default order that reads a member or function its preset hides now stops the shaper when it's created
  (`InvalidOperationException`, naming the map and member or the order, and the store), where it used to run. Such
  as a `[NotMapped]` property under `MappedOnly`, which EF ran in .NET in the final projection. Upgrade notes:
  write the computation as the selector, or leave that type out of `MappedOnly`.
- Under `MappedOnly`, a map member read through an optional navigation is nullable, as a client's selector already
  was (decision 102). Into a non-nullable DTO property it now stops the shaper when it's created ("the source can be
  null and the destination can't"). Upgrade notes: make the DTO property nullable, as SQL already returned null there.
- An in-memory source (`list.AsQueryable()`, directly or as a named source) is read under your rules with no preset,
  as row sets and blends already were (decisions 099.2, 135): the preset's hidden members and functions, unsortable
  types and unsupported conditions no longer apply to it. Use your `SelectorPolicy` for rules that must hold there.

### Fixed
- An in-memory source read through a shaper with a database preset gets no preset (decision 135), so its `Round` is
  PropertySelectors' (C#'s, decision 138).
- Selectors the app writes in code are parsed under the preset of the store they read, as a client's are (decision
  134, Shapely Shop finding N22): a map's members (`ForMember` and same-name), default orders, and the fallback orders
  and unique keys passed to `QueryTable`, `ForPaging`, `ForCursor` and the cursor tables. In `0.16.0-preview` they
  were built with no preset, so a map's `Round` ran in .NET after EF read the raw value while a filter on the same
  text rounded in SQL. The caller's rules still don't apply to them. Maps and default orders are built once per preset
  and checked when the shaper is created. `IMapper` and `IQueryShaper.Map` use the preset of the store that reads
  the map's source type, when one store does, and otherwise the app-wide `QueryPreset`.

## [0.16.0-preview] - 2026-12-11

The last preview before 1.0, with every change planned for it (the prerelease sprint). Depends on Steverzag.PropertySelectors
`[0.12.0-preview, 0.13.0-a)` (grammar 1.0). Targets `net10.0` only. A minor release under decision 032 (it breaks);
package validation passes against `0.15.0-preview`, with the removals listed in `CompatibilitySuppressions.xml`.

Moving from an earlier preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package,
with the old and new names side by side.

### Breaking
- `TableOrder.Column` is `int?`, no longer `required` (decision 100): an order is a `column` or a `field`. An order
  with neither is a 400 at `order[i]` ("An order needs a 'column' (its index) or a 'field' (a selector).") where it
  failed to bind (`JsonException`); code that reads `Column` as an `int` reads `.Value` or checks it.
- A union branch column with an in-memory function (`Previous`, `Next`, `Format`, an app's own) still is a 400, now
  naming the function and pointing to the union's columns (decision 106); a blend side's column that reads neighbor
  rows (`Previous`, `Next`) becomes a 400 at its column, where it ran in an order nobody chose.
- Cursor tables: a row set's or blend's 400 says why paging by number is enough there; a union's says "not yet"
  (decision 104).
- Blends are off by default (decision 122): `MaxBlendSides` defaults to 0, so a blend is a 400 at `dataSource.blend`
  ("This endpoint doesn't blend data sources.") until the app sets it (`o.MaxBlendSides = 4`, the former default).
  When on, the in-memory caps are smaller: `MaxBlendSideRows` 10,000 (was 50,000) and `MaxBlendRows` 20,000 (was
  100,000), some 30–50 MB a request at worst. `QueryLimits` gives the new values.
- `MaxAggregates` is `MaxColumns`, in `QueryShaperOptions` and `QueryLimits` (decision 122.4): it always capped every
  table column, grouped or not. Same default (20).
- A filter value is capped by `MaxValueLength` (decision 124.2): a text longer than 1,000 characters, or a list's
  text, is a 400 at the filter's `value` unless the app raises it.
- What the client chooses is read asynchronously only (decision 107): `QueryTable(TableRequest, …)`,
  `QueryCursorTable(TableRequest, …)`, `Complete(TableDataSource, …)`, `CompleteWithInMemory(TableDataSource, …)`,
  `DescribeSource(TableDataSource, …)` and the extensions `Table(shaper, request)`, `CursorTable(shaper, request)`
  and `Validate(shaper, request)` are removed; use their `…Async` forms. The forms over the app's own
  `IQueryable<T>` stay. The async members' default bodies throw `NotSupportedException` instead of calling the sync ones.
- The trusted `OrderBy<T>(query, selector, direction)` takes a `PropertySelector<T>` (decision 108); a string still
  converts.
- Renames (decision 109): `QueryShaperOptions.MemberFilter` → `SelectorPolicy`, `IQueryShaperFactory.Create(SelectorPolicy policy)`,
  `AddScopedQueryShaper` takes a `Func<IServiceProvider, SelectorPolicy>`, `TableCursorPage` → `CursorTablePage`,
  `TableCursorQuery` → `CursorTableQuery`.
- `PaginatedList<T>` is no longer a list (decision 112): its rows are in `Items`, and it serializes whole, with the
  counts. `TablePage` gains `HasPreviousPage` and `HasNextPage`.
- The request, result and description types carry no engine type (decision 115): `ConditionNode.Field` is a `string`
  (the selector text, parsed when the filter is built), and `PaginatedList<T>.Create(IQueryable<T>, …)` is removed
  (use `Paginate`).
- What the database can't run is one setting (decision 098): `QueryShaperOptions.QueryPreset`, a `QueryPreset`
  holding a `Policy`, `UnsortableTypes` and `UnsupportedConditions`. `QueryShaperOptions.UnsortableTypes` and
  `UnsupportedConditions` are removed; the EF Core provider packages hold a preset per database
  (`SqlitePresets.Default`). A member is allowed only if both `SelectorPolicy` (the app's rules) and the preset allow it.
- `QueryShaperOptions.Navigations` moves to `QueryPreset.Navigations` (decision 110): which members a join may follow
  is a fact about the model, like what it maps. `QueryPreset.AtStartup(step)` is new: a step that reads the app's
  services once, before the shaper first uses the preset; `AddQueryShaper` runs it.
- Upgrade notes for all of these: `docs/upgrading-to-1.0.md`.
- The obsolete members and types are removed (decision 095), each `[Obsolete]` since `[0.8.0-preview]`, whose upgrade
  notes give the details. Upgrade notes:

  | Removed | Use |
  |---|---|
  | `GroupRequest`, `GroupOrder` | `TableRequest`, `TableOrder`: `aggregates` becomes `columns` |
  | `GroupedQuery`, `GroupedPage`, `GroupColumn`, `GroupColumnKind` | `TableQuery`, `TablePage`, `TableColumn`, `TableColumnKind` |
  | `shaper.ApplyGrouped`, `ApplyGroupedPaged` | `shaper.QueryTable`, `Table` |
  | `shaper.ApplySearch`, `ApplyFilters`, `ApplyOrder`, `Apply` | `shaper.Search`, `Filter`, `Order`, `Query` |
  | `shaper.ApplyPaged`, `ApplyCursorPaged` | `shaper.Page`, `CursorPage` |
  | `shaper.Next` | `shaper.Complete` |
  | `shaper.ApplyForPaging`, `ApplyForCursor`, `ResolvePage`, `ResolveGroupPage` | `QueryShaperPipeline.For(shaper).ForPaging`, `ForCursor`, `ResolvePage`, `ResolveGroupPage` |
  | `Linq`: `ApplyFilters`, `ApplyLogicsFilter`, `ApplyBaseFilter` | `WhereSearch(…).Where(…)`, `Where`, `WhereSearch` |
  | `Linq`: `ApplyOrder` | `OrderBy` |
  | `Linq`: `ApplyGrouping`, `ApplyHaving`, `ApplySelect` | `GroupBy`, `Having`, `SelectValues` / `Map` |

- A hand-written `IQueryShaper` implements `Search`, `Filter`, `Order`, `Query<T>` and `Query<TIn, TOut>`, which
  lose the default bodies that forwarded to the old names. `Complete` keeps a default body that throws
  `NotSupportedException`, as the describe members do.
- `QueryShaperPipeline.For(shaper)` throws `NotSupportedException` for a shaper that doesn't implement
  `IQueryShaperPipeline`, where it wrapped the old members; so do the paging extensions that call it (`Page`,
  `CursorPage`, `Table`, `Validate`). Upgrade notes: implement `IQueryShaperPipeline` on a hand-written shaper or
  decorator (a decorator forwards to the inner shaper's pipeline). The registered shaper implements it.
- Error messages from the grammar 0.3 form (`$FN_…`) change with PropertySelectors (see its `[Unreleased]`).
- An in-memory function (`AddInMemoryFunction`) under a built-in's name shadows the built-in in table columns instead
  of failing at startup (decision 125.3).
- `Round` rounds a half away from zero, with PropertySelectors (decision 101).
- A search with `ignoreAccents: true` folds accents through the preset's `FoldAccents` (decision 097): the database's
  own folding, from the provider packages. A preset that can't fold (`FoldAccents` is `null`, as `SqlitePresets.Default`'s
  is) stops a shaper whose configured search ignores accents from starting (`InvalidOperationException`).

- In memory (a blend's top layer, a row set), the app's rules apply (decision 099.2): `QueryShaperOptions.SelectorPolicy`
  and a factory's policy, function rules included, where it was `SelectorPolicy.All`. The preset's rules and versions
  don't apply there; the built-ins run as defined. Completion and descriptions follow.
- A joined table's `JoinRow` follows the app's member rules like any other type (decision 091, amended): an app
  whose policy allows only its own types (`Only((type, _) => type.Namespace == …)`) adds
  `|| type.Namespace == typeof(JoinRow<,>).Namespace`, or its joins are 400s.
- A request's value that a .NET exception rejects gets a fixed message for its path ("This value can't be used with
  'Price'.", "This value can't be computed." for a `let`), not that exception's text (decision 121); the exception
  stays in `InnerException`. The libraries' own messages are unchanged, apart from these: a list where a number is
  expected reads "A list cannot be used for type int; use 'In' …" (it printed the list's .NET type name), an enum
  filter's value kind is lower case ("A bool value …", "A list …"), and an empty group in JSON no longer ends in
  "(Parameter 'Filters')". `FilterValue`'s casts still throw `InvalidCastException`, `FormatException` and
  `OverflowException`, now through types of ours that derive from them.
- A `let` value computed in memory that runs past a number's or a date's range is a 400 that says so (decision 119),
  where it forwarded .NET's message ("Arithmetic operation resulted in an overflow.").

### Fixed

- A filter or having on a condition field compared with `true` or `false` is the condition itself in the query, or
  its negation, not a comparison with a bool parameter, so the database can use an index (decision 133). Such a
  field compiles at most two queries.
- Every await uses `ConfigureAwait(false)`: the shaper's async methods no longer return to the caller's synchronization
  context between steps.
- In memory, a table's count no longer sorts and computes every row (`TablePageQuery.Count` reads neither the order
  nor the columns), order keys aren't boxed, a case-insensitive search lowers its text once, and `SearchText.FoldAccents`
  returns ASCII text as it is.
- A preset's `InlineValuesOf` types are honored for filter and having values, `In` lists, cursor values and union slot
  values (decision 132).
- A joined table applies the function rules and the preset's versions of built-ins; it checked the member rules only.
- An order the client sent as text is applied as the shaper checked it, with the policy's rewrites; it was parsed
  again without the policy.
- A filter or `having` condition with an empty `field` is a 400 ("The field can't be empty.", at `filters[0].field`);
  it threw a `NullReferenceException`. Found by the request property tests (decision 123).

### Added

- Trimming and native AOT annotations (decision 128): `AddQueryShaper`, the LINQ extensions (`Where`, `WhereSearch`,
  `OrderBy`, `GroupBy`, `SelectValues`, `CursorPaginate`, `ForCursor`) and `Mapper` carry `[RequiresUnreferencedCode]`
  and `[RequiresDynamicCode]`, so a trimmed or AOT app gets IL2026 / IL3050 at its call. Trimmed and native AOT apps
  aren't supported.

- A table orders by any value (decision 100): `TableOrder.Field` (`{ "field": "CreatedAt" }`, with `groupBy` a key or
  a value on the group such as `Count()`), shown or not, beside `column`; on a union by its names, on a blend by
  `alias.Column`. `new TableOrder("Quantity", OrderDirection.Descending)`.
- Cursors page grouped tables and tables with joins (decision 104): a grouped table's keys together end the order, a
  join's sides' keys in join order; `CursorTable`, `CursorTableAsync` and `QueryCursorTable` take them.
- Trusted keyset paging (decision 105): `CursorPaginate(order, pageSize, after)` on `IQueryable<T>`, in
  `Steverzag.QueryShaper.Linq`, takes the order itself and returns a `CursorPage<T>`; `ForCursor` gives the
  `CursorQuery<T>` to read with another provider.
- `QueryShaperOptions.MaxValueLength` and `QueryLimits.MaxValueLength` (decision 124.2): the longest text a filter value
  may have, 1,000 characters by default.
- Data errors (decision 119): `DataError` (`Overflow`, `DateOutOfRange`), `QueryPreset.RecognizeDataError`, a hook
  that recognizes the engine's own errors for a failure caused by the data, and `IQueryShaperPipeline.DataErrorOf`
  (with a default implementation), which the EF add-on's readers ask. The SQL standard's codes (SQLSTATE `22003`,
  `22008`) and .NET's `OverflowException` and date arithmetic errors are recognized without a hook; the shaper asks
  its preset's hook and its stores'.
- Stores (decision 099): `builder.Store(name, preset, s => s.AddSource(…))` registers the sources one engine reads
  under that engine's preset (`StoreBuilder`). A request on a store's source is checked against the store's preset,
  with the app's `SelectorPolicy` on top; sources outside a store keep `QueryShaperOptions.QueryPreset`. A union's
  branches must be in one store, and a relation read from a store's source must target that store, else a 400; a
  blend reads each side under its own store. `SourceDescription.Store` names the store. A store's preset runs its
  startup steps (`MappedOnly<TDbContext>()`) with the shaper's, and a store that can't fold accents refuses, at
  startup, a search that ignores accents on its sources' types.
- `QueryPreset.FoldAccents`: how the database folds accents for a search with `ignoreAccents: true` (decision 097).
  The default folds in .NET, for in-memory queries.
- The preset's `Policy` may give a built-in a provider's version (`SelectorPolicy.RewriteBuiltIn`), which applies to
  every request field the shaper parses (decision 097).

- The function and operator rules of `QueryShaperOptions.SelectorPolicy` and of the preset's `Policy` apply to every
  request field (decision 096): a hidden one is a 400 at the field's path, and descriptions leave it out of
  `Functions` and `Operators`.
- `IQueryShaper.Policy`: the policy the shaper checks fields against, the app's rules with the preset's (decision
  113.2). `FunctionCatalog.After(type, shaper.Policy)` lists what the shaper accepts.
- `QueryShaperFunctions.InMemory`: the set of in-memory functions, to tell them apart in a completion's
  `FunctionMatch.Set` (decision 114).

## [0.15.0-preview] - 2026-12-09

Depends on Steverzag.PropertySelectors `[0.11.0-preview, 0.12.0-a)` (Grammar 0.8: the `DateTimeOffset("…")` literal
and `ToDateOnly()`). Targets `net10.0` only. A minor release: `TableQuery.Rows` refuses tables with date literal
columns, and a `DateTimeOffset` literal in a union branch reads back at UTC (both under Breaking); the rest is fixes
and one additive member. Package validation passes against `0.14.0-preview`.

### Breaking
- `TableQuery.Rows` throws `NotSupportedException` for a table with a literal column of a type other than a number,
  string or `bool` (a date, time, `TimeSpan`, `Guid` or enum), as it already did for a `Previous` / `Next` column (see
  Fixed). Upgrade notes: read such a table with `Table`, `TableAsync` or `ForPage`. On SQL Server, `Rows` on those
  tables already failed when read.
- A `DateTimeOffset` literal in a union branch's column reads back at UTC (`+00:00`) on SQL Server and SQLite, where
  it kept the literal's offset (see Fixed). The instant is the same. Upgrade notes: a client that shows the offset
  converts the value to the zone it wants.

### Fixed
- A date literal as a table column (`DateOnly("2026-01-01")`, also `DateTime`, `TimeOnly`, `DateTimeOffset`, and a
  `let` variable holding one), per row or grouped, threw `InvalidCastException` on SQL Server, which writes the literal
  as text, and `ArgumentException` on PostgreSQL for a `DateTime`. Such a column is now filled in after
  the rows are read, on every provider; numbers, strings and `bool` stay in the query.
- The same for a `groupBy` key that is such a literal (`"groupBy": ["DateOnly(\"2026-01-01\")"]`): the database
  groups by a stand-in and the key column is filled in after reading. Ordering by it is skipped, as it orders nothing.
- A `DateTimeOffset` literal with a non-zero offset in a union branch's column failed on PostgreSQL
  (`ArgumentException`: Npgsql takes a `timestamptz` parameter only at offset 0). It's now sent as the same instant
  at UTC on every provider, so on SQL Server and SQLite that slot reads back at `+00:00` instead of the literal's
  offset. A `DateTime` literal without `Z` still fails there, as anywhere on PostgreSQL: write it with `Z` (documented).

### Added
- `IQueryShaper.Limits` (Shapely Lens finding R18): the `QueryLimits` every description carries, read without
  describing anything, such as for an upload form that checks a row set's size first. Additive: the member has a
  default body. Name is a working name.

## [0.14.0-preview] - 2026-12-08

Depends on Steverzag.PropertySelectors `[0.10.1-preview, 0.11.0-a)`. Targets `net10.0` only. The Shapely Lens
findings against `0.13.0-preview` (R2–R5, R11–R17). A minor release: it drops `net9.0`, and a bad describe `depth` is
a 400 where it threw (both under Breaking); the rest is additive. Package validation passes against `0.13.0-preview`.

### Breaking
- Targets `net10.0` only, with `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Options`
  10.0.15 (decision 094, Shapely Lens finding R2). `0.13.0-preview` is the last release for `net9.0`. Upgrade notes:
  move the app to .NET 10 first; nothing else changes. Steverzag.PropertySelectors stays on `net9.0`, which .NET 10
  apps use as it is.
- A bad `depth` on a describe call (`DescribeFields`, `DescribeSource`, `DescribeSourceAsync`, `DescribeSources`) is a
  `QueryRequestException` at `depth`, a 400, where it was an `ArgumentOutOfRangeException`, a 500 (Shapely Lens finding
  R5). Bad is negative, past the new `MaxDescribeDepth`, or 0 with no `from` (`DescribeSources`: below 1). Upgrade
  notes: code that caught `ArgumentOutOfRangeException` there catches `QueryRequestException`; a depth above 5 needs
  `MaxDescribeDepth` raised.

### Added
- `depth: 0` on the describe calls describes the field at `from` alone, with no `Fields` (Shapely Lens finding R5).
  `QueryShaperOptions.MaxDescribeDepth` (5, also `QueryLimits.MaxDescribeDepth`) caps `depth`. Names are working names.
- Describing any selector on a row set or a blend (Shapely Lens finding R15): `DescribeSourceAsync` takes as `from`
  any selector a filter or column could read, such as `Spend|ParseDecimal()` on a row set or `s.Spend / o.Orders` on a
  blend, where only a column name or `alias.Column` was accepted (a 400 at `from`). The description has the type it
  builds, its conditions, and the functions that can follow, the in-memory ones (`ParseDecimal`, …) included. On a row
  set or a blend, conditions and order are now the in-memory ones, without the provider's `UnsupportedConditions` and
  `UnsortableTypes`, as a read applies them.
- `QueryDescription.Kind` (`DataSourceKind`: `Source`, `Union`, `RowSet`, `Blend`; by name in JSON), what rows a
  description is of, so a client can label a row set or a blend without showing `Root`, which is QueryShaper's own row
  type for those (Shapely Lens finding R15). Names are working names.
- `AddScopedQueryShaper(filter)` and `AddScopedQueryShaper<TContext>(filter)` (Shapely Lens finding R16): after
  `AddQueryShaper`, they make the injected `IQueryShaper` one per request, created with the filter the delegate returns
  from the request's services, and with `<TContext>` also bound to the request's `TContext`. An endpoint that injects
  `IQueryShaper` can no longer miss the caller's filter. Opt-in: without them `IQueryShaper` stays the singleton.
  Names are working names.
- Sources with an async factory (Shapely Lens finding R17): `AddSource(name, Func<TContext, CancellationToken,
  ValueTask<IQueryable<T>>>)`, for a source whose rows depend on something read first. The async entry points await
  it before planning (`TableAsync`, `QueryTableAsync`, `ValidateAsync`, `DescribeSourceAsync`, `CompleteAsync`, and the
  new `IQueryShaper.QueryCursorTableAsync`, which the EF add-on's `CursorTableAsync` now uses); the sync ones throw for
  it, as for a row set. It can be a request's source, a union branch's or a blend side's; a relation can't target it
  (startup throws). Additive: the new interface member has a default body.
- Tables by cursor (Shapely Lens finding R4): `IQueryShaper.QueryCursorTable` (with a source, or on a named source)
  returns a `TableCursorQuery`, and `CursorTable` reads a `TableCursorPage` (`columns`, `rows`, `nextCursor`, `hasMore`,
  `pageSize`). Per-row tables only; `groupBy`, unions, row sets, blends, joins and `Previous` / `Next` columns are a
  400, paged by number as before. Additive: both interface members have default bodies.
- What can be joined (Shapely Lens finding R13): `FieldDescription.Joinable`, whether a join from the field's row
  would follow it, and `QueryShaperOptions.Navigations`, a rule saying which members are navigations (the EF add-on
  builds it from a model). With the rule, a join of a member it rejects is a 400 at `dataSource.join[i].relation` that
  says to read its members ("Read it on its row instead, as 'Contact.Email'."), instead of "has no key" when read row
  by row. Without it, joins and `Joinable` follow the member's shape, as before. Names are working names.
- Describing and completing a union (Shapely Lens finding R12): `DescribeSource(dataSource, from, depth)` and
  `Complete(dataSource, prefix, grouped)` (and their in-memory and async forms) take a `union`, where they were a 400
  at `dataSource.union`. The union's columns are its fields, in the first branch's order, with the types the branches
  settle; `from` is any selector on them; completion offers the columns and what follows them. A branch that wouldn't
  run is the 400 a read gives. No new API. The Unions section now states a union column's type: the settled one made
  nullable, integers as `long?`, `float` / `double` as `double?`, an enum as `string` (docs only; values unchanged).
- The row set and blend limits in `QueryLimits` (Shapely Lens finding R14): `MaxRowSetColumns`, `MaxRowSetRows`,
  `MaxBlendSides`, `MaxBlendSideRows` and `MaxBlendRows`, as in `QueryShaperOptions`, so a description can drive an
  upload form or a blend editor. Additive: `init` properties.

### Fixed
- Relations, joins and unions across contexts (Shapely Lens finding R11). A request that reads sources from two
  contexts in one query, as two `DbContext`s on a composite context, passed validation and then failed in EF Core
  ("Cannot use multiple context instances…"), a 500; a crossing union or join read row by row said "has no key"
  instead. Now each is a 400 at the part that crosses, from `Validate` / `ValidateAsync` as from a read: a relation in a
  field at that field ("'Visits' reads the source 'WebEvents' from another context than 'Customers', and one query
  reads one context. Read them side by side in a blend."), a join at `dataSource.join[i].relation`, a union branch at
  `dataSource.union[i].dataSource.source`, also inside a blend side. Two sources are one context when their queries
  share a provider (in-memory queries always do). A crossing relation is still described and completed. To decide
  it, a bound shaper with relations creates the queries of their targets and of the sources of their row types when
  it's bound; the factories only build queries, so nothing is read. Needs Steverzag.PropertySelectors'
  `SelectorMembers.AddUnavailable` (`0.10.1-preview`).

### Changed
- Docs only: "Serving the description to a UI" says the app maps a column's `Type` to its client's value kinds;
  `typeName` is a label (Shapely Lens finding R3, closed without an API change).
- The Parse family (`ParseInt`, `ParseLong`, `ParseDecimal`, `ParseDouble`, `ParseDate`) and `Format` are in
  `FunctionCategory.Conversion`, as the casts are, where completion and descriptions said `Other` (Shapely Lens
  finding R15).

### Upgrade notes

From 0.13, move the app to .NET 10 first (EF Core 10 with the EF add-on). Code that caught `ArgumentOutOfRangeException`
from a describe call catches `QueryRequestException` (path `depth`), and a client that asks for a `depth` above 5 gets
a 400 unless `MaxDescribeDepth` is raised. A request that relied on a relation across two `DbContext`s was already a
500; it's now a 400 that says to blend them. Nothing else changes for existing code. From 0.12 or earlier, apply the
0.13.0 notes below first.

## [0.13.0-preview] - 2026-12-07

Depends on Steverzag.PropertySelectors `[0.10.0-preview, 0.11.0-a)`, unchanged. The Shapely Shop finding N21 against
`0.12.1-preview`. A minor release because a request that used to run can now be a 400 (listed under Breaking); the
C# API is unchanged. Package validation passes against `0.12.1-preview`.

### Breaking

- A union branch or a blend side with a field it doesn't have is a 400 at that field, where it was ignored (Shapely
  Shop N21). A branch's `having` was dropped without a word, so a report came back unfiltered; a misspelled `filter`
  too; and a branch's `groupBy` failed with an unrelated error at a column. A branch has `dataSource`, `columns` and
  `filters`; a side `as`, `dataSource`, `columns`, `search`, `filters`, `groupBy`, `having`, `kind` and `on`. The
  request's own fields get advice, such as "A branch's rows are appended one by one, so it has no having. Filter its
  rows in the branch's 'filters', or the union's groups in the request's own 'having'." A saved report that carries
  extra fields on a branch or side (a builder's notes, say) fails until they're removed.

### Upgrade notes

From 0.12, move any `groupBy`, `having`, `order`, `page` or `search` off a union's branches onto the request, a
`let` into the branch's or side's columns or the request's `let`, and drop any other field a branch or side doesn't
have. Before upgrading, check saved reports with `Validate` / `ValidateAsync` on the new version: each extra field is
a 400 at its path. From 0.11 or earlier, apply the 0.12.0 notes below first.

## [0.12.1-preview] - 2026-12-07

Depends on Steverzag.PropertySelectors `[0.10.0-preview, 0.11.0-a)`, unchanged. A fix-only release: the Shapely Shop
finding N19 against `0.12.0-preview`. No API change; package validation passes against `0.12.0-preview`.

### Fixed

- A blend side's `page` got the advice for `order` ("Order the blend's rows in the request's own 'order'"). Each field
  now has its own: for `page`, "Page the blend's rows with the request's own 'page'." (Shapely Shop N19).

### Upgrade notes

From 0.12.0, nothing to change; only a client that matches the text of the 400 for a blend side's `page` sees a
different message (the path is the same). From 0.11 or earlier, apply the 0.12.0 notes below first.

## [0.12.0-preview] - 2026-12-06

Depends on Steverzag.PropertySelectors `[0.10.0-preview, 0.11.0-a)`, unchanged. The Shapely Shop findings against
`0.11.0-preview` (N15, N17 and two notes; N18 is documented in "Blends"). A minor release because three fixes can
change what a client gets (listed under Breaking); the C# API is additive. Package validation passes against
`0.11.0-preview`.

### Breaking

- A blend side's `order` or `page` was ignored; it's now a 400 at `dataSource.blend[i].order` (or `.page`), since a
  side is read whole. A saved view that sent one fails until it's removed. Other fields a request doesn't know are
  still ignored.
- With a join, a column's type (`TableColumn.Type`, `typeName` in JSON) is no longer nullable unless a `left` join
  makes it so: `Status`, `Subtotal` and an inner join's `c.Id` come out as `OrderStatus`, `decimal` and `Guid`, not
  `OrderStatus?`, `decimal?`, `Guid?` (Shapely Shop N17). The values don't change. A client that formats or validates
  by `typeName` sees the non-nullable names.
- A `left` join's rows are now `Linq.LeftJoinRow<TLeft, TRight>`, not `JoinRow`. Requests never name either; only a
  member filter rule that tests for `JoinRow<,>` by type sees the difference, and should accept both.

### Added

- `Linq.LeftJoinRow<TLeft, TRight>`, the row of a `left` join, hidden from IntelliSense like `JoinRow`. A request
  never names it.

### Fixed

- With a join, every column's type turned nullable, because .NET reads `JoinRow`'s generic `Left` and `Right` as
  possibly null. Now an inner join's rows are `JoinRow`, with neither side null, and a left join's are `LeftJoinRow`,
  whose `Right` may be null. The source's columns and an inner join's keep their types, and only a left join's side
  turns nullable.
- An empty data source said "needs a 'source' or a 'union'" everywhere. Now each place names what it accepts: the
  request's `dataSource` a `source`, `union`, `rowSet` or `blend`; a union branch a `source`; a blend side a `source`,
  `union` or `rowSet`.
- A table without `groupBy` whose columns don't read the row (`{ "columns": ["2.7m"] }`, also `7|ToText()` or
  `2.7m|Round(0)`) threw EF Core's "The client projection contains a reference to a constant expression of
  'object[]'" (Shapely Shop N15). The database now reads the first default-order field, or the primary key in
  `TableAsync`, so each row has its own array of the values. A source with neither is a 400 at `columns`, as for a
  union branch of literals only.

### Upgrade notes

From 0.11, remove any `order` or `page` from a blend's sides and order the blended rows in the request's own
`order`:

```json
// before: the side's order was ignored
{ "dataSource": { "blend": [{ "as": "o", "dataSource": { "source": "Orders" }, "columns": { "N": "Count()" },
                              "order": [{ "column": 0 }] }] }, "columns": ["o.N"] }

// after
{ "dataSource": { "blend": [{ "as": "o", "dataSource": { "source": "Orders" }, "columns": { "N": "Count()" } }] },
  "columns": ["o.N"], "order": [{ "column": 0 }] }
```

A report builder that picks a renderer by `typeName` gets joined columns' own types now (`int`, `decimal`); only a
`left` join's side stays nullable. Code is unchanged unless a custom member filter rule tests for `JoinRow<,>`, which
should also accept `LeftJoinRow<,>`. From 0.10 or earlier, apply the 0.11 notes below first.

## [0.11.0-preview] - 2026-12-06

Depends on Steverzag.PropertySelectors `[0.10.0-preview, 0.11.0-a)`, for the casts (grammar 0.7). Breaks the table
request's JSON and C# shape (decision 092: `source` and `union` move under `dataSource`); the rest is additive.
Package validation passes against `0.10.0-preview`, with `CompatibilitySuppressions.xml` covering the removed
members. Added: joins (decision 091), row sets, blends and in-memory conversions (decision 093), `ValidateAsync`.

### Breaking

- A table request's `source` and `union` move under `dataSource` (decision 092), a `TableDataSource` that holds where
  the rows come from: `source` with its `join` list, or `union`. A union branch's `source` moves under its own
  `dataSource` too. `TableRequest.Source`, `TableRequest.Union` and `UnionBranch.Source` are gone, with no obsolete
  forwarders; the old JSON fields are ignored, so such a request is a 400 at `dataSource`. Error paths move with
  them: `source` becomes `dataSource.source` (or `dataSource` for a missing data source, or one sent to an unbound
  shaper or to an endpoint that passes its own query), `union[i].…` becomes `dataSource.union[i].…`, and a branch's
  `union[i].source` becomes `dataSource.union[i].dataSource.source`. See the upgrade notes.

### Added

- Joins in the request (decision 091): the `join` list of a request's `dataSource` (`TableJoin`: `relation`, `as`,
  `kind`) follows relations and model navigations from a named source or an earlier alias, one row per match, `inner`
  (the default) or `left` (`JoinKind`). The rest of the request reads each side by alias (`v.Page`), and errors and
  the result's columns use the client's text. Rows read row by row are ordered by the request's order, then each
  side's key. Union branches join too, in their own `dataSource`, with their own aliases.
  `QueryShaperOptions.MaxJoins` (3, also `QueryLimits.MaxJoins`; 0 turns joins off) caps the joins per source. The
  joined row is `JoinRow<TLeft, TRight>`, a struct in `Steverzag.QueryShaper.Linq`, hidden from IntelliSense like
  `UnionRow`. See "Joins" in `docs/query-shaper.md`.
- Completion and descriptions with joins (091.c): `Complete(TableDataSource, prefix, grouped)`,
  `CompleteWithInMemory(TableDataSource, prefix, grouped)` and `DescribeSource(TableDataSource, from, depth)` on a
  bound shaper offer the source's fields and each alias, then the side's fields after it (`v.`), in the client's
  terms; `grouped: true` completes a grouped table's columns and `having`, on the group of rows (`Average(v.`).
  `FieldDescription.Join` (`JoinKind?`) marks an alias in a description. See "Completing and describing a data
  source" in `docs/query-shaper.md`.
- In-memory conversions (decision 093.7): `ParseInt`, `ParseLong`, `ParseDecimal`, `ParseDouble` (`culture?`) and
  `ParseDate` (`format?`, `culture?`, gives `DateOnly?`) read text, trimmed, and give `null` for empty or unparsable
  text; `Format(format, culture?)` writes a number or date as text. The culture is invariant by default; an unknown
  culture or a bad format is a 400 at the column. The names are QueryShaper's own: registering an in-memory function
  with one of them throws.
- Row sets (decision 093.2–4): `AddRowSets((TContext ctx, string key, CancellationToken ct) => ValueTask<RowSet?>)`
  registers one resolver of text rows the app hands over (`RowSet(Columns, Rows)`), which a table request reads with
  `"dataSource": { "rowSet": "<key>" }` (`TableDataSource.RowSet`). The columns are text, under the app's names; the
  Parse family and the app's in-memory row functions work in filters, `groupBy`, `having`, `let` and orders too, since
  the whole table runs in memory. A key the resolver doesn't return is a 400 at `dataSource.rowSet`, and so is a row
  set past `MaxRowSetRows` (50,000); a bad column name, too many columns (`MaxRowSetColumns`, 64) or a row of the
  wrong width throws. Rows are read through the new async entry points: `IQueryShaper.QueryTableAsync` (which the EF
  add-on's `TableAsync(request)` now calls), `CompleteAsync`, `CompleteWithInMemoryAsync` and `DescribeSourceAsync`,
  all with default implementations that fall back to the sync members; the sync ones throw for a row set. Rows come
  through `TextRow` in `Steverzag.QueryShaper.Linq`, hidden like `UnionRow`. See "Row sets" in `docs/query-shaper.md`.
- Blends (decision 093.5–12): `"dataSource": { "blend": [...] }` (`TableDataSource.Blend`, `BlendSide`) reads each side,
  any data source, to its named columns (`groupBy` names the key columns), joins the sides in memory on `on` pairs
  (`JoinKind` gains `Right` and `Full`, for blends only), and runs the rest of the request on the joined rows, naming
  columns `alias.Column`. Three options: `MaxBlendSides` (4), `MaxBlendSideRows` (50,000), `MaxBlendRows` (100,000).
  Read, completed and described through the async entry points only. See "Blends" in `docs/query-shaper.md`.
- Row sets and a blend's top layer compare text ordinally (by character code), the same on every server whatever its
  culture: ordering, `Min`/`Max`, `Compare`, `StartsWith`, `EndsWith` and `IndexOf`.
- The PropertySelectors casts on row sets and blends: a value out of range for `ToInt()` or `ToLong()` is a 400 where it's
  written (`columns[1]`, `groupBy`, `filters`, `having`, `order`, or a side's column), not an `OverflowException`.
- `ValidateAsync(request)`: checks a table request that names its data source, row sets and blends included, without
  reading rows (a row set resolver is asked for its columns only). See "Checking a request without running it".

### Upgrade notes

From 0.9 and 0.10, wrap where the rows come from in `dataSource`, in the request and in each union branch:

```json
// before
{ "source": "Leads", "columns": ["Id"] }
{ "union": [{ "source": "Leads", "columns": { "N": "Id" } }, { "source": "Tours", "columns": { "N": "Id" } }], "columns": ["N"] }

// after
{ "dataSource": { "source": "Leads" }, "columns": ["Id"] }
{ "dataSource": { "union": [{ "dataSource": { "source": "Leads" }, "columns": { "N": "Id" } },
                            { "dataSource": { "source": "Tours" }, "columns": { "N": "Id" } }] }, "columns": ["N"] }
```

In C#, `new TableRequest { Source = "Leads" }` becomes `new TableRequest { DataSource = new() { Source = "Leads" } }`,
and `new UnionBranch { Source = "Leads" }` becomes `new UnionBranch { DataSource = new() { Source = "Leads" } }`. A
client that reads error paths updates them as listed under Breaking.

## [0.10.0-preview] - 2026-12-05

Depends on Steverzag.PropertySelectors `[0.9.0-preview, 0.10.0-a)`, for `SelectorMembers` (decision 090) and
`FunctionSet.Hint`. Additive; package validation passes against `0.9.0-preview`. Added: relations between named
sources (decision 090). Changed: the message for `Previous`, `Next` and in-memory functions used outside a table's
columns.

### Added

- Relations between named sources (decision 090): `AddRelationMany` and `AddRelationOne` on the configuration builder
  give a row type a member that reads the matching rows of a registered source, with its row restrictions
  (`Visits|Count()`, `Contact.Email`), on a shaper bound with `WithContext`. `QueryShaperOptions.MaxRelationDepth`
  (3, also `QueryLimits.MaxRelationDepth`) caps their nesting; `FieldDescription.Relation` (`RelationKind.Many` /
  `One`) marks them in descriptions.

### Changed

- `Previous`, `Next` or an app's in-memory function used outside a table's columns (a filter, an order, `having`, a
  DTO map) gives "'Previous' can't be used here. It's computed after the rows are read, so it can only be used in a
  table's columns." instead of "Unknown function 'Previous'. 'Previous' exists, but can't be used here." Same path and
  status (Shapely Shop finding N13).

## [0.9.0-preview] - 2026-12-05

Depends on Steverzag.PropertySelectors `[0.8.0-preview, 0.9.0-a)`, for function sets (decision 088).
Additive; package validation passes against `0.8.0-preview`. Added: `Validate` (decision 087, from the Shapely Shop
finding N12), `Previous(n)` / `Next(n)` and in-memory functions (decision 088), named sources and unions (decision
089). Fixed: string filters and the base search on a `null` string in memory.

### Added

- **`shaper.Validate(source, request)`** for a `QueryRequest` and **`shaper.Validate(source, tableRequest)`** for a
  `TableRequest`, in the root namespace: every check `Page` / `Table` would make, page included, with the same
  `QueryRequestException`s at the same paths, without reading the source. For checking a saved view when it's stored,
  without `QueryShaperPipeline`. See "Checking a request without running it" in `docs/query-shaper.md`.
- **`Previous(n)` and `Next(n)` in table columns** (decisions 084 and 088): `Sum(Amount)|Previous()`, the percent change
  `(Sum(Amount) - Sum(Amount)|Previous()) / Sum(Amount)|Previous() * 100`. The database parts are read once each, the
  rest runs after reading; a row with no neighbor, and a division by zero there, give `null`. A grouped table without
  an order is ordered by its keys. Not in filters, orders, `having` or DTO maps (a 400, or an error when the map is
  registered). See "Values from neighbor rows" in `docs/query-shaper.md`.
- **In-memory functions** (decision 088): `builder.AddInMemoryFunction(name, signatures, options)` and
  `builder.AddInMemoryFunctions(assembly)` (types implementing the new `Extensibility.IInMemoryFunctionSelector`), for
  per-row work after reading, in table columns only.
- `QueryShaperOptions.MaxNeighborOffset` (12) caps how far a column reaches; also in `QueryLimits`.
- `IQueryShaper.CompleteWithInMemory<T>(prefix)` and `CompleteWithInMemory(Type, prefix)`: completion for table columns,
  in-memory functions included. Default interface members that throw `NotSupportedException`, as for `Complete`.
- `TableQuery.ForPage(page)`, returning a `TablePageQuery` (`Count`, `Rows`, `ToPage(rows, total)`): what a table reader
  reads for one page. `Table` and the EF add-on's `TableAsync` use it.
- **Named sources** (decision 089): `builder.AddSource(name, (TContext ctx) => query)` registers a table a request may
  name in the new `TableRequest.Source`; `shaper.WithContext(context)` binds a shaper to the request's context, and
  `shaper.QueryTable(request)`, `shaper.Table(request)` and `shaper.Validate(request)` read the named source. A
  missing, unknown or unbound `source` is a 400 at `source` that lists no names. `DescribeSources()` and
  `DescribeSource(name, from, depth)` describe the catalog (new `SourceDescription`). The new `IQueryShaper` members are
  default interface members that throw `NotSupportedException`. See "Named sources" in `docs/query-shaper.md`.
- **Unions** (decision 089): `TableRequest.Union`, a list of `UnionBranch` (`source`, `columns` by alias, `filters`),
  appended with `Concat` into the new `Linq.UnionRow` (typed slots, hidden from IntelliSense). The rest of the request
  uses the aliases; column types are settled across branches (integers to `long`, integer + `decimal` to `decimal`,
  enums by name); `search` applies per branch; a per-row union is ordered by branch and each source's key.
  `QueryShaperOptions.MaxUnionColumns` (20) and `MaxUnionBranches` (10), also in `QueryLimits`. See "Unions" in
  `docs/query-shaper.md`.

### Changed

- `TableQuery.Rows` throws `NotSupportedException` when a column is computed after reading; tables without such a
  column are unchanged.
- `QueryTable(source, request)`, `Table`, `TableAsync` and `Validate` with a source reject a request that names a
  `source` or a `union`: a 400 at that field. Requests without the new fields are unchanged.
- **Dependency:** Steverzag.PropertySelectors `0.8.0-preview` (function sets).

### Fixed

- In memory (LINQ to objects), the string filter conditions and the base search threw `NullReferenceException` on a
  `null` string. Now `null` never matches, and the negations (`NotEquals`, `DoesNotContain`, …) match it, as SQLite,
  SQL Server and PostgreSQL do. Database queries are unchanged.

## [0.8.0-preview] - 2026-12-04

Depends on Steverzag.PropertySelectors `[0.7.0-preview, 0.8.0-a)`, for `SelectorNames` (grammar 0.6).
Additive; package validation passes against `0.7.0-preview`. Added: request variables and tables (decision 083), the
new names of decision 086. Deprecated: the `Group…` API and the old `Apply…` names (see the upgrade notes).

### Added

- **Request variables, `let`** (decision 083): `"let": { "total": "Sum(Quantity)", "min": "50", "avg": { "selector":
  "Average(Price)", "over": "all" } }`, used in the request's filters and orders as `:name`. A literal is sent as a
  query parameter with its own type; an aggregate is a subquery over the filtered rows (the default) or all rows,
  computed once and before the page and the cursor. A filter can't use a variable over the filtered rows. Errors are
  `QueryRequestException`s at `let.<name>`, or at the field that uses a name. See "Request variables" in
  `docs/query-shaper.md`.
- `QueryRequest.Let`, `QueryVariable` (with a JSON converter for the string shorthand), `VariableRows`,
  `QueryShaperOptions.MaxVariables` (10) and `QueryLimits.MaxVariables`.
- **Tables, one request for custom reports** (decision 083.6–7): `TableRequest` (`let`, `search`, `filters`, optional
  `groupBy`, `columns`, `having`, `order` by column, `page`), applied by `IQueryShaper.QueryTable` (a default
  interface member) and read by `Table`, as a `TablePage` / `TableQuery` of `TableColumn`s
  (`TableColumnKind`: `Value`, `Key`, `Aggregate`) and `object?[]` rows. Without `groupBy`, each column is read on one
  row (`Quantity * 100 / :total`) and the default order, or `QueryTable`'s `fallbackOrder`, breaks ties; a root
  aggregate as a column is rejected with a hint to use `let`, and so is `having`. With `groupBy`, it works as
  `GroupRequest` did, plus `let`: a variable over the filtered rows can be used in `having`. `MaxAggregates` caps
  `columns` in both modes. See "Tables (custom reports)" in `docs/query-shaper.md`.
- **New names** (decision 086), with the old ones kept as `[Obsolete]` forwarders (see the upgrade notes):
  `IQueryShaper.Search`, `Filter`, `Order`, `Query` and `Complete` (default interface members over the old abstract
  ones, so a hand-written shaper keeps compiling); the `Page`, `CursorPage` and `Table` extensions; and in
  `Steverzag.QueryShaper.Linq`, `Where`, `WhereSearch`, `OrderBy`, `GroupBy`,
  `Having`, `SelectValues` and `Map`.
- `IQueryShaperPipeline` and `QueryShaperPipeline.For(shaper)` in `Steverzag.QueryShaper.Extensibility`: the steps
  the paging extensions use (`ForPaging`, `ForCursor`, `ResolvePage`, `ResolveGroupPage`), moved off `IQueryShaper`.
  The registered shaper implements it; for a shaper that doesn't, `For` adapts its old members.

### Deprecated

- `GroupRequest`, `GroupOrder`, `GroupedQuery`, `GroupedPage`, `GroupColumn`, `GroupColumnKind`,
  `IQueryShaper.ApplyGrouped` and `ApplyGroupedPaged` are `[Obsolete]` (a warning, an error under
  `TreatWarningsAsErrors`) and still work; they'll be removed in a later release.
- The `Apply…` names and `Next` (decision 086), listed in the upgrade notes, are `[Obsolete]` forwarders with the same
  behavior, and will be removed before 1.0 together with the `Group…` API. The combined
  `FilteringExtensions.ApplyFilters(lookups, search, filters)` has no single replacement: chain
  `WhereSearch(lookups, search).Where(filters)`.

### Upgrade notes

Renamed by decision 086. Each old name still works, with an obsolete warning naming the new one; the behavior is the
same. A method named `Query…` returns a query that hasn't run; a method named after a result (`Page`, `CursorPage`,
`Table`) runs it; the trusted layer in `Steverzag.QueryShaper.Linq` uses LINQ's verbs and skips the shaper's checks.

| Old | New |
|---|---|
| `shaper.Apply<T>`, `shaper.Apply<TIn, TOut>` | `shaper.Query<T>`, `shaper.Query<TIn, TOut>` |
| `shaper.ApplySearch`, `ApplyFilters`, `ApplyOrder` | `shaper.Search`, `Filter`, `Order` |
| `shaper.Next<T>`, `Next(Type, prefix)` | `shaper.Complete<T>`, `Complete(Type, prefix)` |
| `shaper.ApplyPaged`, `ApplyCursorPaged` | `shaper.Page`, `CursorPage` |
| `shaper.ApplyPagedAsync`, `ApplyCursorPagedAsync` (EF add-on) | `shaper.PageAsync`, `CursorPageAsync` |
| `shaper.ApplyForPaging`, `ApplyForCursor`, `ResolvePage`, `ResolveGroupPage` | `QueryShaperPipeline.For(shaper).ForPaging`, `ForCursor`, `ResolvePage`, `ResolveGroupPage` |
| `query.ApplyLogicsFilter` | `query.Where` |
| `query.ApplyBaseFilter` | `query.WhereSearch` |
| `query.ApplyFilters(lookups, search, filters)` | `query.WhereSearch(lookups, search).Where(filters)` |
| `query.ApplyOrder` | `query.OrderBy` |
| `query.ApplyGrouping`, `ApplyHaving` | `query.GroupBy`, `Having` |
| `query.ApplySelect(selectors)` | `query.SelectValues(selectors)` |
| `query.ApplySelect<TIn, TOut>(mapper)` | `query.Map<TIn, TOut>(mapper)` |

A hand-written `IQueryShaper` keeps compiling: it still implements the old abstract members, and the new names call
them. Implement `IQueryShaperPipeline` on it as well to skip the adapter `QueryShaperPipeline.For` puts around it.

From `GroupRequest` to `TableRequest`:
- Bind `TableRequest`, and call `Table` (or the EF add-on's `TableAsync`, or `QueryTable`).
- Rename the JSON's `aggregates` to `columns`; `groupBy`, `having`, `order` and `page` are unchanged. A client that
  still sends `aggregates` has it ignored (the request then returns the keys only), so move the clients with the
  endpoint.
- Error paths follow the JSON: an error that was at `aggregates[i]` is at `columns[i]`. A server that keeps its own
  `aggregates` JSON and translates it to a `TableRequest` should translate the paths back. (Note added after the
  release, Shapely Shop N11.)
- `GroupColumn` → `TableColumn`, `GroupColumnKind` → `TableColumnKind` (which adds `Value`), `GroupedPage` →
  `TablePage`, `GroupedQuery` → `TableQuery`, `GroupOrder` → `TableOrder`. A grouped table serializes as a
  `GroupedPage` did.
- A request with no `groupBy` was an error at `groupBy`; it's now a per-row table, and an error at `columns` only
  when it has no columns. The caps' messages say "table" instead of "grouped request".

### Changed

- A serialized `QueryRequest` now writes `"let":{}`, as it writes empty `filters` and `order`.
- A cursor carries the request's variables: a next page asked with different `let` is rejected at `page.after`.

## [0.7.0-preview] - 2026-12-03

Depends on Steverzag.PropertySelectors `[0.6.0-preview, 0.7.0-a)`, whose namespaces also moved.
Breaking: the namespaces (decision 082). Added: cursor (keyset) paging (decision 081).

### Breaking

- **Namespaces follow scenarios** (decision 082). No behaviour change; update `using`s:
  - `Steverzag.QueryShaper` now holds everything a client request uses, moved from `Aggregating`, `Describing`,
    `Exceptions`, `Filtering`, `Ordering` and `Pagination`: the filter tree, orders, pages (`PaginatedList`,
    `CursorPage`, `GroupedPage`, `GroupedQuery`, `GroupColumn`), descriptions, exceptions and `SearchText`. An endpoint
    usually needs only `using Steverzag.QueryShaper;`.
  - `Steverzag.QueryShaper.Linq` holds the trusted layer, which skips the guard rails: `FilteringExtensions`,
    `OrderingExtensions`, `PaginationExtensions`, `QueryableExtensions`, and `GroupByKeys`, `SelectResult`,
    `SelectValue`. It's kept out of the root so an endpoint isn't offered these methods.
  - `Steverzag.QueryShaper.Configuration.Filtering`, `.Mapping` and `.Ordering` are merged into
    `Steverzag.QueryShaper.Configuration`.
  - `AddQueryShaper` moves to `Microsoft.Extensions.DependencyInjection`.

### Added

- Cursor (keyset) paging (decision 081): `ApplyCursorPaged<T>` / `<TIn, TOut>` read a page after `page.after`, the
  previous page's `NextCursor`, as a `CursorPage<T>` (`Items`, `NextCursor`, `HasMore`, `PageSize`; no total count).
  The order ends in a unique key (the default order in the core), nulls go where `OrderNulls` says or last, and the
  cursor's values reach SQL as parameters. A cursor made for another order is a 400 at `page.after`. Filters may
  change between pages. See "Cursor paging" in `docs/query-shaper.md`.
- `IQueryShaper.ApplyForCursor<T>` and `<TIn, TOut>`, default interface members that build the query for the EF
  add-on's `ApplyCursorPagedAsync`, with `CursorQuery<T>` and `CursorRow<T>`.
- `PageRequest.After`. Not written to JSON when null, so a request serializes as before.

### Changed

- An endpoint that pages by number (`ResolvePage`, `ResolveGroupPage` and the methods that call them) rejects a
  non-empty `page.after`: "This endpoint pages by number, not by cursor." Before, an unknown `after` was ignored.

## [0.6.0-preview] - 2026-12-03

Depends on Steverzag.PropertySelectors `[0.5.0-preview, 0.6.0-a)`, for conditions and `If` / `Switch` (its decisions
079 and 080). Nothing breaks; the minor moves because the PropertySelectors range does (decision 032).

### Added

- Condition fields: with PropertySelectors' conditions (its decision 079), a `field`, `order`, `groupBy` or map can be
  a `bool` condition such as `Price > Cost` or `Status == "Active" && Reviews|Count() > 2`, filtered with
  `Equals true`. Its literals reach SQL as parameters. "Condition fields" in `docs/query-shaper.md` says when to use
  one instead of the `FilterNode` tree.
- `FieldDescription.Operators` and `QueryDescription.Operators`: the operators a condition field can use after each
  field, from `OperatorCatalog.After`. `Next` returns the operators that can follow the text typed so far.

## [0.5.0-preview] - 2026-12-02

Depends on Steverzag.PropertySelectors `[0.4.0-preview, 0.5.0-a)`, for grammar 0.4 (its decision 077).

### Breaking

- Every selector a request or a configuration names (`field`, `order`, `groupBy`, `aggregates`, `having`, search
  lookups, `ForMember` maps) uses grammar 0.4: functions by name with `()`, as in `Reviews.Stars|Average()|Round(2)`.
  A request in the old form is a `QueryRequestException` at the field's path (`filters[0].field`), with the name to
  write: "'$FN_MATH_ROUND' is the old syntax. Write 'Round()'." Saved requests and reports need rewriting.
- The selector text the shaper reports, such as `IMapper.Describe`'s `Selector`, `DescribeColumns` and the functions
  `Next` offers, uses the new names.

### Changed

- The grouping error's suggestion writes the new form: "Aggregate it, for example 'Quantity|Sum()'."

## [0.4.0-preview] - 2026-12-01

Depends on Steverzag.PropertySelectors `[0.3.0-preview, 0.4.0-a)`, for null propagation (its decision 076).

### Breaking

- A selector whose value can be null is now typed nullable (PropertySelectors decision 076, Shapely Shop findings N4
  and N6), which QueryShaper follows everywhere:
  - `OrderNulls` moves these values: `Reviews.Stars|$FN_AGGR_AVG|$FN_MATH_ROUND(2)` and `Category.Parent.Id` sort their
    nulls where it says, where they used to keep the database's order.
  - `IsEmpty` / `IsNotEmpty` work on them, as "is null" (and, for a number, "is null or 0", decision 008), where they
    used to be rejected or mean "equals 0" and miss the nulls. `DescribeFields` and `DescribeColumns` report the
    nullable type and offer `IsEmpty`.
  - A map that fills a non-nullable DTO member from such a selector (`ForMember(d => d.ParentId, "Category.Parent.Id")`
    into an `int`) is rejected when the map is built: "the source can be null and the destination can't. Make the
    destination nullable (int?)." Before, the map was accepted, and a row with a null failed when it was read.

## [0.3.0-preview] - 2026-12-01

Depends on Steverzag.PropertySelectors `[0.2.0-preview, 0.3.0-a)` (unchanged; PropertySelectors has no new release).

### Breaking

- `IsEmpty` / `IsNotEmpty` on a non-nullable `Guid`, `bool`, date, time or enum field is now rejected like any other
  condition the type doesn't support: a `FilterNotSupportedException` with "Filter condition 'IsEmpty' is not
  supported for type 'DateTimeOffset'.", which a client request reports at `filters[i].condition` (and
  `having[i].condition`). It used to be a `FilterConditionAndValueNotSupportedException` at `filters[i].value`,
  although the request sends no value, with a different message per type (Shapely Shop finding N1). A missing value
  for `Equals` on a non-nullable enum is still reported at `value`.

### Added

- `QueryShaperOptions.OrderNulls`, a `NullsPosition?` (`First`, `Last`): where every order the shaper builds puts null
  values, whatever the direction, the same on every provider. PostgreSQL otherwise sorts nulls as the largest value and
  SQL Server and SQLite as the smallest (Shapely Shop finding N5). It covers a request's order, the default order and
  tie-breakers, and grouped requests. Built as a sort on "is null" before the value; a value that can't be null is
  ordered as before. `null`, the default, changes nothing, and the `ApplyOrder` extensions don't use it (decision 073).
- `QueryShaperOptions.MaxGroupPageSize` and `DefaultGroupPageSize`: a grouped request's page caps, apart from the
  grids', so a report can ask for every group (`"page": { "size": 500 }`) without raising `MaxPageSize` (Shapely Shop
  finding N3). Not set, they use `MaxPageSize` and `DefaultPageSize` as before. `ApplyGroupedPaged` and the EF
  add-on's `ApplyGroupedPagedAsync` use them through the new `IQueryShaper.ResolveGroupPage`, a default interface
  member that falls back to `ResolvePage`. `QueryLimits` reports both, as `init` properties so its constructor is
  unchanged (decision 074).
- `IQueryShaper.Next<T>(prefix)` and `Next(Type, prefix)`: selector completion, what `MemberFilter.Next` returns,
  under the shaper's own member filter. A shaper from `IQueryShaperFactory.Create` answers under the filter its
  requests are checked against, so an app no longer recombines the global and per-caller filters itself. A prefix that
  doesn't parse is a `QueryRequestException` at `prefix`. Default interface members, like `DescribeFields`
  (decision 075, Shapely Shop finding N2).

## [0.2.0-preview] - 2026-12-01

Depends on Steverzag.PropertySelectors `[0.2.0-preview, 0.3.0-a)`.

### Breaking

- A filter `field` that isn't a valid selector (`"Name|"`, `"Name|$FN_NOPE"`) no longer fails while the request
  binds. It used to be a `JsonException` at `$.filters[0]` with "(at 'field' in this filter)" in the message, while
  an unknown property in the same place, and any error in an order's `field`, was a `QueryRequestException` at the
  field (Shapely Shop finding 17). Now every selector error is a `QueryRequestException` at its field
  (`filters[0].field`). The bound `ConditionNode` keeps the text, and reading its `Field` throws the
  `SelectorParseException`. A `field` that isn't a string still fails at binding (decision 062).

- A search configured from lookups (`ConfigureSearch<T>(["Name", "Email"])`) looks only in the lookups the shaper's
  member filter allows, the global one or a factory-created shaper's. A lookup the filter hides used to be searched
  anyway, so a caller who couldn't filter on `Email` could still find a row by its email (Shapely Shop finding 7).
  If the filter hides every lookup, a non-blank search is a `QueryRequestException` at `search` ("Searching Customer
  isn't allowed."), and `DescribeFields` / `DescribeColumns` report `Searchable = false`. A search written as an
  expression and the `ApplyBaseFilter` extensions aren't checked (decision 060).

- `IMapper` has a new member, `Describe<TIn, TOut>()`. Only a class that implements `IMapper` itself is affected;
  the library's `Mapper` implements it (decision 053).
- On a grouped query, `ApplySelect` rejects a selector that isn't one value per group, such as `"Subtotal"` without
  an aggregate, with `ArgumentException`. It used to return every row's value for each group, so the whole column was
  loaded and returned (Shapely Shop finding 12). Aggregate it instead: `"Subtotal|$FN_AGGR_SUM"`.
- An order on a collection (`Tags`, `Reviews.Stars`) or an object (`Category`) is a `QueryRequestException` at
  `order[i].field`, whatever `UnsortableTypes` holds: "'Tags' can't be ordered: it's a collection of string values.
  Order by one value per row, such as 'Tags|$FN_AGGR_COUNT'." Most failed in EF when the query ran (a 500), but
  SQLite ordered a primitive collection by its JSON text without an error. `ApplyOrder` now accepts exactly what
  `DescribeFields` reports as `Sortable`; a `byte[]` counts as one value and is now `Sortable` there.

### Added

- `QueryShaperOptions.UnsupportedConditions`, a set of `UnsupportedCondition(Type, FilterCondition)`: a filter whose
  field type and condition are in it is a `QueryRequestException` at `filters[i].condition` (also in a grouped
  request's `having`), instead of a 500 or the wrong rows when the query runs. Empty by default; the EF add-on's
  `ProviderUnsupportedConditions` fills it. `DescribeFields` and `DescribeColumns` leave those conditions out
  (decision 071).
- An accent-insensitive search, opt-in: `ConfigureSearch<T>(lookups, caseSensitive, ignoreAccents: true)`, and the
  same overload on `BaseSearchConfiguration.Configure<T>`, `ApplyBaseFilter` and `CreateBaseSearchLambdaExpression`.
  `jose` finds `José`, `muller` finds `Müller`, `lodz` finds `Łódź`. Each lookup and the text are wrapped in the new
  `SearchText.FoldAccents`, which runs in memory; on EF Core, register the EF add-on's `UseAccentInsensitiveSearch()`
  (PostgreSQL and SQL Server; not SQLite) (decision 067, Shapely Shop finding 8).
- Grouped requests from clients: `IQueryShaper.ApplyGrouped<T>(source, GroupRequest)` and `ApplyGroupedPaged`. A
  `GroupRequest` binds from JSON (`search`, `filters`, `groupBy`, `aggregates`, `having`, `order` by column number,
  `page`). It's checked like a grid request, against the member filter and the caps, with every error a
  `QueryRequestException` at its part (`groupBy[0]`, `aggregates[1]`, `having[0].field`, `order[0].column`). The order,
  filters on the groups, count and page run in the database, with the keys as tie-breakers. The result, a
  `GroupedPage`, lists the columns once with their types and returns one array of values per group. New options
  `MaxGroupKeys` (5) and `MaxAggregates` (20). `ApplyGrouped` is a default interface member, so a hand-written
  `IQueryShaper` still compiles and throws `NotSupportedException` (decision 064, Shapely Shop finding 13).
- `ApplyHaving(filters)` on a grouped query, for trusted code: keeps the groups whose aggregates pass the filters, as
  SQL `HAVING`, between `ApplyGrouping` and `ApplySelect` (decision 064.9).
- `IQueryShaper.DescribeFields<T>(from, depth)` returns a `QueryDescription`: the fields a client may send for `T` under the
  shaper's member filter, each with its selector, types, conditions, whether it can be ordered, whether it can be a
  grouped request's key (`Groupable`) and the functions that can follow, plus the request caps (`QueryLimits`, grouped
  requests' `MaxGroupKeys` and `MaxAggregates` included) and whether a search is configured. A factory-created shaper describes under its
  own filter; `from` loads the tree further, also after a function. A default interface member, so a hand-written
  `IQueryShaper` still compiles and throws `NotSupportedException` (decision 058, Shapely Shop design note A).
- `IQueryShaper.DescribeColumns<TIn, TOut>()` returns a `ColumnsDescription`: every column a map fills, with its selector
  and whether the shaper's member filter accepts it (`Queryable`), and then its conditions and `Sortable`. Also a
  default interface member (decision 059).
- `FilterConditions.For(Type)`: the filter conditions a field of that type accepts, from the same rules the filter
  builder uses, and `MappedMember.Conditions` for a mapped column. A UI can offer only conditions that work instead of
  keeping its own table (decision 054, Shapely Shop design note A).
- `IMapper.Describe<TIn, TOut>()` returns a `MapDescription`: each destination property a map fills, the source
  selector that fills it (as text a client can send as a `field`), its types, and whether `ForMember` or the
  same-name rule fills it. A UI can read the column → selector table from the map instead of repeating it
  (decision 053, Shapely Shop finding 14).
- `IQueryShaperFactory.Create(MemberFilter)`, registered by `AddQueryShaper`: a shaper with a member filter chosen per
  request, such as per role or tenant, added to `QueryShaperOptions.MemberFilter` (a member must pass both). Options,
  maps, searches and default orders are shared (decision 052, Shapely Shop finding 9).
- Single-value filters on `DateTimeOffset` and `DateTimeOffset?`: the comparisons, `Equals`, `NotEquals`, and
  `IsEmpty` / `IsNotEmpty` on the nullable form. Values compare as instants and are sent as UTC, which Npgsql requires
  for `timestamptz`. Before, every one of these was a 400 (Shapely Shop finding 3). SQLite translates only `Equals` /
  `NotEquals` on this type.
- `IsEmpty` / `IsNotEmpty` on a reference navigation (an entity such as `Order.Shipment`): "there is no related row"
  and "there is one", translated to `IS NULL` / `IS NOT NULL`. Before, they were a 400 (Shapely Shop finding 5).

### Fixed

- `In`, `NotIn`, `ContainsAny` and `ContainsAll` on a `TimeSpan` missed negative values on PostgreSQL: the list was
  inlined, and Npgsql writes `-2.06:07:08.5` as `INTERVAL '-2 06:07:08.5'` (minus two days plus six hours). A
  `TimeSpan` list is now one scalar parameter per value, on every provider (decision 072).
- `ForMember` on a destination property declared on a base class was silently ignored, and the same-name rule was
  applied instead (Shapely Shop finding 1). A map that can't convert a member now names the map, the member and the
  source in the error.
- `FilterNotSupportedException` named types by their CLR names (``'Nullable`1'``, ``'IEnumerable`1'``). It now writes
  them as C# does (`'DateTimeOffset?'`, `'IEnumerable<int>'`) (Shapely Shop finding 4). The other messages now do
  too: filter values ("is not a valid char", "is out of range for type byte", "cannot be used for type int"), enum
  values, the mapper ("Make the destination nullable (int?)"), and the missing search, map and default order errors,
  whose `ConfigureSearch<…>` hint is now valid C# for a generic type.
- `ApplyGrouping` on objects in memory (LINQ to objects) made one group per row, because `GroupByKeys` compared by
  reference. It is now a `sealed record`, so its slots compare by value (`Equals`, `==`) and it groups as the
  database does. Queries that EF Core translates are unaffected.

## [0.1.0-preview] - 2026-11-27

First preview. Targets `net9.0`, which is out of support; the targets move at 1.0 (decision 037).
Depends on Steverzag.PropertySelectors `[0.1.0-preview, 0.2.0-a)`.

### Added

- **Client requests:** `QueryRequest` (search, filters, order, page), which binds from JSON with no setup, and the
  injected `IQueryShaper` (`Apply`, `ApplyPaged`, `ApplySearch`, `ApplyFilters`, `ApplyOrder`, `Map`,
  `ResolvePage`). Every error in a request is a `QueryRequestException` with the `Path` of the error.
  `condition`, `connector` and `direction` are read by name only, also when the app adds `JsonStringEnumConverter` to
  its JSON options.
- **Guard rails** in `QueryShaperOptions`: `DefaultPageSize` and `MaxPageSize`, `MaxFilters`, `MaxListValues`,
  `MaxOrders`, `MaxSearchLength`, a `MemberFilter` allow-list, and `UnsortableTypes`. A hidden member is reported as
  "not found", so a client can't tell it exists.
- **Filtering:** a `FilterNode` tree with And/Or groups and 20 conditions (comparisons, text, emptiness, `In`/`NotIn`,
  and `Contains*` over collections). Client values are sent as SQL parameters, so EF Core compiles one query per shape.
- **Base search** over the string lookups configured per type (`ConfigureSearch<T>`). It ignores case by default;
  `caseSensitive: true` opts out. On SQLite only ASCII letters fold.
- **Ordering, pagination, grouping and aggregates:** `ApplyOrder`, `Paginate`, `ApplyGrouping`, `ApplySelect`.
- **Stable pages:** `ConfigureDefaultOrder<T>` orders a request that has no order, and breaks ties after one that does.
  `ApplyPaged` throws `InvalidOperationException` when nothing orders the rows, instead of paging in an undefined order.
- **Configuration:** `QueryShaperConfiguration`, `AddQueryShaper<T>()`, and selector-based maps
  (`AddMap<TIn, TOut>`, `ForMember`).
- The extension methods (`ApplyLogicsFilter`, `ApplyBaseFilter`, `ApplyOrder`, `ApplySelect`, `Paginate`) are for
  trusted input built in code, and have no guard rails.
