# Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests

The provider test kit for [Steverzag.QueryShaper.EntityFrameworkCore](https://www.nuget.org/packages/Steverzag.QueryShaper.EntityFrameworkCore):
the abstract xUnit test classes the SQLite, SQL Server and PostgreSQL packages run, for a provider package of your
own. They hold a database to its preset: a request the preset refuses is a 400, and every other one runs and returns
the same rows as the same query in memory.

```shell
dotnet add package Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
```

```csharp
public sealed class MyDbFixture : ProviderFixture { … }   // starts the database, sets Name and Preset

public sealed class MyDbCastTests(MyDbFixture fixture) : CastProviderTests<MyDbFixture>(fixture);
public sealed class MyDbJoinTests(MyDbFixture fixture, ITestOutputHelper output) : JoinProviderTests<MyDbFixture>(fixture, output);
// … one for every *ProviderTests class and WholeValueTests.
```

Start with `PresetDraftProviderTests`: it probes the database with no preset and writes a draft of one.

## Documentation

- [Adding a provider](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/guides/adding-a-provider.md): the steps, from the draft to a published preset.
- [Providers and presets](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper/reference/providers.md)
