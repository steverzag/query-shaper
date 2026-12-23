using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>An order doesn't change an aggregate's value, so an aggregate of ordered rows runs on every database.</summary>
	public abstract class OrderedAggregateTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<SqliteQueryShapeTests.LeadsConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		[Theory]
		[InlineData("OrderBy(Id)|Count()")]
		[InlineData("OrderBy(Id)|LongCount()")]
		[InlineData("OrderBy(Id)|CountDistinct()")]
		[InlineData("OrderBy(Id)|Distinct()|Count()")]
		[InlineData("Distinct()|OrderBy(Id)|Count()")]
		[InlineData("Distinct()|OrderByDescending(Id)|ThenBy(RepId)|Count(Id > 1)")]
		[InlineData("OrderBy(Id)|Where(Id > 1)|Count()")]
		[InlineData("OrderBy(Id)|Select(RepId)|Distinct()|Count()")]
		[InlineData("OrderBy(Id)|Select(RepId)|CountDistinct()")]
		[InlineData("OrderBy(Id)|Select(RepId)|Distinct()|Sum()")]
		[InlineData("OrderBy(Id)|Select(RepId)|Distinct()|Average()")]
		[InlineData("OrderBy(Id)|Select(RepId)|Distinct()|Max()")]
		[InlineData("OrderBy(Id)|Select(RepId)|Distinct()|Min()")]
		[InlineData("OrderBy(Id)|Max(Id > 1)")]
		[InlineData("OrderBy(Id)|Take(2)|Sum(Id)")]
		[InlineData("OrderByDescending(Id)|Take(2)|Sum(Id)")]
		[InlineData("OrderByDescending(Id)|Skip(1)|OrderBy(RepId)|Count(Id > 1)")]
		[InlineData("Sum(Contracts|OrderBy(Id)|Count())")]
		public async Task AnAggregateOfOrderedRows_MatchesLinqToObjects(string column)
		{
			await using var context = fixture.CreateContext();
			var memory = (await context.Leads.Include(l => l.Contracts).ToListAsync()).AsQueryable();
			var request = new TableRequest { GroupBy = ["RepId"], Columns = [column], Order = [new TableOrder("RepId")] };

			Assert.Equal(Shaper(null).Table(memory, request).Rows, (await Shaper(fixture.Preset).TableAsync(context.Leads, request)).Rows);
		}
	}

	public sealed class SqliteOrderedAggregateTests(SqliteFixture fixture) : OrderedAggregateTests<SqliteFixture>(fixture);

	public sealed class SqlServerOrderedAggregateTests(SqlServerFixture fixture) : OrderedAggregateTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlOrderedAggregateTests(PostgreSqlFixture fixture) : OrderedAggregateTests<PostgreSqlFixture>(fixture);
}
