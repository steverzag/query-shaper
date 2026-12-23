# Getting started with QueryShaper

This page takes you from zero to an ASP.NET Core endpoint that serves a grid: the client sends filters, a search, an
order and a page as JSON, and gets back one page of rows, read by EF Core in one query.

## Install

Install the package for your database. It brings QueryShaper, the EF Core add-on and the database's preset:

```shell
dotnet add package Steverzag.QueryShaper.EntityFrameworkCore.Sqlite       # or .SqlServer, or .PostgreSql
```

Your app already has its `DbContext`; this page uses one with a `Products` set.

## Configure your types

A configuration class says, per type, how a request may search it, how its rows are ordered by default, and how an
entity maps to the DTO you return:

```csharp
using Steverzag.QueryShaper.Configuration;

public class AppQueryShaperConfig : QueryShaperConfiguration
{
    protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
        .ConfigureSearch<Product>(["Name", "Category.Name"])
        .ConfigureDefaultOrder<Product>([new("Name"), new("Id")])
        .AddMap<Product, ProductDto>(m => m.ForMember(d => d.ReviewCount, "Reviews|Count()"));
}

public class ProductDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int ReviewCount { get; set; }
}
```

The map fills each DTO property from the selector given in `ForMember`, or from the entity property with the same
name. Every field here is checked at startup, so a typo fails when the app starts, not on the first request.

## Register it

```csharp
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;

builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(connectionString));

builder.Services.AddQueryShaper<AppQueryShaperConfig>(o =>
{
    o.QueryPreset = SqlitePresets.Default.MappedOnly<AppDb>();
    o.SelectorPolicy = SelectorPolicy.All.Hide<User>(u => u.PasswordHash);
});
```

- **`QueryPreset`** says what your database can run. A request that needs something it can't (an order on a type
  SQLite can't sort, a function SQL Server doesn't have) is a 400 that says why, instead of a 500 from EF. It also
  gives some built-in functions the database's own version. `MappedOnly<AppDb>()` narrows it to what your EF model
  maps, so a client can't name a `[NotMapped]` property or a computed getter.
- **`SelectorPolicy`** is your own rules: the members a client must never reach, such as `PasswordHash`. Hiding it
  from the DTO isn't enough, because a client could still filter or order by it. See the
  [trust model](concepts/trust-model.md).

## Serve a page

```csharp
app.MapPost("/products/query", async (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    await shaper.PageAsync<Product, ProductDto>(db.Products, request, ct));
```

`PageAsync` applies the search, the filters and the order, maps to `ProductDto`, and reads one page. The rows always
come in a stable order: with no `order` in the request, by the default order you configured, and the primary key
breaks any tie.

A request:

```json
{
  "search": "rake",
  "filters": [
    { "field": "Price", "condition": "LessThan", "value": 50 },
    { "field": "Reviews|Count()", "condition": "GreaterThan", "value": 0 }
  ],
  "order": [ { "field": "Price", "direction": "Descending" } ],
  "page": { "index": 1, "size": 20 }
}
```

The response:

```json
{
  "items": [ { "id": 7, "name": "Leaf rake", "price": 34.90, "reviewCount": 12 } ],
  "pageIndex": 1, "pageSize": 20, "totalCount": 1, "hasExactCount": true, "totalPages": 1,
  "hasPreviousPage": false, "hasNextPage": false
}
```

Every part of the request is optional: `{}` is page 1 at the default size. The whole format is in the
[request reference](reference/requests.md).

## Turn request errors into 400s

Anything wrong in a request (an unknown field, a value of the wrong type, a page too large) is a
`QueryRequestException` with a `Path` into the request and a `Detail` written for the client:

```csharp
app.MapPost("/products/query", …)
   .AddEndpointFilter(async (context, next) =>
   {
       try { return await next(context); }
       catch (QueryRequestException e)
       {
           return TypedResults.Problem(e.Detail, statusCode: 400,
               extensions: new Dictionary<string, object?> { ["path"] = e.Path, ["code"] = e.SelectorCode });
       }
   });
```

```json
{ "status": 400, "detail": "Property 'Prize' was not found on type 'Product'.", "path": "filters[0].field", "code": "UnknownProperty" }
```

A body that doesn't bind at all (an unknown condition) fails before the filter runs, and in Production it's a 400 with no message.
Before you ship, replace the filter with the handler in [Mapping them to HTTP](concepts/errors.md#mapping-them-to-http), which covers
both. The same page has the three kinds of error and what each means.

The repository's [`samples/QueryShaperSample`](../../samples/QueryShaperSample) runs this endpoint end to end.

## Next

- [Public endpoint checklist](guides/public-endpoint-checklist.md): what to check before the endpoint faces the
  internet.
- [Describing fields to a UI](guides/describing-fields.md): build the filter and sort controls from the server.
- [Report builder](guides/report-builder.md): let users pick the columns, group, and combine sources.
- [Cursor paging](guides/cursor-paging.md): infinite scroll and stable pages.
