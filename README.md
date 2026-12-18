# PropertySelectors and QueryShaper

Two .NET libraries for queries whose shape is chosen at run time, by a user or a saved report:

- **[Steverzag.QueryShaper](docs/query-shaper/README.md)** turns a client's JSON request (filters, a search, an order, a page; or a
  report's columns, groups and sources) into one query the database runs, and checks it first: what a client may name, what the
  database can run, how large a request may be.
- **[Steverzag.PropertySelectors](docs/property-selectors/README.md)** is the small language its fields are written in. It turns text such
  as `Address.City` or `Lines|Sum(Quantity * UnitPrice)` into a LINQ expression. It has no dependencies, and works on its own.

## Install

On EF Core, install the package for your database. It brings everything else:

```shell
dotnet add package Steverzag.QueryShaper.EntityFrameworkCore.Sqlite    # or .SqlServer, or .PostgreSql
```

For the selector language alone:

```shell
dotnet add package Steverzag.PropertySelectors
```

QueryShaper targets .NET 10 and EF Core 10; PropertySelectors targets .NET 10.

## Documentation

- QueryShaper: [getting started](docs/query-shaper/getting-started.md), [all the docs](docs/query-shaper/README.md)
- PropertySelectors: [getting started](docs/property-selectors/getting-started.md), [all the docs](docs/property-selectors/README.md)
- [Upgrading to 1.0](docs/upgrading-to-1.0.md) from a preview
- A sample API, end to end: [`samples/QueryShaperSample`](samples/QueryShaperSample)

## Working on this repo

```
src/      the packages: PropertySelectors, QueryShaper, its EF Core add-on, one preset package per database,
          and the test kit for other providers (Specification.Tests)
tests/    PropertySelectors.Tests, QueryShaper.Tests, and ProviderTests (SQLite, SQL Server and PostgreSQL)
samples/  a minimal ASP.NET Core API over SQLite
lab/      experiments and benchmarks, never packed
docs/     the docs, the decisions and the roadmap
```

```shell
dotnet build Steverzag.Lab.sln
dotnet test Steverzag.Lab.sln
```

It needs the .NET 10 SDK. `Steverzag.ProviderTests` starts SQL Server and PostgreSQL in containers, so Docker must be running;
the other two test projects need nothing else. The sandbox in `lab/` expects the SQL Server set in `lab/Data/AppDbContext.cs`.

Why things are the way they are: [docs/decisions.md](docs/decisions.md). What comes next: [docs/ROADMAP.md](docs/ROADMAP.md).
