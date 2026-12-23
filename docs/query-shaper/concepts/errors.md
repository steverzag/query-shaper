# Errors

Every error belongs to one of three kinds, and the kind decides the status code:

| Kind | Found | Exception | Status |
|---|---|---|---|
| [The request's](#the-requests) | before anything runs | `QueryRequestException`, or `JsonException` from binding | 400 |
| [The app's](#the-apps) | at startup wherever it can be | `InvalidOperationException`, `ArgumentException` | 500 |
| [The data's](#the-datas) | while the query runs | `QueryRequestException` | 400 |

What's left as a 500 is the server's: a lost connection, a timeout, a database without a preset.

## The request's

Everything wrong in a request (a selector, a value, a condition, a limit, the page) is a `QueryRequestException`:

| Property | Means |
|---|---|
| `Path` | Where the error is, as the request writes it, relative to what the method received: `filters[1].filters[0].field` from a request, `page.size`, `columns[0]`, `dataSource.join[1].relation`, `let.total`. Relative to what the method received: `Filter` alone reports `[1].filters[0].field`. |
| `Detail` | The message, without the path: "Property 'Prize' was not found on type 'Product'." |
| `SelectorCode` | The kind of error in a selector, for a client that acts on it or shows its own text; `null` when the error isn't in a selector (a value, a limit, the page). |
| `DataError` | What a value ran into that can't be computed, such as `Overflow`; `null` for any other error. See [the data's errors](#the-datas). |
| `InnerException` | The original error, for logs: a `SelectorParseException` with the position inside the selector, or the reason a hidden member was refused. |

`SelectorCode` is one of PropertySelectors' `SelectorErrorCode`:

| Code | The selector |
|---|---|
| `Syntax` | doesn't follow the grammar (`Name\|`) |
| `UnknownProperty` | names a field, a column or a side that doesn't exist. A member the policy hides has the same code, so a client can't tell them apart |
| `PropertyNotAvailable` | names one that can't be read there, such as a group's key in `columns` |
| `UnknownFunction`, `FunctionNotAvailable` | calls a function that doesn't exist, or isn't allowed there |
| `UnknownName` | uses a `:name` that `let` doesn't have |
| `InvalidLiteral` | has a value that can't be read (`Status == "Nope"`) |
| `ArgumentCount`, `TypeMismatch` | gives a function the wrong number of values, or a type that doesn't fit |
| `TooLong`, `TooDeep` | goes over a `SelectorLimits` limit |
| `Other` | is wrong in another way, such as one the database can't run |

The codes are stable and the messages' wording isn't, so test the code. A new version may add codes: treat one you don't
know as `Other`.

Each selector is parsed against the row type first, so a type mismatch is caught before anything is built, and its
position is in the whole selector.

A body whose shape is wrong (an unknown condition, a node with both `field` and `filters`) fails earlier, in binding,
as a `JsonException` whose `Path` and message point at the error. In Production, ASP.NET answers it with an empty 400 unless you
handle it: see [Mapping them to HTTP](#mapping-them-to-http).

## The app's

A mistake in the configuration or the code: a field in `ConfigureDefaultOrder` that doesn't exist, a search lookup
that isn't a string, a map that converts `int?` into `int`, two sources with one name, a page over rows nothing orders. They're `InvalidOperationException` or `ArgumentException`, thrown when
`AddQueryShaper` builds the configuration or when the host starts wherever they can be found there
([when the checks run](../guides/configuration.md#when-the-checks-run)), and otherwise when the call is made. Let those
be 500s: they're bugs to fix, not requests to answer.

One is easy to miss: an endpoint's own query on a shaper in no store, with the preset only on the store. It runs with no
database rules, and fails only for a selector the database can't run. The EF add-on's readers then add what to do to EF Core's
message, in an exception of the same type with the original as its `InnerException`:

```text
This query of Product ran with no preset, so nothing checked what the database can run. The store 'AppDb' has a source of
Product: to use its preset, call InStore("AppDb"), or WithContext with its AppDb. For every query in no store, set
QueryShaperOptions.QueryPreset.
```

## The data's

Some failures come from the data, not the request's shape: a sum past what its type holds, a date moved past its
type's range. The EF add-on's readers (`PageAsync`, `CursorPageAsync`, `TableAsync`, `CursorTableAsync`) turn them
into a `QueryRequestException` at path `""` that names what happened and lists the parts of the request that can cause
it, since the database doesn't say which part failed:

```text
A value is out of range in the database: a cast (ToInt(), ToLong()), Exp(), Pow() or the arithmetic in the request gives
a number that doesn't fit its type. The request's casts: 'Subtotal|ToInt()' at columns[0], '(Subtotal * 10000000)|ToInt()' at
columns[1].
```

- The kinds are `DataError.Overflow`, `DataError.DateOutOfRange`, `DataError.DigitsOutOfRange` (a `Round` whose
  digits, read from a member or computed, .NET can't round to) and `DataError.InvalidArgument` (a value a function can't take: the
  square root of a negative number, the logarithm of zero, a negative length).
- Two kinds are caused by the request's shape. `DataError.NestedAggregate` is an aggregate of the group read for each element
  (`Count(Id > $root.Id|Min())`), which a database runs or not depending on the SQL around it. The three presets recognize it. The message lists
  the request's uses of `$root`, or its `Take` and `Skip` calls with a computed count; without either, your own configuration caused it and the provider's exception is thrown.
- `DataError.AggregateReadsRoot`, the other, is an aggregate of a row's collection whose value reads both the element and the row
  (`Lines|Sum(Quantity * $root.Rate)`). Of the three databases only SQL Server refuses it. Move a condition into `Where` or `Count`, or a factor out of
  the aggregate: `Lines|Sum(Quantity) * Rate`.
- The SQL standard's codes (`SQLSTATE` `22003`, `22008`, `22011`, `2201E`, `2201F`) and .NET's own (`OverflowException`, date arithmetic past
  `DateTime.MaxValue`) are recognized everywhere. A preset recognizes its database's own errors with
  `RecognizeDataError` (SQL Server's error numbers are in `SqlServerPresets.Default`; `PostgreSqlPresets.Default` recognizes a date past the
  year 9999, which PostgreSQL holds and .NET can't read).
- In memory (row sets, a blend's top layer), these are a 400 at the part that has it (`columns[1]`, `filters[1].field`). So is a real number computed
  from finite ones that is `NaN` or infinite (`Sqrt(-1)`, `Exp(1000)`), there and in a value of literals only on any source. `NaN` or infinity
  already in the data is read as it is.
- A `let` value computed in memory maps the same way, at its path (`let.far`).
- **Known limit: literals inside a value a database computes.** EF computes them in C# and sends the result: `Id + 2000000000 * 2`
  wraps around, and `Id + Sqrt(-1)` or `Max(Sqrt(-1))` sends `NaN` or infinity. Most databases then fail the query (a 500). Where PostgreSQL
  returns `NaN`, System.Text.Json refuses to write it with its default options: a 500 in the app too. A filter on such a value is `false` for
  every row. A value made only of literals (`Sqrt(-1)`) isn't affected: it's a 400.
- **Division by zero isn't an error:** it gives `null`, in memory and in every database. `Sum` skips nulls, so `Sum(Price / 0)` is `0`.
- A query you run yourself, outside the readers, gets the provider's exception. SQLite rarely fails at all: arithmetic
  past a `long` becomes a real, and date arithmetic past its range gives `null`.

A reader for another provider asks `IQueryShaperPipeline.DataErrorOf(exception)` to classify a failure the same way.

## Messages

A client reads only text the libraries wrote. A .NET exception's own message never reaches `Detail`, which then says
what the value couldn't be used for ("This value can't be used with 'Price'."), with the original in
`InnerException`. Every message follows one style: one or two sentences, what's wrong and then what to do, names and
values in single quotes, C# type names (`decimal`, `List<int>`), paths as the request writes them (`filters[0].value`).
A client can show `Detail` as it is.

## Mapping them to HTTP

A request can fail in two places, and both need handling: in your endpoint, as a `QueryRequestException`, and before it, when
the body doesn't bind, as a `BadHttpRequestException`. An endpoint filter, or a `try` in the endpoint, sees only the first. One
exception handler covers both (it's the [sample](../../../samples/QueryShaperSample)'s):

```csharp
public sealed class QueryErrorHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var problem = exception switch
        {
            // Everything wrong in a request that did bind: a selector, a value, a limit, the page.
            QueryRequestException query => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The query request is invalid.",
                Detail = query.Detail,
                Extensions = { ["path"] = query.Path, ["code"] = query.SelectorCode },
            },
            // A body that doesn't bind (an unknown condition, a node with both "field" and "filters") fails before the
            // endpoint runs. The JSON path starts at "$": without it, it reads as the paths above.
            BadHttpRequestException { InnerException: JsonException json } bad => new ProblemDetails
            {
                Status = bad.StatusCode,
                Title = "The query request is invalid.",
                Detail = json.Message,
                Extensions = { ["path"] = json.Path?.TrimStart('$').TrimStart('.') },
            },
            // Any other bad request (no body, "?n=abc" for an int) throws too, and would be a 500 without this. ASP.NET writes
            // its message for the developer, so it isn't sent.
            BadHttpRequestException bad => new ProblemDetails { Status = bad.StatusCode },
            _ => null,
        };

        if (problem is null)
            return ValueTask.FromResult(false);

        context.Response.StatusCode = problem.Status!.Value;
        return problems.TryWriteAsync(new() { HttpContext = context, ProblemDetails = problem, Exception = exception });
    }
}
```

```csharp
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<QueryErrorHandler>();

app.UseExceptionHandler();
```

- **Set `ThrowOnBadRequest`.** ASP.NET turns it on only in Development. Without it, a body that doesn't bind is a 400 with no
  message in Production, and nothing shows it while you develop.
- **Handle every `BadHttpRequestException`**, not only the JSON ones. The setting is for the whole app, so any other bad request
  throws too, and one that nothing handles is a 500.
- **If your app has an exception handler already**, add these cases to it instead. Handlers run in the order they're registered, and the
  first that handles the error wins.
- The messages of QueryShaper's converters are written for the client. For JSON that is broken, or of another shape, the message is
  System.Text.Json's, which can name a C# type.
- This is for minimal APIs. In MVC, `[ApiController]` answers a body that doesn't bind by itself, before any exception handler.

Log the exception with its `InnerException`, and send the client only `Path`, `Detail` and `SelectorCode`.
