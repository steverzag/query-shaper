# Adding a provider

QueryShaper works on any EF Core provider: it builds LINQ, and the provider translates it. What a provider package adds
is a **preset**, a `QueryPreset` that says what its database can run, so a request either runs right or is a 400. With
no preset, a request that needs something the database can't do is a 500 when the query runs, and in a few cases it
returns the wrong rows.

This guide writes a preset for a database the repository doesn't cover, and holds it to the database with the
provider test kit, `Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests`.

## What a preset says

| Member | Says |
|---|---|
| `Policy` | The members and functions the database runs: hide what it can't translate (`Except`, `ExceptFunctions`), and give a built-in the database's own version where it runs it another way (`RewriteBuiltIn`). A rewrite can refuse a call by throwing a `SelectorParseException`, for what depends on an argument's type: it's a 400 at that part of the request. Inline values it can't take as parameters (`InlineValuesOf`). |
| `UnsortableTypes` | The types it can't `ORDER BY`. |
| `UnsupportedConditions` | The filter conditions it gets wrong or can't run on a type, as `UnsupportedCondition(type, condition)`. |
| `FoldAccents` | How to fold a column's accents for a search with `ignoreAccents`, or `null` when it can't. |
| `DateTimeKindOf` | Only if the provider refuses one kind of `DateTime`: which kind each field is compared with. Implement `IDateTimeKinds` to read the columns from the model too. |
| `ComparableDateTime` | Only if no single kind fits some `DateTime` fields: the form of the field to compare with a filter value, and to read in a column or key. `IDateTimeKinds.Comparable` does it with the model. |
| `FullDateTime` | Only if `.Date` has a narrower type, such as `date`: the form of a value that keeps the time, for a union's column and for a literal beside a `.Date`. |
| `RecognizeDataError` | Its own error codes for a value out of range (`DataError.Overflow`, `DataError.DateOutOfRange`). The SQL standard's `SQLSTATE` codes are recognized without it. |

`Navigations` is filled by `MappedOnly`, so a preset leaves it alone.

## Writing one with the kit

1. **A fixture.** Subclass `ProviderFixture`: start the database in `StartAsync` (a container, a file, a connection)
   and return the context options. Set `Name` and `Preset`. The kit creates the schema and seeds it.
2. **A draft.** Run `PresetDraftProviderTests` first: it probes the database without a preset and writes a draft (lines
   starting `DRAFT|`) of the members to allow, the functions it can't run, the types it can't order and the conditions
   it gets wrong. Start from it and narrow it as the tests fail.
3. **Data quirks.** Where the database stores or compares values its own way, override the fixture's property for it,
   such as `UtcOnlyTimestamps`, `NullsSortHigh` or `ComparesCase`. Each says what it means and which database needs
   it.
4. **One subclass per test class**, with nothing in it:

   ```csharp
   public sealed class MyDbFixture : ProviderFixture { … }

   public sealed class MyDbCastTests(MyDbFixture fixture) : CastProviderTests<MyDbFixture>(fixture);
   public sealed class MyDbJoinTests(MyDbFixture fixture, ITestOutputHelper output) : JoinProviderTests<MyDbFixture>(fixture, output);
   // … one for every *ProviderTests class and WholeValueTests.
   ```

   The repository's `tests/Steverzag.ProviderTests/SqliteTests.cs` is a complete example.
5. **Publish it** as `MyDbPresets.Default`, as `SqlitePresets.Default` is, in a package that references the EF add-on.

The tests hold the database to its preset: a request the preset refuses is a 400, and every other one runs and returns
the same rows as the same query in memory. Run them again when the provider or EF Core updates: they fail if what
translates changes, in either direction.

The probe classes (`MemberProbe`, `FunctionProbe`, `OrderProbe`, `ConditionProbe`, `CastProbeProviderTests`) list what
fails one by one; `PresetDraftProviderTests` turns their failures into the draft of step 2.

## Without the kit

A preset is plain data. An app on an unusual provider can write one by hand from what it knows fails, starting from
`new QueryPreset { … }` or from the closest preset with `with`. What the kit adds is the proof.
