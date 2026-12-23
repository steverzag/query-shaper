using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// An aggregate of the group inside another function is a request error where the database can't compute it, and runs
	/// where it can. SQLite's cases are in <see cref="SqliteQueryShapeTests"/>.
	/// </summary>
	public abstract class NestedAggregateTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<SqliteQueryShapeTests.LeadsConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Groups(string column) => new() { GroupBy = ["RepId"], Columns = [column], Order = [new TableOrder("RepId")] };

		private async Task SameAsInMemory(TableRequest request)
		{
			await using var context = fixture.CreateContext();
			var memory = (await context.Leads.Include(l => l.Contracts).ToListAsync()).AsQueryable();
			var expected = Shaper(null).Table(memory, request);

			Assert.NotEmpty(expected.Rows);
			Assert.Equal(expected.Rows, (await Shaper(fixture.Preset).TableAsync(context.Leads, request)).Rows);
		}

		[Theory]
		[InlineData("Count(Id > $root.Id|Min())")]
		[InlineData("Where(Id == $root.Id|Max())|Sum(Id)")]
		[InlineData("Sum(Id - $root.Id|Min())")]
		[InlineData("Max($root|Count(Id > 1))")]
		[InlineData("Sum(Contracts|Count(Id > $root.Id|Min()))")]
		[InlineData("OrderBy(Id)|Take($root|Count() - 1)|Sum(Id)")]
		[InlineData("OrderBy(Id)|Skip($root|Count() - 1)|Sum(Id)")]
		[InlineData("Take(Count() - 1)|Count()")]
		[InlineData("Skip(Count() - 1)|Count()")]
		[InlineData("OrderBy(Id)|Take(Count() / 2)|Sum(Id)")]
		[InlineData("OrderBy(Id)|Take(1)|Any(Id < $root|Count())")]
		[InlineData("OrderBy(If($root|Count() > 1, Id, 0 - Id))|Take(1)|Sum(Id)")]
		public async Task WhereTheDatabaseCantComputeIt_IsARequestError(string column)
		{
			await using var context = fixture.CreateContext();

			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(fixture.Preset).TableAsync(context.Leads, Groups(column)));

			Assert.Contains("can't compute an aggregate of the group", error.Message, StringComparison.Ordinal);
			Assert.Contains($"'{column}' at columns[0]", error.Message, StringComparison.Ordinal);
			Assert.Equal(DataError.NestedAggregate, error.DataError);
		}

		[Theory]
		[InlineData("Any(Id > $root.Id|Min())")]
		[InlineData("Count($root.Id|Any($ > 4))")]
		[InlineData("OrderBy(Id - $root.Id|Min())|Take(1)|Sum(Id)")]
		[InlineData("OrderBy(Id)|Take(2)|Count(Id > $root.Id|Min())")]
		public Task WhereTheDatabaseCanComputeIt_Runs(string column) => SameAsInMemory(Groups(column));

		[Theory]
		[InlineData("Contracts|Take(Id)|Count()")]
		[InlineData("Contracts|Skip(Id - 1)|Count()")]
		public Task ACountReadFromTheRow_Runs(string column) => SameAsInMemory(new TableRequest { Columns = [column], Order = [new TableOrder("Id")] });
	}

	public sealed class SqlServerNestedAggregateTests(SqlServerFixture fixture) : NestedAggregateTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlNestedAggregateTests(PostgreSqlFixture fixture) : NestedAggregateTests<PostgreSqlFixture>(fixture);
}
