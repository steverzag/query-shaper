# Ordering and paging

A page is only meaningful in a stable order: without `ORDER BY`, SQL can return rows in any order, so a row can repeat
or go missing between pages. Rows that tie on the request's order (many products in one category) have the same
problem. So `IQueryShaper` always gives the rows an order to page by.

## The default order

1. **The request's `order`**, checked as usual,
2. **then a tie-breaker**, added last: the default order configured with `ConfigureDefaultOrder<T>`, or, when there is
   none, the entity's primary key (the EF add-on's readers find it in the model). An entry the request already orders by
   isn't repeated.

With no request `order`, a source the endpoint already ordered (`db.Products.OrderBy(p => p.Name)`) keeps its order;
otherwise the tie-breaker alone orders it. A request's `order` replaces the endpoint's.

```csharp
b.ConfigureDefaultOrder<Product>([new("CreatedAt", OrderDirection.Descending), new("Id")]);
```

- End a default order with a unique key, such as `Id`, so no two rows tie.
- It's server configuration: the policy and `MaxOrders` don't apply to it, and its fields are checked at startup.
  Configuring a type again replaces its default.
- `Query` and `Order` use the default order too, but don't page, so they leave a query with nothing to order by
  unordered.

**When nothing orders the rows** (no request order, an unordered source, no default, no key), paging throws
`InvalidOperationException`: "Product can't be paged in a stable order: the request has no 'order', the source isn't
ordered, and no default order is configured. …" It's a server error. It happens with the core's sync `Page`, which
can't see EF's model (configure a default for each type it pages), and with `PageAsync` on a keyless entity or a
source projected to another type (`db.Orders.Select(o => o.Customer)`).

Tables follow the same rule: without `groupBy`, the default order (on EF Core, the primary key) breaks ties; with
`groupBy`, the keys not ordered already follow, ascending. A union is ordered by the request's order, then by branch,
then by each source's key; a joined table by each side's key in join order.

## Empty values in an order

Where rows with a null value go is the database's choice, and databases differ:

| | `Ascending` | `Descending` |
|---|---|---|
| SQL Server, SQLite, in memory | nulls first | nulls last |
| PostgreSQL | nulls last | **nulls first** |

So the same request can give a different first page on PostgreSQL: a "best rated" list
(`{ "field": "Reviews.Stars|Average()", "direction": "Descending" }`) starts with the unrated products there.

**`OrderNulls` puts them where the server says, on every database.** It's configuration, so clients send nothing new:

```csharp
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.OrderNulls = NullsPosition.Last);
```

- `NullsPosition.First` or `.Last`, whatever the direction. `null`, the default, leaves it to the database.
- It applies to every order `IQueryShaper` builds: a request's `order`, the default order and its tie-breaker, a
  table's order and its key tie-breakers. The trusted-code `OrderBy` leaves it to the database.
- It's built as a first sort on "is the value null", then the value, which every database translates. A value that
  can't be null is ordered as without it.

For one order that needs the other end, a client can coalesce its field to a value past that end:
`Reviews.Stars|Average()|Coalesce(0)` puts unrated products after every rating.

## Paging by number or by cursor

| | By number (`Page`, `Table`) | By cursor (`CursorPage`, `CursorTable`) |
|---|---|---|
| A page is | `index` and `size` | `size` and `after` |
| Reads | the rows, and a count when they don't give the total: one or two queries | `size + 1` rows: one query |
| A deep page | reads and discards every earlier row | starts right after the last row, through an index |
| Rows added between calls | a row can repeat or be missed | no row repeats or is missed |
| Total count | yes, or a minimum with [`"countMode": "None"`](../reference/requests.md#totals-without-a-count) | no |
| Good for | grids that jump to "page 7 of 40" | infinite scroll, feeds, exports, syncs |

The mode is the endpoint's choice, by the method it calls. See [cursor paging](../guides/cursor-paging.md).
