# Building a report builder

A report built in a UI, where the user picks the columns, groups and combines sources, takes a `TableRequest`. This
guide goes from one table to reports over several sources and databases. The request's parts and the result are in the
[request reference](../reference/requests.md#tablerequest); for a report whose columns the server fixes, use a DTO and
`PageAsync` instead.

- [A table over one source](#a-table-over-one-source)
- [Values from neighbor rows](#values-from-neighbor-rows)
- [In-memory functions](#in-memory-functions)
- [Named sources](#named-sources)
- [Stores](#stores)
- [Unions](#unions)
- [Relations](#relations)
- [Joins](#joins)
- [Row sets](#row-sets)
- [Blends](#blends)
- [Several databases](#several-databases)
- [Column types of unions and blends](#column-types-of-unions-and-blends)
- [Completing and describing a data source](#completing-and-describing-a-data-source)
- [Checking a saved report](#checking-a-saved-report)

## A table over one source

The endpoint passes the rows; the request picks the columns:

```csharp
app.MapPost("/reports/order-lines", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.TableAsync(db.OrderLines.Where(l => l.TenantId == tenant), request, ct));
```

```json
{
  "let":     { "total": "Sum(Quantity)" },
  "filters": [{ "field": "Order.Status", "condition": "Equals", "value": "Delivered" }],
  "columns": ["Product.Name", "Quantity", "Quantity * 100 / :total"],
  "order":   [{ "column": 2, "direction": "Descending" }],
  "page":    { "index": 1, "size": 20 }
}
```

The same endpoint serves a grouped report; a builder that toggles "group by" keeps one request type and one renderer:

```json
{
  "groupBy": ["Product.Vendor.Name"],
  "columns": ["Sum(Quantity * UnitPrice)", "Count()"],
  "having":  [{ "field": "Count()", "condition": "GreaterThan", "value": 5 }],
  "order":   [{ "column": 1, "direction": "Descending" }]
}
```

A column can also count, order or take part of a group's rows: `Count(Returned) * 100 / Count()` is the share returned, and
`OrderByDescending(Quantity)|Take(3)|Sum(Quantity)` the three largest lines. See
[selectors over related rows](../reference/requests.md#selectors-over-related-rows).

`shaper.QueryTable(source, request)` builds the same without reading a page: it returns the `Columns` and the ordered
`Rows` query, for a reader of your own.

## Values from neighbor rows

A column can compare a row with the rows around it: `Amount|Previous()` is the previous row's amount,
`Sum(Amount)|Previous(4)` over `groupBy: ["Year", "Quarter"]` the same quarter last year, and the percent change is
built with the usual grammar:

```json
{
  "groupBy": ["Year", "Quarter"],
  "columns": ["Sum(Amount)", "((Sum(Amount) - Sum(Amount)|Previous()) / Sum(Amount)|Previous() * 100)|Round(1)"]
}
```

- **Computed after reading.** EF Core doesn't translate `LAG` / `LEAD`, so the database reads each part once
  (`Sum(Amount)` above, however often it appears), and the rest of the column runs in memory. `n` is an integer literal
  from 1 (default 1).
- **Nulls.** A row with no neighbor at that offset gives `null`, and so does a division by zero. The column's type is
  nullable.
- **Order.** Neighbors follow the table's order: the request's, then the default order (without `groupBy`) or the keys
  (with it), so a grouped table needs no explicit order.
- **Paging.** The readers read `n` rows before and after the page; the counts are those of the whole result.
  `MaxNeighborOffset` (12) caps how far a column may reach, nesting included (`Previous(7)|Previous(6)` reaches 13).
- **Columns only.** Filters, orders and `having` run in the database, before the values exist, so they don't accept
  `Previous` / `Next`. Ordering by such a column is a 400 ("… is computed after the rows are read, so it can't be
  ordered. Order by a column it's computed from."), and so is using one inside an aggregate's argument
  (`Sum(Amount|Previous())`). A DTO map can't use them either.
- **Reading.** `TableQuery.Rows` can't hold these values and throws `NotSupportedException` for such a table. A reader
  for another provider uses `table.ForPage(page)`: read its `Rows` (the page and the rows around it) and pass them to `TryToPage(rows, out var
  result)`. If it returns `false`, the rows don't give the total: count its `Count`, and pass both to `ToPage(rows, total)`. `TableAsync`
  does exactly that, for every table.

## In-memory functions

`Previous` and `Next` are QueryShaper's in-memory functions. An app adds its own, for per-row work the database can't
do, such as formatting a date (for one that runs in the query, use
[`AddFunction`](configuration.md#your-own-functions)): they run on each row's own values after reading, in table columns only, under the same
rules as above.

```csharp
b.AddInMemoryFunction("Month", MonthTable);       // "columns": ["OrderedAt|Month(\"yyyy-MM\")"]
b.AddInMemoryFunctions(typeof(Program).Assembly); // types implementing IInMemoryFunctionSelector
```

- The function is written as a table ([custom functions](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/guides/custom-functions.md#register-a-table)).
  Its arguments and piped value are read from the database, literal arguments are passed as written, and the
  function's own expression runs in memory. It can't read the row itself, only those values.
- They live in their own function set (`IInMemoryFunctionSelector`, in `Steverzag.QueryShaper.Extensibility`), so
  `FunctionCatalog` and `Complete` don't list them, and their names can't also be in the main registry. Register them
  through QueryShaper, not the set directly, or they'd run in the database.
- `shaper.CompleteWithInMemory<T>(prefix)` completes a table column and lists them; a suggestion runs in memory when
  `match.Set == SelectorRegistry.Set<IInMemoryFunctionSelector>()` (send that to the client as a flag, not the set).

**Conversions.** QueryShaper's own in-memory functions read text and write it, for data that arrives as text (a row
set) or a report that wants a formatted value:

| Function | On | Gives |
| --- | --- | --- |
| `ParseInt(culture?)`, `ParseLong(culture?)` | text | `int?`, `long?` (thousands separators allowed) |
| `ParseDecimal(culture?)`, `ParseDouble(culture?)` | text | `decimal?`, `double?` |
| `ParseDate(format?, culture?)` | text | `DateOnly?`: with a format, an exact match (`"MMM yyyy"` reads `Jan 2026` as the 1st); without, the culture's parsing, time of day dropped. An offset in the text is ignored: `2026-03-01T00:00:00+05:00` is March 1 |
| `Format(format, culture?)` | a number or a date | text, with .NET's format strings (`"N2"`, `"MMM yyyy"`) |

The text is trimmed, and empty or unparsable text gives `null`, never an error: `"n/a"|ParseDecimal()` is `null`. The
culture is invariant by default; `"es-ES"` reads `1.234,50`. An unknown culture or a bad format is a 400 at the column.
On a database source they run in table columns only; on a row set, everywhere. The casts (`ToInt()`, `ToDecimal()`, …)
take numbers, never text: parse first (`Budget|ParseDecimal()|ToInt()`).

`Format` is QueryShaper's own, not the PropertySelectors function of that name, which requests can't reach. So it takes a culture, and its format is
always text in quotes. In a filter, a `groupBy`, a `having` or a union's branch on a database it's a 400: to filter or group by month, use the parts,
`CreatedAt.Year` and `CreatedAt.Month`. It can't be used inside a `Select` over related rows either.

## Named sources

A report builder with no source fixed per endpoint lets the request choose it. The server registers each source a
request may read, under a name, with the row restrictions it always applies; a request names one in its `dataSource`
and never anything else. Sources are registered in a **store**: one database, with the preset that says what it can run.

```csharp
public class ReportsConfig : QueryShaperConfiguration
{
    protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
        .Store((AppDb db) => db, SqlServerPresets.Default.MappedOnly<AppDb>(), s => s
            .AddSource("Leads", db => db.Leads.Where(l => l.TenantId == db.TenantId))
            .AddSource("Tours", db => db.Tours.Where(t => t.TenantId == db.TenantId)));
}

app.MapPost("/reports", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.WithContext(db).TableAsync(request, ct));
```

```json
{ "dataSource": { "source": "Leads" }, "filters": [{ "field": "Status", "condition": "Equals", "value": "Won" }], "columns": ["RepId", "CreatedAt"] }
```

- **The context.** `IQueryShaper` is a singleton and a source needs the request's `DbContext`, so the endpoint binds the
  shaper per request with `WithContext(context)`. The store's first argument reads its database from that context
  (`(AppDb db) => db` when it's the context itself), and each source's factory gets the database. The bound shaper is
  cheap, keeps the caller's policy (`shapers.Create(policy).WithContext(db)`), and lives for the request only.
- **Request values** (the tenant, the user's region) belong on the `DbContext`, where a global query filter can use them
  too. When they can't go there, make your own context the store's database:
  `Store((ReportContext c) => c, preset, s => s.AddSource("Leads", c => c.Db.Leads.Where(l => l.TenantId == c.Tenant)))`.
- **Async only.** What the client chooses is read through the async entry points: `TableAsync(request)`,
  `CursorTableAsync(request)`, `QueryTableAsync`, `ValidateAsync`, `CompleteAsync`, `DescribeSourceAsync`.
- **The rest is unchanged.** The source's type gets its search, default order and policy, as when the endpoint passes
  the query; on EF Core the primary key breaks ties. Names ignore case.
- **Errors.** No `dataSource`, or one sent to an unbound shaper, is a 400 at `dataSource`; an unknown source is a 400 at
  `dataSource.source`, and the message never lists the catalog, so a client can't probe for names. A `dataSource`
  sent to an endpoint that passes its own query is a 400 at `dataSource` too. A duplicate name throws at startup.
- **A factory that awaits.** When a source's rows depend on something read first, register it with an async factory:

  ```csharp
  .AddSource("TeamLeads", async (db, ct) =>
  {
      var team = await db.Reps.Where(r => r.ManagerId == db.UserId).Select(r => r.Id).ToListAsync(ct);
      return db.Leads.Where(l => team.Contains(l.RepId));
  })
  ```

  It runs once per read, before the request is planned. A relation can't target such a source, since a relation reads
  its target inside the query: the async form gives no handle to pass to one.

Only table requests name sources; a `QueryRequest` maps to a DTO, which a source chosen by the client wouldn't have.

## Stores

A store is one database: its sources, the relations between them, and the preset they're checked against.

```csharp
b.Store((ReportContext c) => c.Sales, SqlServerPresets.Default.MappedOnly<SalesDb>(), s => s
    .AddSource("Customers", db => db.Customers));
```

- **The preset is required.** A request that names a source is checked against its store's preset, with your
  `SelectorPolicy` on top; `o.QueryPreset` doesn't apply to it. For no database rules, as for in-memory lists, pass
  `new QueryPreset()`.
- **The name** is the database type's (`SalesDb`), and descriptions and errors show it. Give one as the first argument
  when clients see it, or for a second store on the same type: `Store("Archive", (ReportContext c) => c.Archive, …)`.
  Two stores with one name throw at startup, also from two configuration classes.
- **One query reads one store:** a union's branches come from one, and a relation stays in its own. Read sources of
  different stores side by side in a [blend](#blends).

### A query of your own in a store

A request that names a source finds its store by the name. A query your endpoint passes uses the shaper's **current**
store, for its preset and its [relations](#relations):

```csharp
shaper.WithContext(db).TableAsync(db.Leads, request, ct);                            // AppDb is a store's database: that store
shaper.WithContext(reports).InStore<SalesDb>().TableAsync(reports.Sales.Leads, request, ct);   // several databases: say which
shaper.TableAsync(db.Leads, request, ct);                                            // no store: o.QueryPreset, no relations
```

| The shaper | Preset | Relations |
|---|---|---|
| not bound | `o.QueryPreset` | no |
| bound to a store's own database | the store's | yes |
| bound to a context that holds several databases, or to one that two stores read | `o.QueryPreset` | no |
| after `InStore<TDb>()` or `InStore("name")`, bound | the store's | yes |
| after `InStore`, not bound | the store's | no, they need the context |

Maps and default orders use that preset too. Forget to pick the store, with no `o.QueryPreset`, and ordinary requests still work; a selector the database can't run is then
a 500, whose message names the store to pick.

`InStore<TDb>()` throws when no store, or more than one, is on `TDb`. A store picked with `InStore` stays picked when
the shaper is bound again. `DescribeFields<T>`, `Complete<T>` and `Policy` follow the current store too.

### Splitting a large store

A store is registered in one `Store` call. To keep each area's sources in its own file, write extension methods on
`StoreBuilder<TDb>`:

```csharp
b.Store((AppDb db) => db, preset, s => s.AddSales().AddMarketing());

public static class SalesSources
{
    public static StoreBuilder<AppDb> AddSales(this StoreBuilder<AppDb> s) => s
        .AddSource("Leads", db => db.Leads)
        .AddSource("Tours", db => db.Tours);
}
```

## Unions

A report over several tables at once ("leads, tours and contracts since June, counted by kind") sends a `union` as its
`dataSource`. Each branch has a `dataSource` of its own (a source with optional joins) and fills the union's columns
with selectors on its rows; the rest of the request runs on the union, unchanged:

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
- **Columns by name.** Every branch fills the same names; write `null` to leave one empty in a branch. The rest of the
  request uses the names like properties (`At`, `Rep|Max()`), and errors and the result use them too.
- **One type per column**, settled across the branches and made nullable; see
  [column types](#column-types-of-unions-and-blends). A `decimal` with a `double` is a 400 at
  `dataSource.union[i].columns.Name`.
- **Each branch is checked as its source:** its columns and `filters` use the source's own fields, under the policy. A
  branch's `filters` apply before its rows are appended; the request's apply to the union. A branch is read in the
  database, so an in-memory function there is a 400 that points to the union's columns.
- **A branch has only `dataSource`, `columns` and `filters`.** Anything else is a 400 at it, with advice for the
  request's own fields (`groupBy`, `order`, … belong to the request).
- **`search`** applies inside each branch with that source's search configuration.
- **Order and pages.** Ordered by the request's order, then by branch, then by each source's key. A source with no key
  and no default order is a 400 there; group the rows instead. Page by number: a cursor isn't offered on a union yet.
- **One query, one store.** Every branch's source is in one [store](#stores), else a 400 at the branch's `source`; read
  sources of different stores side by side in a [blend](#blends).
- **Caps:** `MaxUnionColumns` (20) and `MaxUnionBranches` (10).

## Relations

Two sources the model doesn't relate can be combined when the server declares a relation between them: "how many
visits come from each contact", "the email of each visit's contact". A relation gives a row type a member, written
like a navigation, that reads the rows of another source whose key matches the row's own. `out var` gives a handle to
the source it reads:

```csharp
b.Store((CrmDb db) => db, preset, s => s
    .AddSource("Contacts",  db => db.Contacts.Where(c => c.TenantId == db.TenantId),  out var contacts)
    .AddSource("WebVisits", db => db.WebVisits.Where(v => v.TenantId == db.TenantId), out var visits)
    .AddRelationMany("Visits",  visits,   (Contact c) => c.Id,         v => v.ContactId)
    .AddRelationOne ("Contact", contacts, (WebVisit v) => v.ContactId, c => c.Id));
```

```json
{ "dataSource": { "source": "Contacts" }, "columns": ["Email", "Visits|Count()", "Visits|Max(At)"] }
{ "dataSource": { "source": "WebVisits" }, "groupBy": ["Contact.Source"], "columns": ["Count()"] }
```

- **Many and one.** `AddRelationMany` gives a collection (`Visits|Count()`, `Visits.Page`); `AddRelationOne` the first
  matching row or `null` (`Contact.Email`). A row never disappears through a relation: a contact with no visits has
  `Visits|Count()` = 0. Key a one-to-one relation on a unique value.
- **Anywhere a field goes:** columns, `filters`, `order`, `groupBy`, aggregates, `having`, `let`, union branches, and
  chained (`Visits|First()|Contact.Email`). Each relation is a correlated subquery on the keys.
- **Row restrictions.** The related rows come from the target source, so its restrictions apply.
- **Rows that aren't a source.** To relate a table that requests shouldn't name, pass a function instead of a handle.
  Nothing scopes it but you, so write its restrictions there:
  `.AddRelationMany("Notes", db => db.Notes.Where(n => n.TenantId == db.TenantId), (Contact c) => c.Id, n => n.ContactId)`.
- **In one store.** A relation belongs to the store it's declared in, and two stores may reuse a name. A handle of
  another database doesn't compile; one of another store on the same type throws at startup.
- **Bound shapers only.** A relation builds its query from the bound context, so a shaper needs `WithContext` to offer
  it. A query your endpoint passes gets the relations of the [current store](#a-query-of-your-own-in-a-store). DTO maps
  and search lookups can't use them.
- **Keyed by row type.** A relation applies to every source of its row type in the store, and wherever the row appears.
  Keys may differ only in nullability; a `null` key matches nothing. A bad name or mismatched keys throw at startup.
- **Hiding one.** The policy sees a relation as a property of its row type:
  `SelectorPolicy.All.Except(m => m.Property.Name == "Visits")`.
- **Depth.** `MaxRelationDepth` (3) caps how many relations one field nests.
- **Descriptions** list relations as fields with `Relation = RelationKind.Many` or `One`.

## Joins

A relation gives each row its related rows as a member, so it never adds rows. A report that needs one row per matched
pair ("each contact with each of its visits") joins instead. The `join` list of a `dataSource` follows relations and
model navigations, each under an alias:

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

- **What a join follows.** A relation, or a model navigation (`Orders`, `Order.Product`), from the source or from an
  earlier alias, one step per entry. With `MappedOnly<TDbContext>()` in the preset, only navigations, skip navigations
  and owned collections join; a complex or owned reference is a 400 that says to read it on its row (`Contact.Email`).
  Relations always join. Two tables with no foreign key join through a relation.
- **Aliases.** The source's fields stay bare (`Email`); a side's are `alias.Field` (`v.Page`, `Sum(v.Seconds)`). An
  alias is an identifier, unique in the request and not a member of the source.
- **`kind`** is `inner` (default) or `left`, which keeps an unmatched row once with the side `null`, so a `left` side's
  fields are nullable (`v.Seconds` is `int?`).
- **Joins multiply, as in SQL.** A contact with 5 visits and 3 submissions, joined to both, gives 15 rows. For counts
  per contact, use a relation's aggregates (`Submissions|Count()`) instead.
- **Everything else runs on the joined rows.** `search` uses the source's search, before the join; search a side with
  filters (`v.Page` `Contains`).
- **Rules per side.** Each side is checked as its type, under the policy; a hidden navigation or relation is a 400 at
  `dataSource.join[i].relation`.
- **Order and pages.** Ordered by the request's order, then by each side's key in join order. A joined table pages by
  cursor too.
- **Unions.** A union branch may join, with its own aliases. A `join` next to `union` is a 400: join inside each branch.
- **The cap.** `MaxJoins` (3) per source; `0` turns joins off.

## Row sets

Data the database doesn't hold, such as a sheet a user uploaded, comes in as a row set: text rows the app hands over,
read by key. QueryShaper knows nothing of sheets or uploads; the app gives it column names and rows.

```csharp
b.AddRowSets(async (ReportContext ctx, string key, CancellationToken ct) =>
    key.StartsWith("upload:") && await ctx.Uploads.FindAsync(ctx.UserId, key[7..], ct) is { } sheet
        ? new RowSet(sheet.Header, sheet.Lines)     // IReadOnlyList<string>, IEnumerable<string?[]>
        : null);
```

```json
{ "dataSource": { "rowSet": "upload:spends-2026" },
  "filters": [{ "field": "Spend|ParseDecimal()", "condition": "GreaterThan", "value": 1000 }],
  "columns": ["Month", "Spend|ParseDecimal()"] }
```

- **The key is the app's.** The resolver gives it meaning and decides whether the caller may read it. `null` is a 400
  at `dataSource.rowSet` ("There's no row set 'x'."), the same whether it's missing or not allowed.
- **The columns are text, named by the app.** Each name an identifier, unique ignoring case, at most
  `MaxRowSetColumns` (64), every row one value per name; a row set that breaks this is the app's bug
  (`InvalidOperationException`). Every column is usable: leave out one a client shouldn't see.
- **Everything runs in memory,** so the Parse family works in filters, `groupBy`, `having`, `let` and orders as well
  as columns.
- **A value one row can't give** is what the databases agree on, or a 400 at the part that has it. `Name|Substring(0, 12)` on a shorter name
  is the text there is; a null start or length gives `null`. A date or a number out of range, or a negative length, is a 400.
  A whole number that overflows (`Quantity * 2000000000`) is a 400 too, never a wrong number.
- **Text is compared ordinally**, by character code, the same on every server: "Tools" sorts before "apple". To order
  ignoring case, order by `Column|ToLower()`.
- **Size.** A read takes up to `MaxRowSetRows` (50,000) rows; one more is a 400. `shaper.Limits` gives the caps so an
  upload form can refuse a file before sending it. As a blend side, a row set read whole counts against
  `MaxBlendSideRows` (10,000) too: group it in the side, or raise that cap, to blend a bigger upload.
- **Order, search, paging.** With no order, rows keep the app's order. `search` looks in every column, ignoring case.
  Paging is by number.
- **Not combined.** A row set takes no `source`, `union` or `join`. To combine one with a report, use a blend.
- **Typed rows** the app already has go through `AddSource` with a list (`list.AsQueryable()`),
  in a store with `new QueryPreset()`.

## Blends

A blend joins data sources rather than tables: each side is read on its own to its final rows, the sides are joined in
memory on their columns, and the rest of the request runs on the joined rows. A side can be any data source (a source
with its joins, a union, a row set), so a database report can be joined with an uploaded sheet, or with a report from
another database.

Blends hold their sides in server memory, so they're **off by default**: until the app sets `MaxBlendSides`
(`o.MaxBlendSides = 4`), one is a 400 at `dataSource.blend`, "This endpoint doesn't blend data sources. Send no 'blend'."

```json
{ "dataSource": { "blend": [
    { "as": "sales", "dataSource": { "source": "Orders" }, "groupBy": ["Month"],
      "columns": { "Month": "Month", "Sales": "Sum(Amount)" } },
    { "as": "s", "kind": "full", "on": [["sales.Month", "s.Month"]],
      "dataSource": { "rowSet": "upload:spends-2026" },
      "columns": { "Month": "Month|ParseDate(\"MMM yyyy\")", "Spend": "Spend|ParseDecimal()" } } ] },
  "columns": ["sales.Month|Format(\"MMM yyyy\")", "sales.Sales", "s.Spend", "sales.Sales - s.Spend"] }
```

- **A side** has an alias (`as`), a `dataSource`, named `columns`, and `filters`, `search`, `groupBy` and `having`, as a
  table does; no order or page, since it's read whole. `groupBy` lists the names of the columns that are its keys.
  A side's columns run the in-memory functions, but not `Previous` or `Next`: a side has no order of its own.
- **The join.** From the second side on, `on` lists pairs of an earlier side's column and this side's; `kind` is
  `inner` (default), `left`, `right` or `full`. The pair's types must match (integers of any width match; a date and
  text don't, so convert on a side with `ParseDate` or `Format`). An empty key never matches.
- **The top layer** is the rest of the request, run in memory, with every in-memory function. Every column is
  `alias.Column`, the first side's too, so a column added to another side later can't break a saved report. With no
  order, rows keep the sides' order. `search` on the top layer is a 400 (search each side), and so is a cursor.
- **Errors** point into the side: `dataSource.blend[0].columns.Sales`.
- **Limits:** `MaxBlendSides` (0, off), `MaxBlendSideRows` (10,000 a side), `MaxBlendRows` (20,000 joined rows,
  usually reached with keys that aren't unique). See [options](../reference/options-and-limits.md#report-builder).
- **In the top layer, as in a row set,** text is compared ordinally, and a value one row can't give is what the databases agree on or a 400.
- **The clock** is read once per side and once for the top layer, so `Now()` can differ between them by some milliseconds, and a side on a
  database reads the database's clock. Don't join on it.

## Several databases

`WithContext` binds one object, which needn't be a `DbContext`: bind the app's own composite, and give each database a
[store](#stores) that reads it from there, with its own preset:

```csharp
public record ReportContext(SalesDb Sales, EventsDb Events);

b.Store((ReportContext c) => c.Sales, SqlServerPresets.Default.MappedOnly<SalesDb>(), s => s
    .AddSource("Customers", db => db.Customers))
 .Store((ReportContext c) => c.Events, PostgreSqlPresets.Default.MappedOnly<EventsDb>(), s => s
    .AddSource("WebEvents", db => db.WebEvents));
```

Across a blend's sides any mix works, read one after another. A source's factory gets only its store's database, so to
scope one database's rows by ids of another, read the ids before binding and put them on the context, or blend the two.
Or make the whole context the store's database, `Store((ReportContext c) => c, preset, …)`, and read the ids in an async
factory: they're read only when a request uses that source. The compiler then no longer keeps the store's sources to one
database; a relation, join or union between two is a 400.
See [providers](../reference/providers.md#stores).

## Column types of unions and blends

A union's columns and a blend side's are held in one row class with a slot per family of values, since EF needs one
CLR type on both sides of a `Concat`. So a column's type is its family's, made nullable:

| The source gives | The column is |
|---|---|
| any integer (`byte`, `short`, `int`, `long`, unsigned too) | `long?` |
| `float` or `double` | `double?` |
| `decimal` | `decimal?` |
| an enum | its member name, a `string` (it orders alphabetically) |
| `string`, `bool`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid` | the same type, nullable |

- **The values don't change**, and neither does the JSON: `42` is `42` as an `int` or a `long`. `Sum` of a `long?`
  column doesn't overflow at `int.MaxValue`.
- **Every column is nullable:** a branch can leave it `null`, a blend side can have no match.
- **A `DateTimeOffset` is an instant.** Literals are sent at UTC; a value read from PostgreSQL comes back at UTC.
- **Across a union's branches,** the same family is fine, an integer with a `decimal` is `decimal?`, and anything else
  is a 400, since precision would be lost silently.

## Completing and describing a data source

A report builder offers the fields of the rows it's building, aliases included. A bound shaper takes the request's
`dataSource` and answers in the client's terms:

```csharp
app.MapPost("/reports/complete", (CompleteBody body, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.WithContext(db).CompleteAsync(body.DataSource, body.Prefix, body.Grouped, body.Let, ct));

record CompleteBody(TableDataSource DataSource, string Prefix, bool Grouped, Dictionary<string, QueryVariable>? Let);
```

- **`CompleteAsync(dataSource, prefix, grouped)`** (and `CompleteWithInMemoryAsync` for a table column) offers the
  source's fields and each alias, then after `v.` the side's fields, under the policy. On a union, the columns; on a
  blend, the aliases, then a side's columns. A prefix that doesn't parse is a 400 at `prefix`.
- **Grouped columns.** A grouped table's columns and `having` are read on a group, so complete them with
  `grouped: true`: the start offers the aggregates (`Count()`, `Sum(`), each field is a collection (`Name|Max()`), and an
  aggregate's arguments start on its rows. `DescribeSourceAsync(dataSource, "Count()", depth: 0, grouped: true)` gives such a
  selector's type and conditions, for a `having` row or a column header; it needs a `from`.
- **`DescribeSourceAsync(dataSource, from, depth)`** describes the source plus one field per alias (with
  `FieldDescription.Join`), a union as its columns, a row set as its columns, a blend as its aliases and their columns.
  `from` takes any selector on them (`At.Year`, `Spend|ParseDecimal()`), described with the type it builds.
- **Variables.** Pass the request's `let` to either call, and the text can use `:name`: `:total|` is completed by the
  variable's type, and `OrderedAt.Date >= :since` is described as a `bool` with its conditions. Completion lists the
  variables in `Names`, with their types, wherever a value can start. Nothing is queried. While a variable is half written,
  everything else still works: it isn't listed, and using it is a 400 at `let.<name>`. A filter can't use a variable computed
  over the filtered rows, but completion lists it there too, since it doesn't know which field is being typed.
- **What can be joined.** Every field has `Joinable`: whether a join from its row would follow it. A join picker offers
  the source's joinable fields, then an alias's.
- **The catalog.** `shaper.DescribeSources()` lists each named source's fields; `DescribeSource(name, from)` goes one
  level deeper. Neither needs a context.

## Checking a saved report

A saved report can break when the model or the policy changes. Check it without reading data:

```csharp
await shaper.WithContext(db).ValidateAsync(saved, ct);              // a report that names its data source
shaper.Validate(db.OrderLines, saved);                              // a report over a source the endpoint passes
```

Each throws the `QueryRequestException` a read would, with the same path, without reading any rows. Before upgrading
the libraries, run it over your saved reports on the new version.
