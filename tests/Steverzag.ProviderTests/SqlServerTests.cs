using Testcontainers.MsSql;
using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Xunit.Abstractions;

namespace Steverzag.ProviderTests
{
	public sealed class SqlServerFixture : ProviderFixture
	{
		private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

		public override string Name => "SqlServer";

		public override QueryPreset Preset => SqlServerPresets.Default;

		public override bool DurationsWithinOneDay => true;

		public override bool ReadsDateLiteralColumns => false;

		// The default collation, SQL_Latin1_General_CP1_CI_AS, ignores case in every comparison.
		public override bool ComparesCase => false;

		public override IReadOnlyList<string> DateDifferenceSql => ["DATEDIFF(minute,", "DATEDIFF(microsecond,", "DATEDIFF(day,"];

		public override string? AccentFoldingSql => "COLLATE Latin1_General_100_CS_AI";

		protected override async Task<DbContextOptions<MomentContext>> StartAsync()
		{
			await _container.StartAsync();
			return new DbContextOptionsBuilder<MomentContext>().UseSqlServer(_container.GetConnectionString()).Options;
		}

		public override Task DisposeAsync() => _container.DisposeAsync().AsTask();
	}

	public sealed class SqlServerAccentSearchTests(SqlServerFixture fixture) : AccentSearchProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerCastProbeTests(SqlServerFixture fixture, ITestOutputHelper output) : CastProbeProviderTests<SqlServerFixture>(fixture, output);

	public sealed class SqlServerCastTests(SqlServerFixture fixture) : CastProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerConditionGuardTests(SqlServerFixture fixture) : ConditionGuardProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerConditionSelectorTests(SqlServerFixture fixture) : ConditionSelectorProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerConditionalSelectorTests(SqlServerFixture fixture) : ConditionalSelectorProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerDivisionTests(SqlServerFixture fixture) : DivisionProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerParameterTests(SqlServerFixture fixture) : ParameterProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerDecimalLiteralTests(SqlServerFixture fixture) : DecimalLiteralProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerMapTests(SqlServerFixture fixture) : MapProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerColumnFreeRoundTests(SqlServerFixture fixture) : ColumnFreeRoundProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerDataErrorTests(SqlServerFixture fixture) : DataErrorProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerBooleanAggregateTests(SqlServerFixture fixture) : BooleanAggregateProviderTests<SqlServerFixture>(fixture);
	public sealed class SqlServerDateTimeFilterTests(SqlServerFixture fixture) : DateTimeFilterProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerCursorPaginationTests(SqlServerFixture fixture) : CursorPaginationProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerDateConversionTests(SqlServerFixture fixture) : DateConversionProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerDateDifferenceTests(SqlServerFixture fixture) : DateDifferenceProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerDateTimeOffsetFilterTests(SqlServerFixture fixture) : DateTimeOffsetFilterProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerDateTimeOffsetSelectorTests(SqlServerFixture fixture) : DateTimeOffsetSelectorProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerDefaultOrderTests(SqlServerFixture fixture) : DefaultOrderProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerElementArgumentAggregateTests(SqlServerFixture fixture) : ElementArgumentAggregateProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerJoinTests(SqlServerFixture fixture, ITestOutputHelper output) : JoinProviderTests<SqlServerFixture>(fixture, output);

	public sealed class SqlServerJoinRequestTests(SqlServerFixture fixture) : JoinRequestProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerMathTranslationTests(SqlServerFixture fixture, ITestOutputHelper output) : MathTranslationProviderTests<SqlServerFixture>(fixture, output);

	public sealed class SqlServerMemberFilterTests(SqlServerFixture fixture, ITestOutputHelper output) : MemberFilterProviderTests<SqlServerFixture>(fixture, output);

	public sealed class SqlServerWholeValueTests(SqlServerFixture fixture) : WholeValueTests<SqlServerFixture>(fixture);

	public sealed class SqlServerNullOrderTests(SqlServerFixture fixture) : NullOrderProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerOrderGuardTests(SqlServerFixture fixture) : OrderGuardProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerRelationTests(SqlServerFixture fixture, ITestOutputHelper output) : RelationProviderTests<SqlServerFixture>(fixture, output);

	public sealed class SqlServerRelationRequestTests(SqlServerFixture fixture) : RelationRequestProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerPresetDraftTests(SqlServerFixture fixture, ITestOutputHelper output) : PresetDraftProviderTests<SqlServerFixture>(fixture, output);

	public sealed class SqlServerRequestVariableTests(SqlServerFixture fixture) : RequestVariableProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerScalarMemberTests(SqlServerFixture fixture, ITestOutputHelper output) : ScalarMemberProviderTests<SqlServerFixture>(fixture, output);

	public sealed class SqlServerSearchCaseTests(SqlServerFixture fixture) : SearchCaseProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerTableRequestTests(SqlServerFixture fixture) : TableRequestProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerUnionTests(SqlServerFixture fixture) : UnionProviderTests<SqlServerFixture>(fixture);

	public sealed class SqlServerUnionRequestTests(SqlServerFixture fixture) : UnionRequestProviderTests<SqlServerFixture>(fixture);
}
