# Queries your own code builds

`IQueryShaper` is for client requests. For filters, orders and groupings your own code builds (a background job, a
fixed report, an admin tool), the extension methods in `Steverzag.QueryShaper.Linq` take the same filter tree and
selectors, with no dependency injection, no options, no policy and no limits.

**Don't pass client input to them.** That skips everything `IQueryShaper` checks; see the
[trust model](../concepts/trust-model.md#two-layers).

```csharp
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

var page = await db.People
    .Where([
        new ConditionNode { Field = "Phones.PhoneType", Condition = FilterCondition.ContainsAll,
                            Value = new List<object> { PhoneType.Home, PhoneType.Work } },
        new GroupNode
        {
            Filters =
            [
                new ConditionNode { Field = "Phones|Count()", Condition = FilterCondition.GreaterThan, Value = 2 },
                new ConditionNode { Field = "Email", Condition = FilterCondition.IsEmpty, Connector = LogicalConnector.Or },
            ],
        },
    ])
    .OrderBy([new OrderParameters("Name"), new OrderParameters("Id")])
    .PaginateAsync(1, 50, ct);
```

| Method | Does |
|---|---|
| `Where(nodes)` | filters by a `FilterNode` tree: `ConditionNode { Field, Condition, Value }` and `GroupNode { Filters }`, each with a `Connector` |
| `WhereSearch(lookups, text, caseSensitive, ignoreAccents)` | searches the given string lookups; `WhereSearch(text, configuration)` searches as configured (inject `IBaseSearchConfiguration`) |
| `OrderBy(orders)`, `OrderBy(selector, direction)` | orders by `OrderParameters` or one `PropertySelector<T>` |
| `Paginate(index, size)`, `PaginateAsync(…, ct)` | reads one page as a `PaginatedList<T>` (`PaginateAsync` is the EF add-on's) |
| `CursorPaginate(order, size, after)`, `CursorPaginateAsync(…, ct)` | reads a page after a cursor; see [cursor paging](cursor-paging.md#trusted-code) |
| `ForCursor(order, size, after)` | what a cursor page reads, without reading it, for a reader on another provider |
| `GroupBy(keys).Having(filters).SelectValues(selectors)` | groups, filters the groups, and reads one value per selector per group |
| `SelectValues(selectors)` | reads the given values per row |
| `Map<TIn, TOut>(mapper)` | projects with a configured map |

The same queries as `IQueryShaper` builds: it's a thin layer over these.

- Values in `ConditionNode.Value` are converted to the field's type as a request's are, and lists are `List<object>`.
- `OrderBy` leaves where nulls go to the database (`OrderNulls` is `IQueryShaper`'s). `Paginate` doesn't add a
  tie-breaker: end the order with a unique key yourself.
- A search with `ignoreAccents` folds in memory; EF Core can't translate that on a column. A shaper's search folds the
  way its preset says.
- Two request features have no trusted form, on purpose: `let`, since your code has C# variables, and
  `Previous` / `Next`, since comparing a row with the one before is a few lines of C#.

## Grouping and aggregates

`GroupBy(keys)` groups by 1 to 21 selectors (`GroupByKeys.MaxKeys`). `SelectValues(selectors)` on the grouped query
returns one `SelectResult` per group, its selectors read on the **group**:

| Selector | Means |
|---|---|
| `Key.GroupKey0`, `Key.GroupKey1`, … | the 1st, 2nd, … key (keys aren't returned unless selected) |
| `Count()` | the rows in the group |
| `Quantity\|Sum()` (and `Min`, `Max`, `Average`) | an aggregate of a property over the group's rows |
| `Sum(Quantity * Price)` | an aggregate of a value computed on each row |
| `Reviews.Stars\|Average()` | an aggregate over a nested collection, across the group |

```csharp
var busy = db.OrderLines
    .Where([new ConditionNode { Field = "Order.Status", Condition = FilterCondition.Equals, Value = "Delivered" }])
    .GroupBy(["Product.Category.Name"])
    .Having([new ConditionNode { Field = "Count()", Condition = FilterCondition.GreaterThan, Value = 5 }])
    .SelectValues(["Key.GroupKey0", "Sum(Quantity * UnitPrice)"])
    .ToList();
```

- **One value per group.** A row property on its own (`Quantity`) is a collection over the group's rows, so it throws
  `ArgumentException`: "'Quantity' gives one value per row (IEnumerable<int>), not one per group. Aggregate it, for
  example 'Quantity|Sum()'."
- **`Having`** keeps the groups that pass, as SQL `HAVING`, with fields read on the group. Filter keys on the rows,
  before grouping.
- A typo in a row property names the row type: "Property 'Quantiy' was not found on type 'OrderLine'."

For a client's report, use a [`TableRequest`](report-builder.md), which checks the request and pages in the
database.

## Namespaces

| Namespace | What's in it | Who imports it |
|---|---|---|
| `Steverzag.QueryShaper` | `IQueryShaper`, the requests and results, the filter tree, descriptions, exceptions, `QueryShaperOptions`, `QueryPreset`; with the EF add-on, `PageAsync`, `CursorPageAsync`, `TableAsync`, `CursorTableAsync` | endpoints: usually the only `using` they need |
| `Steverzag.QueryShaper.Configuration` | `QueryShaperConfiguration` and its builder, `IMapper`, search configuration | the configuration class |
| `Steverzag.QueryShaper.Linq` | the extension methods on this page, and `GroupByKeys`, `SelectResult`, `SelectValue` | trusted code only |
| `Steverzag.QueryShaper.EntityFrameworkCore` | `MappedOnly`, the presets (`SqlitePresets`, …) | the startup code |
| `Microsoft.Extensions.DependencyInjection` | `AddQueryShaper`, `AddScopedQueryShaper` | nothing extra |
