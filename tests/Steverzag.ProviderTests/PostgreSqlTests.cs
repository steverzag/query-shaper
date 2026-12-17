using Testcontainers.PostgreSql;
using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Xunit.Abstractions;

namespace Steverzag.ProviderTests
{
	public sealed class PostgreSqlFixture : ProviderFixture
	{
		private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

		public override string Name => "PostgreSql";

		public override QueryPreset Preset => PostgreSqlPresets.Default;

		public override bool UtcOnlyTimestamps => true;

		public override bool ComputedDigitsCanOverflow => true;

		public override bool HasGuidExtremes => false;

		public override bool NullsSortHigh => true;

		public override string? AccentFoldingSql => "unaccent(w.\"Text\")";

		protected override Task OnCreatedAsync(MomentContext context) => context.Database.ExecuteSqlRawAsync("CREATE EXTENSION IF NOT EXISTS unaccent");

		protected override async Task<DbContextOptions<MomentContext>> StartAsync()
		{
			await _container.StartAsync();
			return new DbContextOptionsBuilder<MomentContext>().UseNpgsql(_container.GetConnectionString()).Options;
		}

		public override Task DisposeAsync() => _container.DisposeAsync().AsTask();
	}

	public sealed class PostgreSqlAccentSearchTests(PostgreSqlFixture fixture) : AccentSearchProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlCastProbeTests(PostgreSqlFixture fixture, ITestOutputHelper output) : CastProbeProviderTests<PostgreSqlFixture>(fixture, output);

	public sealed class PostgreSqlCastTests(PostgreSqlFixture fixture) : CastProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlConditionGuardTests(PostgreSqlFixture fixture) : ConditionGuardProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlConditionSelectorTests(PostgreSqlFixture fixture) : ConditionSelectorProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlConditionalSelectorTests(PostgreSqlFixture fixture) : ConditionalSelectorProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlDivisionTests(PostgreSqlFixture fixture) : DivisionProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlParameterTests(PostgreSqlFixture fixture) : ParameterProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlDecimalLiteralTests(PostgreSqlFixture fixture) : DecimalLiteralProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlMapTests(PostgreSqlFixture fixture) : MapProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlColumnFreeRoundTests(PostgreSqlFixture fixture) : ColumnFreeRoundProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlDataErrorTests(PostgreSqlFixture fixture) : DataErrorProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlBooleanAggregateTests(PostgreSqlFixture fixture) : BooleanAggregateProviderTests<PostgreSqlFixture>(fixture);
	public sealed class PostgreSqlDateTimeFilterTests(PostgreSqlFixture fixture) : DateTimeFilterProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlCursorPaginationTests(PostgreSqlFixture fixture) : CursorPaginationProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlDateConversionTests(PostgreSqlFixture fixture) : DateConversionProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlDateDifferenceTests(PostgreSqlFixture fixture) : DateDifferenceProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlDateTimeOffsetFilterTests(PostgreSqlFixture fixture) : DateTimeOffsetFilterProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlDateTimeOffsetSelectorTests(PostgreSqlFixture fixture) : DateTimeOffsetSelectorProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlDefaultOrderTests(PostgreSqlFixture fixture) : DefaultOrderProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlElementArgumentAggregateTests(PostgreSqlFixture fixture) : ElementArgumentAggregateProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlJoinTests(PostgreSqlFixture fixture, ITestOutputHelper output) : JoinProviderTests<PostgreSqlFixture>(fixture, output);

	public sealed class PostgreSqlJoinRequestTests(PostgreSqlFixture fixture) : JoinRequestProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlMathTranslationTests(PostgreSqlFixture fixture, ITestOutputHelper output) : MathTranslationProviderTests<PostgreSqlFixture>(fixture, output);

	public sealed class PostgreSqlMemberFilterTests(PostgreSqlFixture fixture, ITestOutputHelper output) : MemberFilterProviderTests<PostgreSqlFixture>(fixture, output);

	public sealed class PostgreSqlWholeValueTests(PostgreSqlFixture fixture) : WholeValueTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlNullOrderTests(PostgreSqlFixture fixture) : NullOrderProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlOrderGuardTests(PostgreSqlFixture fixture) : OrderGuardProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlRelationTests(PostgreSqlFixture fixture, ITestOutputHelper output) : RelationProviderTests<PostgreSqlFixture>(fixture, output);

	public sealed class PostgreSqlRelationRequestTests(PostgreSqlFixture fixture) : RelationRequestProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlPresetDraftTests(PostgreSqlFixture fixture, ITestOutputHelper output) : PresetDraftProviderTests<PostgreSqlFixture>(fixture, output);

	public sealed class PostgreSqlRequestVariableTests(PostgreSqlFixture fixture) : RequestVariableProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlScalarMemberTests(PostgreSqlFixture fixture, ITestOutputHelper output) : ScalarMemberProviderTests<PostgreSqlFixture>(fixture, output);

	public sealed class PostgreSqlSearchCaseTests(PostgreSqlFixture fixture) : SearchCaseProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlTableRequestTests(PostgreSqlFixture fixture) : TableRequestProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlUnionTests(PostgreSqlFixture fixture) : UnionProviderTests<PostgreSqlFixture>(fixture);

	public sealed class PostgreSqlUnionRequestTests(PostgreSqlFixture fixture) : UnionRequestProviderTests<PostgreSqlFixture>(fixture);
}
