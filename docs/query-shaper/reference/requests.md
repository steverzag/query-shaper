# Requests and results reference

QueryShaper reads two kinds of request, both plain JSON that binds with `[FromBody]` (or a minimal API parameter) with
no setup:

- a **`QueryRequest`** for a grid or a list over rows the server chooses and maps to a DTO;
- a **`TableRequest`** for a report whose columns the client picks, optionally grouped, over a source the server
  passes or the request names.

Every `field`, column, key and `let` value is a [selector](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/grammar.md).

- [`QueryRequest`](#queryrequest)
- [Filters](#filters)
- [Selectors over related rows](#selectors-over-related-rows)
- [Filter values](#filter-values)
- [Search](#search)
- [Order](#order)
- [Page](#page)
- [Variables: `let`](#variables-let)
- [`TableRequest`](#tablerequest)
- [Results](#results)
- [Binding](#binding)

## `QueryRequest`

```json
{
  "search": "phone",
  "let": { "avg": { "selector": "Average(Price)", "over": "all" } },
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

| Member | Type | Means |
|---|---|---|
| `search` | string | the text to look for in the [search](#search) the server configured for the type |
| `let` | object | [variables](#variables-let) the fields use as `:name` |
| `filters` | array | [filters](#filters) on the rows (SQL `WHERE`) |
| `order` | array | [orders](#order), applied in turn |
| `page` | object | the [page](#page) to read |

Every member is optional; `{}` is a valid request. Fields name the **source** type's members (the entity), not the
DTO's: the map runs last.

## Filters

`filters` is a list of nodes. A node with `filters` is a **group**; otherwise it's a **condition**, which needs
`field` and `condition`. A node with both, or neither, is rejected. No `"type"` member is needed.

| Member | On | Means |
|---|---|---|
| `field` | condition | a selector on the row: `Price`, `Customer.Name`, `Reviews\|Count()`, `Price > Cost` |
| `condition` | condition | one of the [conditions](#conditions), by name |
| `value` | condition | the value to compare with: a string, a number, a boolean, `null`, or a list of those |
| `filters` | group | the group's nodes |
| `connector` | both | `And` (default) or `Or`: how this node joins everything before it |

### Combining

Each node's `connector` says how it joins **everything before it**, strictly left to right, with no precedence:
`A`, `Or B`, `And C` means `(A or B) and C`, not `A or (B and C)` as in SQL. The first node's connector is ignored. A
group is a pair of parentheses: its nodes combine by the same rules, and its own connector joins the whole group to
what came before. So `A or (B and C)` is `A`, then `{ "connector": "Or", "filters": [B, { "connector": "And", …C }] }`.
Groups nest to any depth, up to `MaxFilters` nodes in all.

### Conditions

`Equals`, `NotEquals`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, `LessThanOrEqual`, `StartsWith`,
`DoesNotStartWith`, `EndsWith`, `DoesNotEndWith`, `Contains`, `DoesNotContain`, `IsEmpty`, `IsNotEmpty`, `In`, `NotIn`,
`ContainsAny`, `DoesNotContainAny`, `ContainsAll`, `DoesNotContainAll`.

Which ones a field accepts depends on its type (the type the field's selector produces: `double?` for
`Reviews.Stars|Average()`). `FilterConditions.For(type)` gives the same list in code, and the
[descriptions](../guides/describing-fields.md) give it per field:

| Field type | Conditions |
|---|---|
| `string` | `Equals`, `NotEquals`, `StartsWith`, `DoesNotStartWith`, `EndsWith`, `DoesNotEndWith`, `Contains`, `DoesNotContain`, `IsEmpty`, `IsNotEmpty`, `In`, `NotIn` |
| `byte`, `short`, `int`, `long`, `float`, `double`, `decimal` (and nullable) | `Equals`, `NotEquals`, the four comparisons, `IsEmpty`, `IsNotEmpty`, `In`, `NotIn` |
| `DateTime`, `DateOnly`, `TimeOnly`, `DateTimeOffset` | `Equals`, `NotEquals`, the four comparisons, `In`, `NotIn`; `IsEmpty` / `IsNotEmpty` on the nullable form only |
| `Guid`, `bool`, an enum | `Equals`, `NotEquals`, `In`, `NotIn`; `IsEmpty` / `IsNotEmpty` on the nullable form only |
| `sbyte`, `ushort`, `uint`, `ulong`, `char`, `TimeSpan` (and nullable) | `In`, `NotIn` |
| a collection of scalars (`List<int>`, `Guid[]`, …) | `IsEmpty`, `IsNotEmpty`, `ContainsAny`, `DoesNotContainAny`, `ContainsAll`, `DoesNotContainAll`; with `string` elements also `Contains`, `DoesNotContain` |
| an entity, or a collection of entities | `IsEmpty`, `IsNotEmpty` |

A condition the database can't run on a type (on SQLite, any on a `DateTimeOffset` but `IsEmpty` and `IsNotEmpty`) is a 400 at
`filters[i].condition` under the database's preset; see [providers](providers.md).

### What "empty" means

`IsEmpty` / `IsNotEmpty` test for "no meaningful value", not only for null:

| Field type | `IsEmpty` matches |
|---|---|
| `string` | null or `""` |
| a number | 0 |
| a nullable number | null or 0 |
| other nullable types (`Guid?`, `bool?`, dates, enums) | null |
| a collection | no elements |
| a reference navigation (`Order.Shipment`) | null: there's no related row |

For a non-nullable `Guid`, `bool`, date or enum, `IsEmpty` isn't offered: it has no empty state.

### Condition fields

A field can itself be a condition: `Price > Cost`, `Status == "Active" && Reviews|Count() > 2`, `ShippedAt == null`.
It's a `bool` field like any other, so a request filters by it (`Equals` `true`), orders by it, and groups by it.

| Use a plain field and a condition when | Use a condition field when |
|---|---|
| a user picks a field, an operator and a value in a filter UI | the test compares two fields (`Price > Cost`) or computed values (`Price * 1.21 > Cost + 5`) |
| the value comes from the user: it travels as a typed `value`, checked against the field | the condition is part of what a column or a group means: a flag, a bucket in `groupBy`, a custom sort (`Status == "Open"` first) |
| you need `Contains`, `StartsWith`, `In`, `IsEmpty` or the collection conditions | the whole test is fixed text a client stores and sends back, such as a saved view |

Prefer a plain field for anything a user types a value into: the value stays out of the selector text, and its errors
point at `filters[i].value`. Both kinds combine in one request.

`{ "field": "IsGift && Total > 100", "condition": "Equals", "value": true }` builds as the bare condition, so an index
can serve it; `false` builds as its negation. Two things differ from the filter list: `&&` and `||` inside a condition
follow C#'s precedence (`&&` first), and a nullable operand compares as in C# (`Rating > 3` is false when `Rating` is
null).

## Selectors over related rows

A selector can filter, order, take and count a collection, so a request can ask about a row's related rows, or a
group's rows, without a DTO for it. The name inside the parentheses is read on each element:

| To ask | On a row (`field`, `columns`, `groupBy`) | On a group (`columns`, `having`) |
|---|---|---|
| is there one that… | `Reviews\|Any(Stars > 4)` | `Any(Status == "Lost")` |
| is every one… (true for none) | `Reviews\|All(Stars > 2)` | `All(Paid)` |
| how many… | `Reviews\|Count(Stars > 4)` | `Count(Paid)` |
| a share, in percent | `Reviews\|Count(Stars > 4) * 100 / Reviews\|Count()` | `Count(Paid) * 100 / Count()` |
| a total of some | `Lines\|Where(Returned)\|Sum(Quantity)` | `Where(Paid)\|Sum(Total)` |
| over the latest 3 | `Reviews\|OrderByDescending(CreatedAt)\|Take(3)\|Average(Stars)` | `OrderByDescending(CreatedAt)\|Take(3)\|Average(Total)` |
| a field of the latest one | `Reviews\|OrderByDescending(CreatedAt)\|First()\|Stars` | `OrderByDescending(CreatedAt)\|First()\|Status` |
| how many different values | `Lines\|Select(ProductId)\|Distinct()\|Count()` | `Select(CustomerId)\|Distinct()\|Count()` |
| is a value among theirs | `SupplierId\|In(Lines\|Select(SupplierId))` | `3\|In(Select(CustomerId))` |

"Products with a review of more than 4 stars" is a condition field:

```json
{ "filters": [{ "field": "Reviews|Any(Stars > 4)", "condition": "Equals", "value": true }] }
```

- **`$root`** is the row (or the group) the selector starts from, inside the parentheses: `Lines|Any(Quantity > $root.MinOrder)`.
  **`$`** is the element itself, for a collection of values: `Tags|Any($ == "sale")`.
- **Whole numbers divide as in C#**: `Count(Paid) * 100 / Count()` is 33, not 33.3.
- **A group of joined rows, or a union's**, works the same, with the request's names: `Count(v.Bot)`. There,
  `Distinct()` needs a value picked first, as in the table. On an upload or a blend it can also read whole rows, and drops
  those with all their columns equal.
- **Write the order.** `Take`, `Skip` and `First()` with no `OrderBy` before them read whichever rows the database gives
  first. `Last()` with none is a 400. `DistinctBy` is a 400 on the three databases. See [providers](providers.md).
- **`Join` takes separate values, not a collection.** `Join(", ", Name, City)` works anywhere; `Lines|Select(Name)|Join(", ")` is a 400, on every source.
- **`In` with a collection** compares with each of its elements, also next to single values: `Id|In(1, Lines|Select(ProductId))`. For a list of values the
  client has, send the `In` [condition](#conditions).
- **Cost.** On a row, each of these is a subquery on the related table for every row read, so index its foreign key. An
  app that doesn't want a client to use one hides it with `ExceptFunctions` ([trust model](../concepts/trust-model.md#where-the-promise-stops)).

Three more work on any value: `Status|In("Open", "Pending")`, `Abs(Price - Cost) > 5` and `Number % 2 == 0`. The whole
list is in the [grammar](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/grammar.md).

A number or a date is shown in a format with `CreatedAt|Format("yyyy-MM")` or `(Price * Quantity)|Format("N2")`, in a table's columns only: it's
[computed after the rows are read](../guides/report-builder.md#in-memory-functions).

## Filter values

A `value` is converted to the field's type when the filter is built. Every rejection below is a 400 at the value,
before the query runs.

**Numbers.** Single values and lists follow the same rules. Any number converts to the field's type if it fits: `50`
or `50.0` for an `int`, `1` for a `double` or `decimal`. A fractional part, NaN, infinity or an out-of-range value for
an integer field is rejected; the value is never truncated or wrapped. A non-number (a numeric string, a boolean) is
rejected.

**Enums.** The underlying number, a member name (case-sensitive), a numeric string, or for a `[Flags]` enum
comma-separated names (`"Waterproof, Cordless"`). An undefined value or an unknown name is rejected; a `[Flags]` enum
accepts any combination of declared bits, 0 included.

**Text for dates, times, `Guid` and `char`.** JSON has no date type, so a string is converted. Parsing is strict and
culture-invariant:

| Field | Accepted text |
|---|---|
| `DateTime` | `2026-11-27`, `2026-11-27T14:30`, `…T14:30:00`, `…T14:30:00.1234567`. With `Z` or an offset (`+02:00`), the value is converted to UTC; without one, it's taken as written. |
| `DateTimeOffset` | the same, and `Z` or an offset is required. Compared as instants: `…T00:00:00Z` and `…T02:00:00+02:00` give the same rows. |
| `DateOnly` | `2026-11-27` |
| `TimeOnly` | `14:30`, `14:30:00`, `14:30:00.1234567` (24-hour) |
| `TimeSpan` | `[-][d.]hh:mm:ss[.fffffff]`: `01:30:00`, `2.01:30:00` (in lists only) |
| `Guid` | any format `Guid.TryParse` accepts |
| `char` | exactly one character (in lists only) |

Anything else (`15/03/2024`, a space instead of `T`, `9:30`, `24:00`) is rejected with the expected format.

#### Dates and the user's day

A date with no `Z` or offset doesn't say whose day it is. If your app stores its dates in UTC, `"2026-11-20"` is the UTC day, which in
Madrid (an hour ahead) starts at 01:00. An order placed there at 00:30 on the 20th is stored as the 19th at 23:30, so it isn't in
`CreatedAt >= "2026-11-20"`.

Only the client knows the user's time zone, so it sends the start and the end of the user's day with the offset:

```json
"filters": [
  { "field": "CreatedAt", "condition": "GreaterThanOrEqual", "value": "2026-11-20T00:00:00+01:00" },
  { "field": "CreatedAt", "condition": "LessThan", "value": "2026-11-21T00:00:00+01:00" }
]
```

Don't use `CreatedAt.Date` for this: the database works out that day itself, whatever the client sends.

**Length.** A text value longer than `MaxValueLength` (1,000 characters) is rejected, each text in a list on its own.

**A missing value** (`null`) works only with `IsEmpty` and `IsNotEmpty`. With `Equals`, `NotEquals` or a comparison it's
rejected, on nullable fields too: to match nulls, use `IsEmpty`. A missing value is never read as 0 or `false`.

**Lists.** `In`, `NotIn` and the collection conditions take a list of scalar values, at most `MaxListValues` (100). An
empty list is rejected. A list may hold `null` when the field is nullable; `NotIn` counts a null field as "not in" the
list.

**Values are query parameters.** A filter value, a list and the search text reach the database as parameters, never
spliced into SQL, so the same filter with another value reuses the query EF Core already compiled. Two exceptions,
for correctness: lists of `TimeOnly` and `DateTimeOffset` are written into the query, and a `TimeSpan` list is one
parameter per value. On SQL Server, `decimal` values are written into the query too, since SQL Server would round a
`decimal` parameter to two places; see [what is cached](../concepts/caching.md).

## Search

`search` looks for the text in the members the server configured for the type (`ConfigureSearch<T>`). A client can't
choose where it looks. A blank search does nothing; a search on a type with no search configured is a 400 at `search`.

- **Case** is ignored by default: a member matches when it contains the text as written, or when its lowercase form
  contains the text's. The server can configure a case-sensitive search. How each database folds letters is in
  [providers](providers.md#search).
- **Accents** are compared by default. A search configured with `ignoreAccents: true` folds them (`jose` finds "José",
  `muller` "Müller", `lodz` "Łódź") through the preset's `FoldAccents`.
- A search looks only in the members the caller's policy allows; if it allows none, a search is a 400 at `search`.
- At most `MaxSearchLength` (200) characters.

## Order

```json
"order": [ { "field": "Reviews.Stars|Average()", "direction": "Descending" }, { "field": "Name" } ]
```

`direction` is `Ascending` (default) or `Descending`. At most `MaxOrders` (10). A field must be one value per row: a
collection (`Tags`) or an object (`Category`) is rejected with a hint ("Order by one value per row, such as
'Tags|Count()'."), and so is a type the database can't sort.

The server adds a tie-breaker after the request's orders, so pages are stable; where nulls go is the server's
`OrderNulls`. See [ordering and paging](../concepts/ordering-and-paging.md).

## Page

```json
"page": { "index": 2, "size": 20 }
"page": { "index": 2, "size": 20, "countMode": "None" }
"page": { "size": 20, "after": "eyJvIjoi…" }
```

- **By number:** `index` (from 1, default 1) and `size` (default `DefaultPageSize`, 10; at most `MaxPageSize`, 100, and
  a larger size is rejected, not clamped). A request with no page gets page 1 at the default size. A page after the
  last one isn't an error: it comes back empty, with the real counts.
- **`countMode`:** `Exact` (default) or `None`, which never counts the rows and returns a [minimum](#totals-without-a-count) instead.
- **By cursor:** `size` and `after`, the `nextCursor` of the previous page (empty for the first). Only on an endpoint
  that pages by cursor; see [cursor paging](../guides/cursor-paging.md). An endpoint that pages by number rejects
  `after`, and one that pages by cursor rejects an `index` other than 1.

## Variables: `let`

A request can name values its fields use as `:name`, the way a spreadsheet refers to a total kept in one cell. A
variable is a **literal** or an **aggregate over the rows**:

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

- **A literal** (or anything that doesn't read the rows: `DateTime("2026-01-01")`, `50 * 2`) is computed on the server
  and sent as a query parameter. Its type is the literal's own, as if written inline.
- **An aggregate** is read on the rows as a whole: `Sum(Quantity)`, `Count()`, `Average(Price)`, `Max(CreatedAt)`. It
  must be one value.
- **`over`** picks the rows: `"filtered"` (the default) after the search and the filters; `"all"` over the whole source
  the server passed, so the server's own restrictions (a tenant, soft deletes) still apply. Both are computed before
  the page, so a total is the same on every page.
- **One query.** An aggregate is a subquery the database computes once, not per row.
- **Filters** can use literals and `"over": "all"` variables. A filtered variable depends on the filters themselves, so
  a filter can't use it (a 400 that says to use `"over": "all"`). Orders, columns and `having` can use any variable.
- **A filter's `value` is always literal**, so `"value": ":min"` is the text `:min`. Compare in the field:
  `{ "field": "Count() > :min", "condition": "Equals", "value": true }`.
- **Names** are a letter or `_`, then letters, digits or `_`, case-sensitive. A variable can't use another. At most
  `MaxVariables` (10). Errors are at `let.<name>`.
- **No rows:** `Sum` and `Count` are 0, `Average`, `Min` and `Max` null. A division by a zero total gives null.
- A cursor carries the variables' definitions, so asking the next page with a different `let` is a 400 at `page.after`.

## `TableRequest`

A report whose columns the client picks. With `groupBy` it gives one row per group ("revenue per vendor, top 10");
without, one row per source row ("each order line with its share of the total").

```json
{
  "dataSource": { "source": "OrderLines" },
  "filters": [{ "field": "Order.Status", "condition": "Equals", "value": "Delivered" }],
  "groupBy": ["Product.Vendor.Name"],
  "columns": ["Sum(Quantity * UnitPrice)", "Count()"],
  "having":  [{ "field": "Count()", "condition": "GreaterThan", "value": 5 }],
  "order":   [{ "column": 1, "direction": "Descending" }],
  "page":    { "index": 1, "size": 10 }
}
```

The parts apply in this order, all in the database unless a column needs [in-memory work](../guides/report-builder.md#values-from-neighbor-rows):

| Part | Read on | Means |
|---|---|---|
| `dataSource` | | the rows to read, when the endpoint doesn't pass them: a named `source` with its `join`s, a `union`, a `rowSet` or a `blend`. See the [report builder guide](../guides/report-builder.md). |
| `let` | the rows as a whole | [variables](#variables-let), usable in `filters`, `columns`, `groupBy` and `having` |
| `search`, `filters` | the rows | as in a `QueryRequest` (SQL `WHERE`) |
| `groupBy` | the rows | optional, up to `MaxGroupKeys` (5) selectors, each one value per row |
| `columns` | a row, or a group's rows | without `groupBy`, 1 to `MaxColumns` (20) selectors, each one value per row (`Product.Name`, `Quantity * 100 / :total`, `Reviews\|Count()`). With `groupBy`, 0 to `MaxColumns`, each one value per group (`Count()`, `Price\|Average()`, `Sum(Quantity * UnitPrice)`) |
| `having` | a group's rows | only with `groupBy`: filters on the groups (SQL `HAVING`), in the `filters` format. They needn't be columns |
| `order` | the columns, or any value | each a `column` (its index: the keys first, then `columns`) or a `field` (a selector read as a column would be, shown or not). Exactly one of the two |
| `page` | the rows or groups | as in a `QueryRequest`. With `groupBy`, the group sizes `DefaultGroupPageSize` and `MaxGroupPageSize` apply when set |

- **A total in a per-row column goes in `let`.** Without `groupBy`, `Sum(Quantity)` as a column is rejected with a
  hint: name it in `let` and use `:total`, or group the rows. An aggregate over a row's own collection
  (`Reviews|Count()`) is one value per row and fine.
- **Stable order.** With `groupBy`, the keys not ordered already follow the request's order. Without it, the default
  order (on EF Core, the primary key) breaks ties.
- **Literal columns.** A column that is a literal other than a number, string or `bool` (`DateOnly("2026-01-01")`, a
  `Guid`, an enum) is filled in after reading, the same on every database. A `groupBy` key that is the same for
  every row (a literal, `1 > 0`, a `let` value, `Id / 0`) puts every row in one group, computed in .NET (`Now()` and `Today()` are read in the
  database, as in a column): `"groupBy": ["\"All\""]` gives one row over the whole result.
- **Errors** are at the part: `columns[0]`, `groupBy[1]`, `having[0].field`, `order[0].column`, with messages that say
  what to do ("'Quantity' gives one value per row (IEnumerable<int>), not one per group. Aggregate it, for example
  'Quantity|Sum()'.").

## Results

**`Page<T>`** (`Page`, `PageAsync`):

```json
{ "items": [ … ], "pageIndex": 2, "pageSize": 20, "totalCount": 135, "hasExactCount": true,
  "totalPages": 7, "hasPreviousPage": true, "hasNextPage": true }
```

`totalPages` is 0 for an empty source. Reading a page runs one query for the rows, and a second one that counts them only when the
first doesn't give the total. It does when the page isn't full (page 2 of 20 with 7 rows: 27), and when page 1 is empty.

### Totals without a count

With `"countMode": "None"`, the rows are never counted: one more row than the page is read, which says whether a page follows. The total is
then the rows known so far, a minimum, and `hasExactCount` is `false`:

```json
{ "items": [ … ], "pageIndex": 3, "pageSize": 20, "totalCount": 61, "hasExactCount": false,
  "totalPages": 4, "hasPreviousPage": true, "hasNextPage": true }
```

- Pages 1 to 3 have 60 rows and one more was seen, so there are at least 61. A UI can show "41–60 of 61+".
- `hasPreviousPage` and `hasNextPage` are always right.
- On the last page the total is known, so it's exact, and `hasExactCount` is `true`.
- On a page after the last one nothing is known: `totalCount` is 0, with `hasExactCount` `false`.

A common use: count on the first page and when the filters change, keep that total, and send `"countMode": "None"` for the other pages.
It helps when the count is slow: with a search, or a filter on a computed value or on related rows. In a demo on PostgreSQL, a page with a computed filter
went from 888 to 299 ms, and a page with no filter stayed at 45.
It works the same for a table, where the rows counted are the groups. An endpoint that pages by cursor never counts, and ignores it.


**`CursorPage<T>`** (`CursorPage`, `CursorPageAsync`):

```json
{ "items": [ … ], "nextCursor": "eyJvIjoi…", "hasMore": true, "pageSize": 20 }
```

`nextCursor` is null on the last page. There's no total count, and reading a page is one query.

**`TablePage`** (`TableAsync`):

```json
{
  "columns": [
    { "selector": "Product.Name", "kind": "Value", "typeName": "string" },
    { "selector": "Quantity", "kind": "Value", "typeName": "int" }
  ],
  "rows": [["Rake", 200], ["Hammer", 100]],
  "pageIndex": 1, "pageSize": 20, "totalCount": 4, "hasExactCount": true, "totalPages": 1,
  "hasPreviousPage": false, "hasNextPage": false
}
```

A column's `kind` is `Value` (per row), `Key` or `Aggregate`. Each value keeps its .NET type (`TableColumn.Type`,
written as `typeName`, a C# name meant as a label). How an enum is written is the app's JSON setting.

**`CursorTablePage`** (`CursorTableAsync`): `columns`, `rows`, `nextCursor`, `hasMore` and `pageSize`.

## Binding

- `condition`, `connector` and `direction` are names, case-insensitive. Numbers are rejected, so the wire format never
  depends on the order of the enum members. (A filter **value** on an enum field still accepts its number.)
- A body whose shape is wrong is a `JsonException`, which ASP.NET turns into a 400. Inside a filter, its `Path` points
  at the top-level filter (`$.filters[1]`) and the message names the place inside it
  (`… (at 'filters[0].condition' in this filter)`); an order works the same way.
- A `field` is checked by the shaper, not at binding: binding only requires a string. Anything wrong with the selector
  itself is a `QueryRequestException` at that field (`filters[1].filters[0].field`), so a UI can outline the field in
  error from the path alone.
- The request types bind through System.Text.Json's reflection-based metadata. Don't list `QueryRequest`,
  `TableRequest` or their parts in your app's source-generated `JsonSerializerContext`: their converters are internal,
  so the generated code doesn't compile. Keep the reflection resolver in the chain, as ASP.NET does by default. This
  is also why native AOT isn't supported.
