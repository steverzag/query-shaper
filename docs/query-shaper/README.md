# QueryShaper docs

QueryShaper turns a client's JSON request (filters, a search, an order, a page; or a report's columns, groups and
sources) into one EF Core query, and checks it first: what a client may name, what the database can run, how large a
request may be. Fields are [PropertySelectors](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/README.md) text, so a filter can be on
`Reviews|Count()` or `Price > Cost`, not only on a column.

Use it for grids, lists, feeds and report builders whose shape the user picks. For a query your code fixes, write
LINQ.

## Start here

- [Getting started](getting-started.md): an ASP.NET Core endpoint that serves a filtered, sorted, paged grid.
- [Public endpoint checklist](guides/public-endpoint-checklist.md): before it faces the internet.

## Guides

- [Configuring your types](guides/configuration.md): maps, search, default order.
- [Describing fields to a UI](guides/describing-fields.md): filter and sort controls, column pickers, completion.
- [Rules per caller](guides/rules-per-caller.md): a policy per role or tenant.
- [Cursor paging](guides/cursor-paging.md): infinite scroll and feeds.
- [Building a report builder](guides/report-builder.md): tables, groups, named sources, unions, relations, joins,
  uploaded data and blends.
- [Seeing which reads are slow or rejected](guides/observability.md): the trace and the metric.
- [Queries your own code builds](guides/trusted-code.md): the extension methods, grouping, namespaces.
- [Adding a provider](guides/adding-a-provider.md): a preset for another database, and the test kit.

## Reference

- [Requests and results](reference/requests.md): the JSON a client sends and gets back.
- [Options and limits](reference/options-and-limits.md): every `QueryShaperOptions` setting.
- [Providers and presets](reference/providers.md): what SQLite, SQL Server and PostgreSQL run, and `MappedOnly`.

## Concepts

- [Trust model](concepts/trust-model.md): what the libraries promise about client input, and what's yours.
- [Errors](concepts/errors.md): the three kinds, and how to map them to HTTP.
- [Ordering and paging](concepts/ordering-and-paging.md): stable pages, nulls in an order, number or cursor.
- [What is cached](concepts/caching.md): nothing keyed by what a client sends.

## Packages

| Package | Holds |
|---|---|
| `Steverzag.QueryShaper` | the engine: `IQueryShaper`, requests, configuration, the sync readers over `IQueryable` |
| `Steverzag.QueryShaper.EntityFrameworkCore` | the async readers (`PageAsync`, `TableAsync`, …), primary-key ordering, `MappedOnly` |
| `Steverzag.QueryShaper.EntityFrameworkCore.Sqlite`, `.SqlServer`, `.PostgreSql` | the database's preset; install the one for yours |
| `Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests` | the provider test kit |

## `IQueryShaper` at a glance

| For | Methods |
|---|---|
| A grid or list | `PageAsync`, `CursorPageAsync` (EF add-on); `Page`, `CursorPage`, `Query` (sync, over any `IQueryable`) |
| A report | `TableAsync`, `CursorTableAsync` (EF add-on); `Table`, `QueryTable`, `QueryTableAsync` |
| Parts of a request | `Search`, `Filter`, `Order`, `Map` |
| Checking without reading | `Validate`, `ValidateAsync` |
| Describing to a UI | `DescribeFields`, `DescribeColumns`, `DescribeSources`, `DescribeSource`, `DescribeSourceAsync`, `Complete`, `CompleteAsync`, `Limits` |
| Named sources and stores | `WithContext`, `InStore` |

Methods named `Query…` build a checked query that hasn't run; the readers named by what they return (`Page`,
`CursorPage`, `Table` and the `…Async` forms) run it. The steps the readers use to finish a request (`ForPaging`,
`ForCursor`, `ResolvePage`, `ResolveGroupPage`, `DataErrorOf`, `PresetHint`) are on `IQueryShaperPipeline` in
`Steverzag.QueryShaper.Extensibility`, which the registered shaper implements: an endpoint doesn't call them, but a
hand-written shaper or a decorator implements them so the readers work on it.

Moving from a preview? See [Upgrading to 1.0](../upgrading-to-1.0.md).
