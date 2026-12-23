using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>Selectors SQLite can't run are a request error, and the ones close to them that it can run still do.</summary>
	public sealed class SqliteQueryShapeTests(SqliteFixture fixture) : IClassFixture<SqliteFixture>
	{
		public sealed class LeadsConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<Lead>([new(nameof(Lead.Id))]);
		}

		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<LeadsConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Rows(string column, string? let = null) => new()
		{
			Columns = [column], Order = [new TableOrder("Id")], Let = let is null ? [] : new Dictionary<string, QueryVariable> { ["n"] = new() { Selector = let } },
		};

		private static TableRequest Groups(string column) => new() { GroupBy = ["RepId"], Columns = [column], Order = [new TableOrder("RepId")] };

		private async Task<QueryRequestException> Rejected(TableRequest request)
		{
			await using var context = fixture.CreateContext();
			return await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(SqlitePresets.Default).TableAsync(context.Leads, request));
		}

		private async Task SameAsInMemory(TableRequest request)
		{
			await using var context = fixture.CreateContext();
			var memory = (await context.Leads.Include(l => l.Contracts).ToListAsync()).AsQueryable();
			var expected = Shaper(null).Table(memory, request);

			Assert.NotEmpty(expected.Rows);
			Assert.Equal(expected.Rows, (await Shaper(SqlitePresets.Default).TableAsync(context.Leads, request)).Rows);
		}

		[Theory]
		[InlineData("Contracts|Take(Id)|Count()", "Take")]
		[InlineData("Contracts|Skip(Id - 1)|Count()", "Skip")]
		[InlineData("Contracts|OrderBy(Id)|Take($root.Id)|Sum(Id)", "Take")]
		[InlineData("Contracts|Take(Contracts|Count())|Count()", "Take")]
		public async Task ACountReadFromTheRow_IsRefused_AtItsPart(string column, string function)
		{
			var error = await Rejected(Rows(column));

			Assert.Equal("columns[0]", error.Path);
			Assert.Contains($"'{function}' can't read its count from the row", error.Message, StringComparison.Ordinal);
		}

		[Theory]
		[InlineData("OrderBy(Id)|Take($root|Count() - 1)|Sum(Id)")]
		[InlineData("Sum(Contracts|Take(Id)|Count())")]
		public async Task ACountReadFromTheGroup_OrItsRows_IsRefused(string column)
			=> Assert.Contains("can't read its count from the row", (await Rejected(Groups(column))).Message, StringComparison.Ordinal);

		[Theory]
		[InlineData("Contracts|Take(1)|Count()", null)]
		[InlineData("Contracts|Skip(2 - 1)|Count()", null)]
		[InlineData("Contracts|Take(:n)|Count()", "1")]
		[InlineData("Contracts|Take(:n)|Count()", "Count(Id > 1)")]
		public Task ACountThatIsTheSameForEveryRow_Runs(string column, string? let) => SameAsInMemory(Rows(column, let));

		[Theory]
		[InlineData("Count(Id > $root.Id|Min())")]
		[InlineData("Any(Id > $root.Id|Min())")]
		[InlineData("Where(Id == $root.Id|Max())|Sum(Id)")]
		[InlineData("Sum(Id - $root.Id|Min())")]
		[InlineData("Max($root|Count(Id > 1))")]
		[InlineData("Sum(Contracts|Count(Id > $root.Id|Min()))")]
		public async Task AnAggregateOfTheGroup_InsideAnother_IsARequestError(string column)
		{
			var error = await Rejected(Groups(column));

			Assert.Contains("can't compute an aggregate of the group", error.Message, StringComparison.Ordinal);
			Assert.Contains($"'{column}' at columns[0]", error.Message, StringComparison.Ordinal);
		}

		[Theory]
		[InlineData("Count($root.Id|Any($ > 4))")]
		[InlineData("OrderBy(Id - $root.Id|Min())|Take(1)|Sum(Id)")]
		[InlineData("OrderBy(Id)|Take(2)|Count(Id > $root.Id|Min())")]
		[InlineData("Sum(Id) - Min(Id)")]
		public Task AnAggregateSqliteCanCompute_Runs(string column) => SameAsInMemory(Groups(column));

		[Fact]
		public async Task WithoutRootInTheRequest_TheErrorIsTheApps()
		{
			await using var context = fixture.CreateContext();
			var shaper = Shaper(new QueryPreset { RecognizeDataError = _ => DataError.NestedAggregate });

			await Assert.ThrowsAsync<InvalidOperationException>(() => shaper.TableAsync(context.Leads, Groups("DistinctBy(Id)|Count()")));
		}
	}
}
