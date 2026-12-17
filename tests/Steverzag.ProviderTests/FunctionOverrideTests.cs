using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	public sealed class RoundedScalar
	{
		public int Id { get; set; }

		public double Rounded { get; set; }
	}

	public sealed class RoundAwayConfiguration : QueryShaperConfiguration
	{
		public static readonly SelectorFunction RoundAway = SelectorFunction
			.Define("RoundAway", (decimal value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero))
			.Overload((double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero));

		// Every database can run it as written, so no preset overrides it.
		public static readonly SelectorFunction Label = SelectorFunction.Define("Label", (string text, int number) => text.ToUpper() + "-" + number);

		// Only a database can run it.
		public static readonly SelectorFunction Matches = SelectorFunction.Define("Matches", (string text, string pattern) => EF.Functions.Like(text, pattern));

		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddFunction(RoundAway)
			.AddFunction(Label)
			.AddFunction(Matches)
			.AddMap<Scalar, RoundedScalar>(m => m.ForMember(s => s.Rounded, "Real|RoundAway(1)"))
			.ConfigureDefaultOrder<Scalar>([new("Real|RoundAway(1)"), new("Id")]);
	}

	public sealed class OwnRoundConfiguration : QueryShaperConfiguration
	{
		public static readonly SelectorFunction Round = SelectorFunction
			.Define("Round", (double value) => Math.Round(value, MidpointRounding.AwayFromZero))
			.Overload((double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero));

		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddFunction(Round)
			.ConfigureDefaultOrder<Scalar>([new("Id")]);
	}

	/// <summary>Decision 148: a function no EF provider translates as written runs in SQL through its preset's override, and means the same in memory.</summary>
	public abstract class FunctionOverrideTests<TFixture>(TFixture fixture, Func<QueryPreset, QueryPreset> overridden) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private IQueryShaper Shaper(bool overrides = true) => new ServiceCollection()
			.AddQueryShaper<RoundAwayConfiguration>(o => o.QueryPreset = overrides ? overridden(fixture.Preset) : fixture.Preset)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		private static QueryRequest Filter(string field, FilterValue value) => new() { Filters = [new ConditionNode { Field = field, Condition = FilterCondition.Equals, Value = value }] };

		// Midpoints: Real 10.25 in row 1, Amount 9.25 in row 2.

		[Fact]
		public void AFilter_RunsInTheSql()
		{
			using var context = fixture.CreateContext();

			var query = Shaper().Query(context.Scalars, Filter("Real|RoundAway(1)", 10.3));

			Assert.Contains("ROUND(", query.ToQueryString(), StringComparison.OrdinalIgnoreCase);
			Assert.Equal([1], query.Select(s => s.Id).ToList());
			Assert.Equal([1], Shaper().Query(fixture.Scalars.AsQueryable(), Filter("Real|RoundAway(1)", 10.3)).Select(s => s.Id).ToList());
			if (fixture.ComparesComputedDecimals)
				Assert.Equal([2], Shaper().Query(context.Scalars, Filter("Amount|RoundAway(1)", 9.3m)).Select(s => s.Id).ToList());
		}

		[Fact]
		public void AGroup_AColumn_ALiteral_AMapAndTheDefaultOrder()
		{
			using var context = fixture.CreateContext();
			var shaper = Shaper();

			var groups = shaper.Table(context.Scalars, new TableRequest { GroupBy = ["Real|RoundAway(1)"], Columns = ["Count()"] }).Rows;
			Assert.Equal([-3.0, 9.5, 10.3], groups.Select(r => (double)r[0]!).Order());

			var rows = shaper.Table(context.Scalars, new TableRequest { Columns = ["Id", "Amount|RoundAway(1)", "RoundAway(2.5, 0)"] }).Rows;
			Assert.Equal([(3, -0.8, 3.0), (2, 9.3, 3.0), (1, 10.5, 3.0)], rows.Select(r => ((int)r[0]!, Convert.ToDouble(r[1]), (double)r[2]!)));

			Assert.Equal([-3.0, 9.5, 10.3], shaper.Map<Scalar, RoundedScalar>(context.Scalars).Select(s => s.Rounded).ToList().Order());
		}

		[Fact]
		public void AFunctionOnlyTheDatabaseRuns_IsLeftToIt_ThoughItReadsNoRow()
		{
			using var context = fixture.CreateContext();

			var rows = Shaper().Table(context.Scalars, new TableRequest { Columns = ["Id", "\"abc\"|Matches(\"a%\")"] }).Rows;

			Assert.All(rows, r => Assert.True(Convert.ToBoolean(r[1])));
		}

		/// <summary>Finding R32: the digits written in an app's own function, on a value that reads no row.</summary>
		[Theory]
		[InlineData("2.5m|RoundAway(-1)")]
		[InlineData("If(1 > 0, 2.5m|RoundAway(-1), Amount)")]
		public async Task WrittenDigitsOutOfRange_FailAtTheColumn(string column)
		{
			await using var context = fixture.CreateContext();

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Scalars, new TableRequest { Columns = ["Id", column] }));

			Assert.Equal("columns[1]", ex.Path);
		}

		[Fact]
		public void WithNoOverride_OnlyWhatTheDatabaseCantRunFails()
		{
			using var context = fixture.CreateContext();

			Assert.Throws<InvalidOperationException>(() => Shaper(overrides: false).Query(context.Scalars.OrderBy(s => s.Id), Filter("Real|RoundAway(1)", 10.3)).ToList());
		}

		[Fact]
		public void AFunctionTheDatabaseRunsAsWritten_NeedsNoOverride()
		{
			using var context = fixture.CreateContext();

			Assert.Equal([2], Shaper().Query(context.Scalars, Filter("Text|Label(Number)", "AB-9")).Select(s => s.Id).ToList());
		}
	}

	/// <summary>Decision 148.10: an app's own <c>Round</c> takes the built-in's name, for the types its overloads accept.</summary>
	public abstract class OwnRoundTests<TFixture>(TFixture fixture, Func<QueryPreset, QueryPreset> overridden) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		[Fact]
		public void ItReplacesTheBuiltIn_InSqlAndInMemory()
		{
			var shaper = new ServiceCollection()
				.AddQueryShaper<OwnRoundConfiguration>(o => o.QueryPreset = overridden(fixture.Preset))
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
			using var context = fixture.CreateContext();

			foreach (var source in new[] { context.Scalars, fixture.Scalars.AsQueryable() })
			{
				var rows = shaper.Table(source, new TableRequest { Columns = ["Real|Round(1)", "Single|Round()", "Round(2.5)", "Round(2.25, 1)"] }).Rows;
				Assert.Equal([(10.3, 3.0, 3.0, 2.3), (9.5, -1.0, 3.0, 2.3), (-3.0, 100.0, 3.0, 2.3)], rows.Select(r => ((double)r[0]!, (double)r[1]!, (double)r[2]!, (double)r[3]!)));

				var filter = new QueryRequest { Filters = [new ConditionNode { Field = "Real|Round(1)", Condition = FilterCondition.Equals, Value = 10.3 }] };
				Assert.Equal([1], shaper.Query(source, filter).Select(s => s.Id).ToList());

				// No overload takes a decimal: the built-in keeps it.
				Assert.Equal(9.25m, Convert.ToDecimal(shaper.Table(source, new TableRequest { Columns = ["Amount|Round(2)"] }).Rows[1][0]));
			}
		}
	}

	public sealed class SqliteOwnRoundTests(SqliteFixture fixture) : OwnRoundTests<SqliteFixture>(fixture, preset => preset
		.OverrideFunction(OwnRoundConfiguration.Round, (double value) => Math.Round(value))
		.OverrideFunction(OwnRoundConfiguration.Round, (double value, int digits) => Math.Round(value, digits)));

	public sealed class SqlServerOwnRoundTests(SqlServerFixture fixture) : OwnRoundTests<SqlServerFixture>(fixture, preset => preset
		.OverrideFunction(OwnRoundConfiguration.Round, (double value) => Math.Round(value))
		.OverrideFunction(OwnRoundConfiguration.Round, (double value, int digits) => Math.Round(value, digits)));

	public sealed class PostgreSqlOwnRoundTests(PostgreSqlFixture fixture) : OwnRoundTests<PostgreSqlFixture>(fixture, preset => preset
		.OverrideFunction(OwnRoundConfiguration.Round, (double value) => (double)Math.Round((decimal)value))
		.OverrideFunction(OwnRoundConfiguration.Round, (double value, int digits) => (double)Math.Round((decimal)value, digits)));

	public sealed class SqliteFunctionOverrideTests(SqliteFixture fixture) : FunctionOverrideTests<SqliteFixture>(fixture, preset => preset
		.OverrideFunction(RoundAwayConfiguration.RoundAway, (decimal value, int digits) => (decimal)Math.Round((double)value, digits))
		.OverrideFunction(RoundAwayConfiguration.RoundAway, (double value, int digits) => Math.Round(value, digits)));

	public sealed class SqlServerFunctionOverrideTests(SqlServerFixture fixture) : FunctionOverrideTests<SqlServerFixture>(fixture, preset => preset
		.OverrideFunction(RoundAwayConfiguration.RoundAway, (decimal value, int digits) => Math.Round(value, digits))
		.OverrideFunction(RoundAwayConfiguration.RoundAway, (double value, int digits) => Math.Round(value, digits)));

	public sealed class PostgreSqlFunctionOverrideTests(PostgreSqlFixture fixture) : FunctionOverrideTests<PostgreSqlFixture>(fixture, preset => preset
		.OverrideFunction(RoundAwayConfiguration.RoundAway, (decimal value, int digits) => Math.Round(value, digits))
		.OverrideFunction(RoundAwayConfiguration.RoundAway, (double value, int digits) => (double)Math.Round((decimal)value, digits)));
}
