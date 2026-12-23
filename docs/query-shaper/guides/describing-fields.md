# Describing fields to a UI

A UI that builds filter and sort controls, a column picker or a formula box needs to know, for each field, what to send
and what it accepts. The shaper answers from the same rules it checks requests against, under the same policy, so a
role-specific shaper describes exactly what that role may send. The library describes; the app serves: routes, labels
and the JSON shape are yours.

## Fields: `DescribeFields`

```csharp
app.MapGet("/products/fields", (string? from, IQueryShaper shaper) =>
{
    var d = shaper.DescribeFields<Product>(from);
    return new
    {
        d.Limits, d.Searchable,
        fields = d.Fields.Select(f => new { f.Selector, f.Conditions, f.Sortable, f.Groupable, f.HasMore,
                                           type = TypeDisplay.Name(f.ChainType),
                                           functions = f.Functions.Select(m => m.Function.Name) }),
    };
});
```

- **Each field** has `Selector` (the text to send as `field`), `MemberType` and `ChainType` (`Reviews.Stars` is an `int`
  member and builds `IEnumerable<int>`), `Conditions` (the [conditions](../reference/requests.md#conditions) it
  accepts), `Sortable`, `Groupable`, the `Functions` that can follow a `|`, the `Operators` a
  [condition field](../reference/requests.md#condition-fields) can use after it (`>` on a number, `&&` on a `bool`), and
  its `Fields`.
- **The tree is loaded lazily.** `depth` (2 by default) counts member levels below `from`. A field cut by the depth, or
  whose type is already on the way down (`Category.Parent`), has `HasMore`: call again with its selector as `from`.
  `from` can end in a function: `DescribeFields<Product>("Reviews|First()")` lists a review's fields as
  `Reviews|First()|Stars`. A `from` that doesn't parse under the policy is a 400 at `from`.
- **`depth: 0`** describes the field at `from` alone, with no `Fields`: what a filter builder needs for one selector.
- **A field under a collection is a collection.** `Reviews.Stars` offers the collection conditions (`ContainsAny`, …),
  isn't sortable, and lists the aggregates in `Functions`; `DescribeFields<Product>("Reviews.Stars|Sum()")` describes
  the sum (`ChainType` `int`, sortable, comparisons).
- **`Sortable`** is a single value whose type the database can sort: exactly what an `order` accepts. **`Groupable`** is
  a single value: exactly what `groupBy` accepts.
- **`Limits`** has the caps a request is checked against; they're also `shaper.Limits`.
- **`Searchable`** is false when the policy hides every lookup of the configured search.
- What a description doesn't promise: a listed condition builds; whether the database runs it is the preset's job.
  With a preset, what the database refuses isn't listed.

## Columns of a DTO grid: `DescribeColumns`

For a grid over a DTO, `shaper.DescribeColumns<TIn, TOut>()` lists every column the map fills (a property of `TOut`)
with its `Selector` and whether this shaper accepts it: `Queryable`, then `Conditions` and `Sortable`. A column whose
selector reaches a member the policy hides is still listed, since the map's output isn't filtered, with `Queryable`
unset. A column's own fields or functions: `shaper.DescribeFields<TIn>(column.Selector)`.

Filters and orders name **source** selectors, so to sort a `ReviewCount` column a client sends `Reviews|Count()`, not
`ReviewCount`. `IMapper.Describe<TIn, TOut>()` gives that table straight from the map, without a policy. Each
`MappedMember` has the destination `Name`, `Property` and `Type`, the `Selector` a client can send as a `field`, the
`SourceValueType` that selector produces (what a filter on it compares), `MappedBy` (`ForMember` or `SameName`) and
its `Conditions`.

## Sources: `DescribeSources`, `DescribeSource`

For a report builder over named sources, `shaper.DescribeSources()` lists each source's name and fields, and
`shaper.DescribeSource(name, from)` goes one level deeper. With joins, unions, row sets or blends, describe the request's
`dataSource`: see [completing and describing a data source](report-builder.md#completing-and-describing-a-data-source).
`Kind` says what rows are described: `Source`, `Union`, `RowSet` or `Blend`.

## Completion as the user types: `Complete`

`shaper.Complete<T>(prefix)` returns the members, functions and operators that can follow the text typed so far,
under the shaper's policy, as [PropertySelectors' completion](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/guides/ui-metadata.md#completing-a-selector-as-its-typed)
does. A role-specific shaper suggests exactly what its requests accept. A prefix that doesn't parse is a 400 at
`prefix`.

```csharp
var next = shaper.Complete<Product>("Category.");   // Category's members this caller may use
```

`CompleteWithInMemory<T>` completes a table column, where [in-memory functions](report-builder.md#in-memory-functions)
are allowed too.

**In an editor of your own**, read `FunctionDescriptor.Arguments` to know whose fields to offer inside a function's parentheses: with
`ArgumentScope.TargetElement` they are the element's, as in `Reviews|Where(Stars > 3)`. Don't go by `Category`: `Where`, `Any`, `All` and `Select`, new in
PropertySelectors `1.1.0`, read the element too, and are `Filtering` and `Projection`, not `Aggregation` or `Ordering`.

## Serving it

```csharp
static readonly Dictionary<string, Func<IQueryShaper, ColumnsDescription>> Grids = new()
{
    ["products"] = s => s.DescribeColumns<Product, ProductRow>(),
    ["orders"]   = s => s.DescribeColumns<Order, OrderRow>(),
};

app.MapGet("/grids/{grid}", (string grid, IQueryShaper shaper) =>
{
    if (!Grids.TryGetValue(grid, out var describe)) return Results.NotFound();
    var d = describe(shaper);
    return Results.Ok(new
    {
        d.Limits, d.Searchable,
        columns = d.Columns.Select(c => new { c.Name, c.Selector, c.Queryable, c.Conditions, c.Sortable,
                                              type = TypeDisplay.Name(c.Member.SourceValueType) }),
    });
});
```

- **Project before serializing.** The descriptions hold `Type`s and `PropertyInfo`s, which System.Text.Json can't
  write: pick what the UI needs and name types with `TypeDisplay.Name`. `FilterCondition` is written by name.
- **The JSON shape is your contract**, not the library's: rename, add labels or hide columns there.
- **Value kinds for the client are yours too.** `TypeDisplay.Name` is a C# name, meant as a label, not for a client to
  parse. To tell a client how to show a value (right-align a number, a date picker), map the `Type` to your own kinds
  with a `switch` on the type, `Nullable.GetUnderlyingType` and `IsEnum`.
- A description depends only on the type, the policy and the configuration, so it's safe to cache per role.
