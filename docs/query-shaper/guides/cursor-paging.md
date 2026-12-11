# Cursor paging

Paging by cursor (keyset paging) starts each page right after the last row of the previous one, by comparing the
order's values, so an index takes the database straight there and the pages don't shift when rows are added or
removed between calls. Use it for infinite scroll, feeds, exports and syncs; keep page numbers for grids that jump to
"page 7 of 40". See [ordering and paging](../concepts/ordering-and-paging.md#paging-by-number-or-by-cursor) for the
comparison.

## A grid or a feed

```csharp
app.MapPost("/feed", (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.CursorPageAsync<Post, PostDto>(db.Posts, request, ct));
```

The first page, then the next:

```json
{ "filters": [ … ], "order": [ { "field": "CreatedAt", "direction": "Descending" } ], "page": { "size": 20 } }
{ "filters": [ … ], "order": [ { "field": "CreatedAt", "direction": "Descending" } ], "page": { "size": 20, "after": "eyJvIjoi…" } }
```

The response is a `CursorPage<T>`:

```json
{ "items": [ … ], "nextCursor": "eyJvIjoi…", "hasMore": true, "pageSize": 20 }
```

`nextCursor` is null on the last page. There's no total count: not counting is part of what this mode saves. A page
reads `size + 1` rows, in one query, to know whether more follow.

- **The order ends in a unique key.** Keyset paging would skip rows that tie where a page ends, so the order is the
  request's, then the default order, then the key. `CursorPageAsync` adds the primary key unless the order already has
  it. The core's sync `CursorPage` can't see EF's model, so it needs a default order that ends in a unique field
  (`ConfigureDefaultOrder<T>`). The source's own order is replaced.
- **Nulls** go where `OrderNulls` says, or last when it's unset: a cursor needs to know where they are. A field that can
  be null is ordered by "is null" first, which a plain index doesn't serve.
- **The cursor** is opaque text: the last row's order values and a fingerprint of the order and the variables they
  belong to. The values go back to the database as parameters, checked against each field's type. A cursor sent with a
  different order, different `let` or a different `OrderNulls` is a 400 at `page.after`, and so is text that isn't a
  cursor. Filters and search may change between calls: the next page starts after the same row, under the new filters.
- **A cursor isn't secret or signed.** Whoever holds it can read the last row's order values, the key's included. Don't
  page by cursor over a field whose values are sensitive.
- **The page** has a size and an `after`, never an index: an `index` other than 1 is a 400 at `page.index`. An empty
  `after` is the first page. An endpoint that pages by number rejects `after`, so a client can't mix the modes up.
- **Mapped rows** read the order values next to the mapped row, so the order fields needn't be in the DTO.
- **Computed fields** work (`Reviews|Average()`, a condition, `If(…)`), but no index helps them, so a deep page costs
  more than over a column. Binary values (`byte[]`) can't be compared, so ordering by one is a 400.
- There's no previous page (`before`) yet.

## A table

A table pages by cursor through `CursorTableAsync`, with a source or a named source:

```csharp
app.MapPost("/reports/scroll", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.WithContext(db).CursorTableAsync(request, ct));   // { columns, rows, nextCursor, hasMore, pageSize }
```

The cursor carries the order's values (a `field` order's too), not the columns'. The unique key that ends the order:

- **Per row:** the request's order, then the default order, then the primary key.
- **Grouped:** the request's order, then the keys together, which are unique per group. The cursor applies to the
  groups, after `having`. A key the database can't sort is a 400 at `groupBy[i]`.
- **Joined:** the request's order, then each side's key in join order. A side with no key is a server error.

Page by number (`TableAsync`) what a cursor doesn't follow, each a 400 that says so:

- a row set or a blend: they're read whole in memory and don't change between pages, so paging by number is already
  stable;
- a union, for now;
- a column that reads neighbor rows (`Previous`, `Next`), since the rows before the page aren't read. Other in-memory
  functions work.

## Trusted code

`CursorPaginate`, and `CursorPaginateAsync` in the EF add-on (both in `Steverzag.QueryShaper.Linq`), page a query your
code built. They take the order themselves, as `Paginate` takes the page, and apply it; null values sort last:

```csharp
var page = await db.Orders.Where(o => o.CustomerId == id)
    .CursorPaginateAsync([new("PlacedAt", OrderDirection.Descending), new("Id")], 20, after, ct);
```

The order must end in a unique field, and checking that is yours: no key is added. A cursor made for another order is a
`QueryRequestException`, since a client sent it. `ForCursor` gives what to read without reading it, for a reader on
another provider.
