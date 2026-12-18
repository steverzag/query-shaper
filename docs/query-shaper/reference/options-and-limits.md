# Options and limits

`QueryShaperOptions` is set through `AddQueryShaper(o => …)` or the standard options pattern. Every limit is checked
before the query runs, and going over one is a `QueryRequestException` (a 400) at the part of the request that went
over, with a message that says the limit: "A request can have at most 50 filters, groups included."

Invalid options (a size or a cap below 1 where 1 is the least, a default above its maximum, `MaxGroupKeys` above 21, a
null policy) stop the host when it starts. See [when the checks run](../guides/configuration.md#when-the-checks-run).

## Rules

| Option | Default | Means |
|---|---|---|
| `QueryPreset` | `null` | What the database can run: its members, functions, sortable types and conditions, and its versions of some built-ins. Use your provider package's preset, such as `SqlitePresets.Default`, narrowed with `MappedOnly<TDbContext>()`. `null` restricts nothing, and what the database can't run fails when the query runs (a 500). A [store](../guides/report-builder.md#stores) has its own, which its named sources use instead. See [providers](providers.md#stores). |
| `SelectorPolicy` | `SelectorPolicy.All` | Your own rules: the members and functions a client may name. A member passes only where both the preset and this allow it. See [selector policies](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/guides/selector-policies.md). |
| `OrderNulls` | `null` | Where null values go in every order the shaper builds: `NullsPosition.First` or `.Last`, whatever the direction. `null` leaves it to the database, and databases differ. See [ordering and paging](../concepts/ordering-and-paging.md#empty-values-in-an-order). |

## Pages

| Option | Default | Means |
|---|---|---|
| `DefaultPageSize` | 10 | The size of a page the request doesn't size. |
| `MaxPageSize` | 100 | The largest page. A larger `size` is rejected, not clamped. |
| `MaxGroupPageSize` | not set | For a table with `groupBy`: lets reports ask for more groups per page than grids ask for rows (`500` for a 12 months × 24 categories report) without raising the grids' cap. Not set: `MaxPageSize`. |
| `DefaultGroupPageSize` | not set | For a table with `groupBy`. Not set: `DefaultPageSize`, or `MaxGroupPageSize` if that's smaller. |

## Request size

| Option | Default | Caps |
|---|---|---|
| `MaxFilters` | 50 | The nodes in `filters`, groups included, so it also bounds how deep groups nest. A table's `having` is counted on its own. Checked before any field is parsed. |
| `MaxListValues` | 100 | The values in one `In`, `NotIn`, `ContainsAny` or `ContainsAll` list. |
| `MaxValueLength` | 1,000 | The characters in one text value, each text in a list on its own. |
| `MaxSearchLength` | 200 | The characters in `search`, whitespace included. |
| `MaxOrders` | 10 | The entries in `order`. |
| `MaxVariables` | 10 | The variables in `let`. |
| `MaxGroupKeys` | 5 (at most 21) | The keys in a table's `groupBy`. |
| `MaxColumns` | 20 | The `columns` of a table, with or without `groupBy`. |
| `MaxNeighborOffset` | 12 | How far a `Previous(n)` / `Next(n)` column may reach, nesting included. |
| `MaxDescribeDepth` | 5 | The `depth` a describe call may ask for. |

The length and depth of each selector are capped too, by PropertySelectors' `SelectorLimits` (2,000 characters, 32
levels).

## Report builder

| Option | Default | Caps |
|---|---|---|
| `MaxJoins` | 3 | The joins of one source: the request's, or each union branch's. `0` turns joins off. |
| `MaxRelationDepth` | 3 | How many relations one field nests (`Visits\|First()\|Contact\|Visits` nests 3). |
| `MaxUnionBranches` | 10 | The branches of a union. |
| `MaxUnionColumns` | 20 (also the most) | The columns of a union, and of one type on a blend side. |
| `MaxRowSetColumns` | 64 (also the most) | The columns of a row set. |
| `MaxRowSetRows` | 50,000 | The rows read from a row set; one more is a 400 at `dataSource.rowSet`. |
| `MaxBlendSides` | 0 (blends off) | The sides of a blend. A blend holds its sides in server memory, so it's off until you set this (`o.MaxBlendSides = 4`). |
| `MaxBlendSideRows` | 10,000 | The rows of one blend side. |
| `MaxBlendRows` | 20,000 | The joined rows of a blend (usually reached with keys that aren't unique). |

A blend row takes about 1 KB, so at the defaults one request holds some 30–50 MB at worst (four full sides and a full
join); raising a limit raises that in proportion.

## Reading the limits from a client

`shaper.Limits` (a `QueryLimits`) has every cap a request is checked against, for a client that needs them before it
builds a request: an upload form can refuse a file with too many rows, a filter builder can stop at `MaxFilters`.
`DescribeFields` returns the same `Limits`.

```csharp
app.MapGet("/reports/limits", (IQueryShaper shaper) => shaper.Limits);
```

## What no option limits

How long a query runs, how often a client asks, and how large a body may be are the host's: set a command timeout on
the database (EF's `CommandTimeout`), rate limiting (ASP.NET's `AddRateLimiter`) and a request body limit (Kestrel's
`MaxRequestBodySize`). See the [public endpoint checklist](../guides/public-endpoint-checklist.md).
