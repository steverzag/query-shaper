# Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql

The PostgreSQL presets for [Steverzag.QueryShaper](https://www.nuget.org/packages/Steverzag.QueryShaper) on EF Core: what
PostgreSQL can't run, so a request that needs it is a 400 at the request's path instead of a failure when the query runs, or
the wrong rows.

```csharp
services.AddQueryShaper<AppConfig>(o => o.QueryPreset = PostgreSqlPresets.Default);
```

Adjust a preset with `with`; the app's own rules go on `o.SelectorPolicy`.

## Documentation

[docs/query-shaper.md](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper.md).
