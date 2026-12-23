using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// An aggregate of a row's collection whose value also reads the row. SQL Server refuses it (error 8124); PostgreSQL and SQLite run it.
	/// </summary>
	public abstract class RootInAggregateTests<TFixture>(TFixture fixture, bool runs) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<SqliteQueryShapeTests.LeadsConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Rows(string column, string? let = null) => new()
		{
			Columns = [column], Order = [new TableOrder("Id")], Let = let is null ? [] : new Dictionary<string, QueryVariable> { ["n"] = new() { Selector = let } },
		};

		private async Task SameAsInMemory(TableRequest request)
		{
			await using var context = fixture.CreateContext();
			var memory = (await context.Leads.Include(l => l.Contracts).ToListAsync()).AsQueryable();
			var expected = Shaper(null).Table(memory, request);

			Assert.NotEmpty(expected.Rows);
			Assert.Equal(expected.Rows, (await Shaper(fixture.Preset).TableAsync(context.Leads, request)).Rows);
		}

		[Theory]
		[InlineData("Contracts|Sum(Id * $root.Id)", null)]
		[InlineData("Contracts|Sum(If(Id < $root.Id, 1, 0))", null)]
		[InlineData("Contracts|Average(Id * $root.Id)", null)]
		[InlineData("Contracts|Min(Id * $root.Id)", null)]
		[InlineData("Contracts|Max(Id * $root.Id)", null)]
		[InlineData("Contracts|Select(Id * $root.Id)|Sum()", null)]
		[InlineData("Contracts|Sum(Id * $root.Id * :n)", "2")]
		public async Task AValueThatReadsTheElementAndTheRow_RunsOrIsARequestError(string column, string? let)
		{
			var request = Rows(column, let);
			if (runs)
			{
				await SameAsInMemory(request);
				return;
			}

			await using var context = fixture.CreateContext();
			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(fixture.Preset).TableAsync(context.Leads, request));

			Assert.Contains("can't compute an aggregate whose value reads both", error.Message, StringComparison.Ordinal);
			Assert.Contains($"'{column}' at columns[0]", error.Message, StringComparison.Ordinal);
			Assert.Equal(DataError.AggregateReadsRoot, error.DataError);
		}

		[Fact]
		public async Task InAFilter_RunsOrIsARequestError()
		{
			await using var context = fixture.CreateContext();
			var request = Rows("Id") with { Filters = [new ConditionNode { Field = "Contracts|Sum(Id * $root.Id)", Condition = FilterCondition.GreaterThan, Value = 0 }] };
			if (runs)
			{
				await SameAsInMemory(request);
				return;
			}

			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(fixture.Preset).TableAsync(context.Leads, request));
			Assert.Contains("at filters[0].field", error.Message, StringComparison.Ordinal);
		}

		[Theory]
		[InlineData("Contracts|Count(Id < $root.Id)")]
		[InlineData("Contracts|Where(Id < $root.Id)|Sum(Id)")]
		[InlineData("Contracts|OrderBy(Id)|Take(2)|Sum(Id * $root.Id)")]
		[InlineData("Contracts|Sum(Id) * Id")]
		public Task TheWaysAroundIt_Run(string column) => SameAsInMemory(Rows(column));
	}

	public sealed class SqliteRootInAggregateTests(SqliteFixture fixture) : RootInAggregateTests<SqliteFixture>(fixture, runs: true);

	public sealed class SqlServerRootInAggregateTests(SqlServerFixture fixture) : RootInAggregateTests<SqlServerFixture>(fixture, runs: false);

	public sealed class PostgreSqlRootInAggregateTests(PostgreSqlFixture fixture) : RootInAggregateTests<PostgreSqlFixture>(fixture, runs: true);
}
