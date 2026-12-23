using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>EF Core runs <c>Last()</c> only on rows in an order, so the presets refuse it on any other.</summary>
	public abstract class LastTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<SqliteQueryShapeTests.LeadsConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Groups(string column) => new() { GroupBy = ["RepId"], Columns = [column], Order = [new TableOrder("RepId")] };

		[Theory]
		[InlineData("Last()|Id")]
		[InlineData("Select(Id)|Last()")]
		[InlineData("Where(Id > 1)|Last()|Id")]
		[InlineData("OrderBy(Id)|Distinct()|Last()|Id")]
		[InlineData("Max(Contracts|Last()|Id)")]
		public async Task OnRowsWithNoOrder_IsRefused(string column)
		{
			await using var context = fixture.CreateContext();

			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(fixture.Preset).TableAsync(context.Leads, Groups(column)));

			Assert.Equal("columns[0]", error.Path);
			Assert.Contains("'OrderBy(…)|Last()'", error.Detail, StringComparison.Ordinal);
		}

		[Theory]
		[InlineData("OrderBy(Id)|Last()|Id")]
		[InlineData("OrderBy(Id)|Where(Id > 1)|Last()|Id")]
		[InlineData("OrderBy(Id)|Select(Id)|Last()")]
		[InlineData("OrderBy(Id)|Take(2)|Last()|Id")]
		[InlineData("Select(Id)|Distinct()|OrderBy($)|Last()")]
		[InlineData("Max(Contracts|OrderBy(Id)|Last()|Id)")]
		public async Task OnRowsInAnOrder_Runs(string column)
		{
			await using var context = fixture.CreateContext();
			var memory = (await context.Leads.Include(l => l.Contracts).ToListAsync()).AsQueryable();

			Assert.Equal(Shaper(null).Table(memory, Groups(column)).Rows, (await Shaper(fixture.Preset).TableAsync(context.Leads, Groups(column))).Rows);
		}
	}

	public sealed class SqliteLastTests(SqliteFixture fixture) : LastTests<SqliteFixture>(fixture);

	public sealed class SqlServerLastTests(SqlServerFixture fixture) : LastTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlLastTests(PostgreSqlFixture fixture) : LastTests<PostgreSqlFixture>(fixture);
}
