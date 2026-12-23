# QueryShaper

**[Steverzag.QueryShaper](docs/query-shaper/README.md)** turns a client's JSON request (filters, a search, an order, a page; or a report's
columns, groups and sources) into one query the database runs, and checks it first: what a client may name, what the database can run,
how large a request may be.

Its fields are written in **[Steverzag.PropertySelectors](https://github.com/steverzag/property-selectors)**, the small language that turns text
such as `Address.City` or `Lines|Sum(Quantity * UnitPrice)` into a LINQ expression. It comes with QueryShaper.

## Install

On EF Core, install the package for your database. It brings everything else:

```shell
dotnet add package Steverzag.QueryShaper.EntityFrameworkCore.Sqlite    # or .SqlServer, or .PostgreSql
```

QueryShaper targets .NET 10 and EF Core 10.

## Documentation

- [Getting started](docs/query-shaper/getting-started.md), [all the docs](docs/query-shaper/README.md)
- The selector language: [PropertySelectors' docs](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/README.md)
- [Upgrading to 1.0](docs/upgrading-to-1.0.md) from a preview
- A sample API, end to end: [`samples/QueryShaperSample`](samples/QueryShaperSample)

## Working on this repo

```
src/      the packages: QueryShaper, its EF Core add-on, one preset package per database,
          and the test kit for other providers (Specification.Tests)
tests/    QueryShaper.Tests, and ProviderTests (SQLite, SQL Server and PostgreSQL)
samples/  a minimal ASP.NET Core API over SQLite
lab/      experiments and benchmarks, never packed
docs/     the docs, the decisions and the roadmap
```

```shell
dotnet build Steverzag.QueryShaper.sln
dotnet test Steverzag.QueryShaper.sln
```

It needs the .NET 10 SDK. `Steverzag.ProviderTests` starts SQL Server and PostgreSQL in containers, so Docker must be running;
`Steverzag.QueryShaper.Tests` needs nothing else. The sandbox in `lab/` expects the SQL Server set in `lab/Data/AppDbContext.cs`.

Why things are the way they are: [docs/decisions.md](docs/decisions.md). What comes next: [docs/ROADMAP.md](docs/ROADMAP.md). How a release goes out: [docs/RELEASING.md](docs/RELEASING.md).
