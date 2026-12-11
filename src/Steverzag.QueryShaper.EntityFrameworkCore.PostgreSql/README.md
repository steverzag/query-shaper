# Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql

The PostgreSQL preset for [Steverzag.QueryShaper](https://www.nuget.org/packages/Steverzag.QueryShaper) on EF Core: what
PostgreSQL can run, so a request that needs something it can't is a 400 that says why, instead of a failure when the query
runs or the wrong rows. It also gives some built-in functions PostgreSQL's own version.

```shell
dotnet add package Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql
```

```csharp
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.QueryPreset = PostgreSqlPresets.Default.MappedOnly<AppDb>());
```

Adjust the preset with `with`; your own rules go on `o.SelectorPolicy`.

## Documentation

- [Providers and presets](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/reference/providers.md): what PostgreSQL runs, measured.
- [Getting started](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/getting-started.md)
