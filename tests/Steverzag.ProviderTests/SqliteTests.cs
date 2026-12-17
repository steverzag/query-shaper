using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Xunit.Abstractions;

namespace Steverzag.ProviderTests
{
	public sealed class SqliteFixture : ProviderFixture
	{
		private readonly SqliteConnection _connection = new("DataSource=:memory:");

		public override string Name => "Sqlite";

		public override QueryPreset Preset => SqlitePresets.Default;

		public override bool FailsOnOverflow => false;
		public override bool FailsOnDateOutOfRange => false;

		public override bool ComparesComputedDecimals => false;

		public override bool FoldsNonAsciiCase => false;

		public override double DateDifferenceTolerance => 1e-3;

		protected override async Task<DbContextOptions<MomentContext>> StartAsync()
		{
			await _connection.OpenAsync();
			return new DbContextOptionsBuilder<MomentContext>().UseSqlite(_connection).Options;
		}

		public override Task DisposeAsync() => _connection.DisposeAsync().AsTask();
	}

	public sealed class SqliteAccentSearchTests(SqliteFixture fixture) : AccentSearchProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteCastProbeTests(SqliteFixture fixture, ITestOutputHelper output) : CastProbeProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqliteCastTests(SqliteFixture fixture) : CastProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteConditionGuardTests(SqliteFixture fixture) : ConditionGuardProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteConditionSelectorTests(SqliteFixture fixture) : ConditionSelectorProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteConditionalSelectorTests(SqliteFixture fixture) : ConditionalSelectorProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteDivisionTests(SqliteFixture fixture) : DivisionProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteParameterTests(SqliteFixture fixture) : ParameterProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteDecimalLiteralTests(SqliteFixture fixture) : DecimalLiteralProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteMapTests(SqliteFixture fixture) : MapProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteColumnFreeRoundTests(SqliteFixture fixture) : ColumnFreeRoundProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteDataErrorTests(SqliteFixture fixture) : DataErrorProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteBooleanAggregateTests(SqliteFixture fixture) : BooleanAggregateProviderTests<SqliteFixture>(fixture);
	public sealed class SqliteDateTimeFilterTests(SqliteFixture fixture) : DateTimeFilterProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteCursorPaginationTests(SqliteFixture fixture) : CursorPaginationProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteDateConversionTests(SqliteFixture fixture) : DateConversionProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteDateDifferenceTests(SqliteFixture fixture) : DateDifferenceProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteDateTimeOffsetFilterTests(SqliteFixture fixture) : DateTimeOffsetFilterProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteDateTimeOffsetSelectorTests(SqliteFixture fixture) : DateTimeOffsetSelectorProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteDefaultOrderTests(SqliteFixture fixture) : DefaultOrderProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteElementArgumentAggregateTests(SqliteFixture fixture) : ElementArgumentAggregateProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteJoinTests(SqliteFixture fixture, ITestOutputHelper output) : JoinProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqliteJoinRequestTests(SqliteFixture fixture) : JoinRequestProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteMathTranslationTests(SqliteFixture fixture, ITestOutputHelper output) : MathTranslationProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqliteMemberFilterTests(SqliteFixture fixture, ITestOutputHelper output) : MemberFilterProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqliteWholeValueTests(SqliteFixture fixture) : WholeValueTests<SqliteFixture>(fixture);

	public sealed class SqliteNullOrderTests(SqliteFixture fixture) : NullOrderProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteOrderGuardTests(SqliteFixture fixture) : OrderGuardProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteRelationTests(SqliteFixture fixture, ITestOutputHelper output) : RelationProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqliteRelationRequestTests(SqliteFixture fixture) : RelationRequestProviderTests<SqliteFixture>(fixture);

	public sealed class SqlitePresetDraftTests(SqliteFixture fixture, ITestOutputHelper output) : PresetDraftProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqliteRequestVariableTests(SqliteFixture fixture) : RequestVariableProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteScalarMemberTests(SqliteFixture fixture, ITestOutputHelper output) : ScalarMemberProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqliteSearchCaseTests(SqliteFixture fixture) : SearchCaseProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteTableRequestTests(SqliteFixture fixture) : TableRequestProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteUnionTests(SqliteFixture fixture) : UnionProviderTests<SqliteFixture>(fixture);

	public sealed class SqliteUnionRequestTests(SqliteFixture fixture) : UnionRequestProviderTests<SqliteFixture>(fixture);
}
