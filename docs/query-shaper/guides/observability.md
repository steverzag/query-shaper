# Seeing which reads are slow or rejected

Every reader (`PageAsync`, `TableAsync`, `CursorPageAsync`, `CursorTableAsync` and their sync forms) has one trace span
and one duration metric. They use .NET's own `ActivitySource` and `Meter`, both named `Steverzag.QueryShaper`, so
there's no package to add for QueryShaper. Nothing is recorded until your app listens.

With OpenTelemetry (`OpenTelemetry.Extensions.Hosting` and an exporter):

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource("Microsoft.AspNetCore", QueryTelemetry.Name))
    .WithMetrics(m => m.AddMeter(QueryTelemetry.Name));
```

`QueryTelemetry` is in `Steverzag.QueryShaper.Extensibility`. The [sample](../../../samples/QueryShaperSample/README.md) prints both to its console.

**With .NET Aspire**, the `ServiceDefaults` project sets OpenTelemetry up and usually doesn't reference QueryShaper. Leave it as it is, and add the
source and the meter in the app, beside `AddQueryShaper`. `AddOpenTelemetry()` can be called more than once, and the calls add up:

```csharp
builder.AddServiceDefaults();
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(QueryTelemetry.Name))
    .WithMetrics(m => m.AddMeter(QueryTelemetry.Name));
```

**Record ASP.NET Core's span too**, as above or with `AddAspNetCoreInstrumentation()`. It's the parent of the read's span, and by default
OpenTelemetry drops a span whose parent isn't recorded: you'd get the metric and no spans, with no error.

## The span

It's named after the reader and the source, such as `queryshaper table Orders` (`queryshaper table` when no source has the name the request gave), and sits between the HTTP request's span
and the SQL's, if your app records those.

| Tag | Value | In the metric |
|---|---|---|
| `queryshaper.operation` | `page`, `cursor_page`, `table`, `cursor_table` | yes |
| `queryshaper.data_source` | `source`, `union`, `row_set`, `blend` | yes |
| `queryshaper.store` | the store's name, when the read is in one | yes |
| `queryshaper.source` | the named source the request reads. Not set for a union, a row set or a blend | yes |
| `queryshaper.row_type` | the row type of the query your endpoint passed (`Order`), which has no source name | yes |
| `queryshaper.outcome` | `ok`, `rejected`, `failed`, `canceled` | yes |
| `error.type` | rejected: the `SelectorCode`; the [`DataError`](../concepts/errors.md) when a value can't be computed (`Overflow`); or `InvalidRequest`. Failed: the exception's type | yes |
| `queryshaper.error.part` | the part of a rejected request: `filters`, `columns`, `dataSource`, … | no |
| `queryshaper.joins`, `queryshaper.filters`, `queryshaper.group_keys` | how many the request has, with those of a union's branches and a blend's sides. `filters` counts the conditions of `filters`, inside groups too | no |
| `queryshaper.counted` | whether the rows needed a separate count. Only on a read that ended `ok`, and always `false` on a cursor's | no |
| `queryshaper.rows` | the rows on the page | no |

A slow span with `queryshaper.counted` `true` may be spending its time on the count: see
[`countMode`](../reference/requests.md).

A rejected request isn't marked as an error, as an HTTP server's span isn't for a 400, so clients' mistakes don't set off
your alerts. A failed read is.

## The metric

`queryshaper.read.duration` is a histogram in seconds, from the request's checks to the page. Its count by
`queryshaper.outcome` and `error.type` tells how many requests are rejected and why.

## Which report was it?

QueryShaper gets a request, not the name of your saved report. Tag the HTTP request's span with it, before reading:

```csharp
Activity.Current?.SetTag("report.id", report.Id);
```

When one HTTP request reads several reports, the last id would win. Start a span of your own around each read, and record its source too
(`AddSource("MyApp.Reports")`):

```csharp
private static readonly ActivitySource Reports = new("MyApp.Reports");

foreach (var report in reports)
{
    using var span = Reports.StartActivity("report");
    span?.SetTag("report.id", report.Id);
    await shaper.WithContext(db).TableAsync(report.Request, ct);
}
```

## What's never recorded

- Filter values, search text and selectors: they can hold personal data.
- Names the client sent that aren't yours, such as an unknown source or a `let` name. In a metric, each new name is a new series, and a
  client could create them without end.
- Exception messages, which can hold both.

Your database's own instrumentation may record the SQL and its parameters: check its settings.

## What isn't covered

- A query you build with `Query`, `QueryTable` or `Filter` and run yourself.
- A body that doesn't bind to a request: it never gets to QueryShaper.
- `Validate`, and the `Describe…` and `Complete…` methods.

A reader for another provider calls `QueryTelemetry.Start`, then `Counted`, `Completed` or `Failed` on what it returns.
