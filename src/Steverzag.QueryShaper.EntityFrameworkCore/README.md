# Steverzag.QueryShaper.EntityFrameworkCore

The EF Core add-on for [Steverzag.QueryShaper](https://www.nuget.org/packages/Steverzag.QueryShaper): async readers
(`PageAsync`, `CursorPageAsync`, `TableAsync`, `CursorTableAsync`), the primary key as the tie-breaker so pages
are stable with no setup, and `MappedOnly`, which narrows a preset to what your model maps.

Install the package for your database, which brings this one: `Steverzag.QueryShaper.EntityFrameworkCore.Sqlite`,
`.SqlServer` or `.PostgreSql`. Install this one alone for another provider, with a preset of your own.

```csharp
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.QueryPreset = SqlServerPresets.Default.MappedOnly<AppDb>());

app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
    shaper.PageAsync<Product, ProductDto>(db.Products, request, ct));
```

## Documentation

- [Getting started](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/getting-started.md)
- [Providers and presets](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/reference/providers.md)
- [Adding a provider](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/guides/adding-a-provider.md)
- [All the docs](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/README.md)
