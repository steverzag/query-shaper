using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>A computed count below zero in <c>Take</c> and <c>Skip</c> is zero, as in C#.</summary>
	public abstract class RowCountTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<SqliteQueryShapeTests.LeadsConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private protected async Task SameAsInMemory(TableRequest request)
		{
			await using var context = fixture.CreateContext();
			var memory = (await context.Leads.Include(l => l.Contracts).ToListAsync()).AsQueryable();
			var expected = Shaper(null).Table(memory, request);

			Assert.NotEmpty(expected.Rows);
			Assert.Equal(expected.Rows, (await Shaper(fixture.Preset).TableAsync(context.Leads, request)).Rows);
		}

		[Theory]
		[InlineData("Contracts|OrderBy(Id)|Take(0 - 1)|Count()", null)]
		[InlineData("Contracts|OrderBy(Id)|Skip(0 - 1)|Count()", null)]
		[InlineData("Contracts|Take(0 - 1)|Count()", null)]
		[InlineData("Contracts|Skip(0 - 1)|Count()", null)]
		[InlineData("Contracts|OrderBy(Id)|Take(:n)|Count()", "0 - 1")]
		[InlineData("Contracts|OrderBy(Id)|Skip(:n)|Count()", "0 - 1")]
		[InlineData("Contracts|OrderBy(Id)|Take(:n)|Count()", "Count(Id > 1) - 100")]
		[InlineData("Contracts|OrderBy(Id)|Skip(1)|Take(0 - 1)|Count()", null)]
		[InlineData("Contracts|OrderBy(Id)|Skip(0 - 1)|Take(1)|Sum(Id)", null)]
		[InlineData("Contracts|OrderBy(Id)|Skip(1)|Take(0)|Count()", null)]
		[InlineData("Contracts|OrderBy(Id)|Skip(1)|Take(1)|Sum(Id)", null)]
		public Task OfARowsCollection_Runs(string column, string? let) => SameAsInMemory(new()
		{
			Columns = [column], Order = [new TableOrder("Id")], Let = let is null ? [] : new Dictionary<string, QueryVariable> { ["n"] = new() { Selector = let } },
		});

		[Theory]
		[InlineData("OrderBy(Id)|Take(0 - 1)|Count()")]
		[InlineData("OrderBy(Id)|Skip(0 - 1)|Count()")]
		[InlineData("OrderBy(Id)|Skip(1)|Take(0 - 1)|Count()")]
		[InlineData("OrderBy(Id)|Skip(1)|Take(0)|Count()")]
		public Task OfAGroup_Runs(string column) => SameAsInMemory(new() { GroupBy = ["RepId"], Columns = [column], Order = [new TableOrder("RepId")] });

		[Theory]
		[InlineData("""{ "source": "Leads", "join": [{ "relation": "Contracts", "as": "c" }] }""", "c.Id")]
		[InlineData("""
			{ "union": [{ "dataSource": { "source": "Leads" }, "columns": { "K": "1", "N": "Id" } },
			            { "dataSource": { "source": "Contracts" }, "columns": { "K": "2", "N": "Id" } }] }
			""", "N")]
		public async Task OfAGroupOfAJoinOrAUnion_Runs(string dataSource, string id)
		{
			await using var context = fixture.CreateContext();
			var shaper = new ServiceCollection().AddSingleton(fixture.Preset).AddQueryShaper<RowCountSources>().BuildServiceProvider()
				.GetRequiredService<IQueryShaper>().WithContext(context);
			var request = JsonSerializer.Deserialize<TableRequest>(
				$$"""
				{ "dataSource": {{dataSource}}, "groupBy": ["{{(id == "N" ? "K" : "Id")}}"],
				  "columns": ["Count()", "OrderBy({{id}})|Take(0 - 1)|Count()", "OrderBy({{id}})|Skip(0 - 1)|Count()", "OrderBy({{id}})|Skip(1)|Take(0 - 1)|Count()"] }
				""", JsonSerializerOptions.Web)!;

			var rows = (await shaper.TableAsync(request)).Rows;

			Assert.NotEmpty(rows);
			Assert.All(rows, row => Assert.Equal([row[1], 0, row[1], 0], row[1..]));
		}
	}

	/// <summary>Leads and their contracts as named sources, with the whole preset from the options.</summary>
	public sealed class RowCountSources : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Lead>([new(nameof(Lead.Id))])
			.ConfigureDefaultOrder<Contract>([new(nameof(Contract.Id))])
			.Store((MomentContext db) => db, new QueryPreset().AtStartup((services, none) => services.GetService<QueryPreset>() ?? none), s => s
				.AddSource("Leads", db => db.Leads)
				.AddSource("Contracts", db => db.Contracts));
	}

	/// <summary>The same with a count read from the row, which SQLite's preset refuses.</summary>
	public abstract class RowReadCountTests<TFixture>(TFixture fixture) : RowCountTests<TFixture>(fixture)
		where TFixture : ProviderFixture
	{
		[Theory]
		[InlineData("Contracts|OrderBy(Id)|Take(Id - 2)|Count()")]
		[InlineData("Contracts|OrderBy(Id)|Skip(Id - 2)|Count()")]
		[InlineData("Contracts|OrderBy(Id)|Skip(1)|Take(Id - 2)|Count()")]
		[InlineData("Contracts|OrderBy(Id)|Skip(Id - 2)|Take(Id - 2)|Sum(Id)")]
		[InlineData("Contracts|Take(Contracts|Count() - 1)|Count()")]
		[InlineData("Contracts|Skip(Contracts|Count() - 3)|Count()")]
		[InlineData("Contracts|OrderBy(Id)|Skip(1)|Select(Id)|Take(Id - 2)|Sum()")]
		public Task ReadFromTheRow_Runs(string column) => SameAsInMemory(new() { Columns = [column], Order = [new TableOrder("Id")] });
	}

	public sealed class SqliteRowCountTests(SqliteFixture fixture) : RowCountTests<SqliteFixture>(fixture);

	public sealed class SqlServerRowCountTests(SqlServerFixture fixture) : RowReadCountTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlRowCountTests(PostgreSqlFixture fixture) : RowReadCountTests<PostgreSqlFixture>(fixture);
}
