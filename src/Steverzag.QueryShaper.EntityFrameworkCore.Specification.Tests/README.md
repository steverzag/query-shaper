# Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests

The provider test kit for [Steverzag.QueryShaper.EntityFrameworkCore](https://www.nuget.org/packages/Steverzag.QueryShaper.EntityFrameworkCore):
the abstract xUnit test classes the repository's own SQLite, SQL Server and PostgreSQL packages run, for a provider
package of your own. The tests hold a database to its preset: a request the preset refuses is a 400; every other one
runs and returns the same rows as the same query in memory.

## Adding a provider

1. **A fixture.** Subclass `ProviderFixture`: start the database in `StartAsync` (a container, a file, a connection)
   and return the `MomentContext` options. Set `Name` and `Preset`. The kit creates the schema and seeds it.
2. **The preset.** Run `PresetDraftProviderTests` first: it probes the database without a preset and writes a draft
   (lines starting `DRAFT|`) of the members to allow, the functions it can't run, the types it can't order and the
   conditions it gets wrong. Start from it and narrow it as the tests fail. A function the database can't run is
   hidden with `ExceptFunctions`, or given the database's version with `RewriteBuiltIn`; `FoldAccents` folds accents
   for a search, or is `null` where the database can't. Publish it as `YourProviderPresets.Default`, as
   `SqlitePresets.Default` is.
3. **Data quirks.** Where the database stores or compares values its own way, override the fixture's property for it,
   such as `UtcOnlyTimestamps`, `NullsSortHigh` or `ComparesCase`. Each says what it means and which database needs it.
4. **One subclass per test class**, with nothing in it:

   ```csharp
   public sealed class MyDbFixture : ProviderFixture { … }

   public sealed class MyDbCastTests(MyDbFixture fixture) : CastProviderTests<MyDbFixture>(fixture);
   public sealed class MyDbJoinTests(MyDbFixture fixture, ITestOutputHelper output) : JoinProviderTests<MyDbFixture>(fixture, output);
   // … one for every *ProviderTests class and WholeValueTests.
   ```

   The repository's `tests/Steverzag.ProviderTests/SqliteTests.cs` is a complete example: one fixture and the subclasses.

The probe classes (`MemberProbe`, `FunctionProbe`, `OrderProbe`, `ConditionProbe`, `CastProbeProviderTests`) list what
fails one by one; `PresetDraftProviderTests` turns their failures into the draft of step 2.

## Documentation

[docs/query-shaper.md](https://github.com/steverzag/steverzag-dotnet-querying/blob/main/docs/query-shaper.md).
