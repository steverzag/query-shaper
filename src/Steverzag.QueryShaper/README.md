# Steverzag.QueryShaper

Turns a client's JSON request (filters, a search, an order, a page; or a report's columns and groups) into one
`IQueryable` the database runs, and checks it first: what a client may name, what the database can run, how large a
request may be. Fields are [PropertySelectors](https://www.nuget.org/packages/Steverzag.PropertySelectors) text, so a
filter can be on `Reviews|Count()` as well as on a column.

On EF Core, install the package for your database instead; it brings this one:

```shell
dotnet add package Steverzag.QueryShaper.EntityFrameworkCore.Sqlite    # or .SqlServer, or .PostgreSql
```

```csharp
public class AppQueryShaperConfig : QueryShaperConfiguration
{
    protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
        .ConfigureSearch<Product>(["Name", "Description"])
        .AddMap<Product, ProductDto>(m => m.ForMember(d => d.ReviewCount, "Reviews|Count()"));
}

builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.QueryPreset = SqlitePresets.Default.MappedOnly<AppDb>());

app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.PageAsync<Product, ProductDto>(db.Products, request, ct));
```

```json
{ "search": "rake", "filters": [{ "field": "Price", "condition": "LessThan", "value": 50 }],
  "order": [{ "field": "Reviews|Count()", "direction": "Descending" }], "page": { "index": 1, "size": 20 } }
```

## Documentation

- [Getting started](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/getting-started.md)
- [Requests and results](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/reference/requests.md)
- [Public endpoint checklist](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/guides/public-endpoint-checklist.md)
- [All the docs](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/README.md)
- [Upgrading to 1.0](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/upgrading-to-1.0.md)
