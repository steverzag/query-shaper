# Steverzag.QueryShaper.EntityFrameworkCore

The EF Core add-on for [Steverzag.QueryShaper](https://www.nuget.org/packages/Steverzag.QueryShaper). The core
works on any `IQueryable`; this package adds what needs EF Core.

- **Async paging:** `shaper.PageAsync<TIn, TOut>(source, request, ct)` for client requests, and
  `PaginateAsync` for queries built in code. When no default order is configured, `PageAsync` breaks ties with
  the entity's primary key, so pages are stable with no setup.
  ```csharp
  app.MapPost("/products/query", async (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
  {
      var page = await shaper.PageAsync<Product, ProductDto>(db.Products, request, ct);
      // A PaginatedList serializes as a plain array, so send the counts alongside it.
      return new { items = page, page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages };
  });
  ```
- **Provider presets:** `ProviderMemberFilters.For(dbContext)`, `ProviderUnsortableTypes.For(dbContext)` and
  `ProviderUnsupportedConditions.For(dbContext)` give the members, types and filter conditions that work on SQLite,
  SQL Server and PostgreSQL, for `QueryShaperOptions`.
- **Only mapped members:** `ProviderMemberFilters.For(db).MappedOnly(db.Model)` also hides every CLR property the EF
  model doesn't map (domain events, computed getters, `[NotMapped]`), so a request naming one is a 400, not a 500.
  With several contexts, chain one call per model: `.MappedOnly(sales.Model).MappedOnly(events.Model)`. The presets
  assume every context uses the same provider.
- **Joins follow navigations:** `o.NavigationsOf(db.Model)` sets `QueryShaperOptions.Navigations`, so a join of a
  complex or owned member (`Customer.Contact`) is a 400 that says to read its members, and descriptions mark exactly
  the navigations and relations `Joinable`. One call per model: `o.NavigationsOf(sales.Model).NavigationsOf(events.Model)`.
- **Decimal math on SQLite:** `options.UseSqlite(connection).UseDecimalMathAsDouble()` lets `ROUND`, `CEILING`,
  `FLOOR` and `TRUNCATE` over a `decimal` translate on SQLite, in `double` precision. Register it on SQLite only.
- **Rounding doubles on PostgreSQL:** `options.UseNpgsql(cs).UseDoubleRoundingAsDecimal()` lets `ROUND` with digits
  on a `double` (a rounded average) translate on PostgreSQL, through `numeric`. It does nothing on other providers.
- **Date differences on SQL Server and SQLite:** `options.UseSqlServer(cs).UseDateDifferenceTranslation()` lets
  `DiffDays()` and the other differences, complete months and years included, translate (through `DATEDIFF`
  and `AT TIME ZONE` on SQL Server, `julianday()` on SQLite, `DateTime` only there). It does nothing on PostgreSQL,
  which translates them already.

## Documentation

[docs/query-shaper.md](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper.md).

## Status

`0.1.0-preview`. From `0.14.0-preview` it is built against EF Core 10 on `net10.0` (decision 094); `0.13.0-preview` is the
last release for EF Core 9. The API may still change before 1.0, when the add-on's major starts
following EF Core's.
