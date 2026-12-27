using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// The selectors of "Selectors over related rows" in <c>docs/query-shaper/reference/requests.md</c>, and the functions new in
	/// PropertySelectors 1.1 and 1.2, give what they give in memory on every database.
	/// </summary>
	public abstract class CollectionSelectorTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<SqliteQueryShapeTests.LeadsConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private async Task SameAsInMemory(TableRequest request)
		{
			await using var context = fixture.CreateContext();
			var memory = (await context.Leads.Include(l => l.Contracts).ToListAsync()).AsQueryable();
			var expected = Shaper(null).Table(memory, request);

			Assert.NotEmpty(expected.Rows);
			Assert.Equal(expected.Rows, (await Shaper(fixture.Preset).TableAsync(context.Leads, request)).Rows);
		}

		private static List<FilterNode> Where(string field) => [new ConditionNode { Field = field, Condition = FilterCondition.Equals, Value = true }];

		[Theory]
		[InlineData("Contracts|Any()")]
		[InlineData("Contracts|Any(Amount > 1000)")]
		[InlineData("Contracts|All(SignedAt != null)")]
		[InlineData("Contracts|Any(RepId == $root.RepId)")]
		[InlineData("Contracts|Count(Amount > 500) > 0")]
		[InlineData("Contracts|Where(SignedAt == null)|Sum(Amount) > 100")]
		[InlineData("RepId|In(8, 9)")]
		[InlineData("Status|In(\"Won\", \"Lost\")")]
		[InlineData("Id % 2 == 0")]
		[InlineData("Abs(Id - 4) > 1")]
		[InlineData("RepId|In(Contracts|Select(RepId))")]
		[InlineData("Id|In(1, Contracts|Select(Id))")]
		[InlineData("Join(\"-\", Id|ToText()) != \"1\"")]
		public Task AFilter_MatchesLinqToObjects(string field)
			=> SameAsInMemory(new() { Filters = Where(field), Columns = ["Id"], Order = [new TableOrder("Id")] });

		[Theory]
		[InlineData("Contracts|Any(Amount > 1000)")]
		[InlineData("Contracts|OrderByDescending(SignedAt)|Take(3)|Sum(Id)")]
		[InlineData("Contracts|OrderByDescending(SignedAt)|First()|Id")]
		[InlineData("Contracts|Select(RepId)|Distinct()|Count()")]
		[InlineData("Contracts|Count(Amount > 1000) * 100 / Contracts|Count()")]
		[InlineData("Contracts|OrderByDescending(SignedAt)|Take(3)|Average(Id)")]
		[InlineData("Contracts|Where(SignedAt == null)|Sum(RepId)")]
		[InlineData("Abs(3 - Id)")]
		[InlineData("Id % 3")]
		[InlineData("(1 - Id) % 3")]
		[InlineData("Status|ToInt() * 10")]
		[InlineData("Id|Format(\"000\")")]
		[InlineData("Join(\"-\", Id|ToText())")]
		public Task AColumn_MatchesLinqToObjects(string column)
			=> SameAsInMemory(new() { Columns = ["Id", column], Order = [new TableOrder("Id")] });

		[Theory]
		[InlineData("Count(Id > 2) * 100 / Count()")]
		[InlineData("Any(Status == \"Lost\")")]
		[InlineData("All(Id > 2)")]
		[InlineData("OrderByDescending(CreatedAt)|Take(2)|Sum(Id)")]
		[InlineData("OrderByDescending(CreatedAt)|First()|Status")]
		[InlineData("Select(Status)|Distinct()|Count()")]
		[InlineData("Where(Contracts|Any())|Count()")]
		[InlineData("Sum(Id)|Format(\"000\")")]
		public Task AGroupsColumn_MatchesLinqToObjects(string column)
			=> SameAsInMemory(new() { GroupBy = ["RepId"], Columns = [column], Order = [new TableOrder("RepId")] });

		[Fact]
		public Task AKeyAnOrderAndHaving_MatchLinqToObjects() => SameAsInMemory(new()
		{
			GroupBy = ["Contracts|Any()"], Columns = ["Count()"], Having = Where("Any(Id > 3)"), Order = [new TableOrder("Count(Id > 2)")],
		});

		/// <summary>EF Core maps arithmetic on an enum's number as the enum, so the value was a LeadStatus.</summary>
		[Fact]
		public async Task ANumberFromAnEnum_IsANumber_InEveryTable()
		{
			const string Number = "Status|ToInt() + Id";
			await SameAsInMemory(new() { Columns = [Number, "Id|Previous(1)", "Status|ToInt()"], Order = [new TableOrder("Id")] });
			await SameAsInMemory(new() { GroupBy = [Number], Columns = ["Max(Status|ToInt() * 10)", "OrderBy(Id)|First()|Status|ToInt() * 10"], Order = [new TableOrder(0)] });
			await SameAsInMemory(new() { GroupBy = [Number, "RepId"], Columns = ["Count()|Previous(1)"], Order = [new TableOrder(0), new TableOrder(1)] });

			await using var context = fixture.CreateContext();
			foreach (var request in new TableRequest[]
			{
				new() { Columns = [Number], Order = [new TableOrder("Id")] },
				new() { GroupBy = [Number], Columns = ["Count()"], Order = [new TableOrder(0)] },
			})
			{
				var rows = (await Shaper(fixture.Preset).CursorTableAsync(context.Leads, request)).Rows;

				Assert.NotEmpty(rows);
				Assert.All(rows, r => Assert.IsType<int>(r[0]));
			}
		}

		[Fact]
		public async Task ANumberFromAnEnum_IsANumber_InSelectValues()
		{
			await using var context = fixture.CreateContext();
			const string Number = "Status|ToInt() * 10";

			var rows = await context.Leads.OrderBy(l => l.Id).SelectValues([Number, "Status"]).ToListAsync();
			var groups = await context.Leads.GroupBy([Number, "Status"]).SelectValues(["Key.GroupKey0", "OrderBy(Id)|First()|Status|ToInt() * 10", "Key.GroupKey1"]).ToListAsync();

			Assert.Equal([30, 10, 20, 30, 10], rows.Select(r => r.Values[0].Value));
			Assert.All(rows, r => Assert.IsType<LeadStatus>(r.Values[1].Value));
			Assert.Equal(3, groups.Count);
			Assert.All(groups, g => Assert.Equal(Assert.IsType<int>(g.Values[0].Value), g.Values[1].Value));
			Assert.All(groups, g => Assert.IsType<LeadStatus>(g.Values[2].Value));
		}

		[Fact]
		public async Task AGuidWrittenAsText_IsCompared()
		{
			await using var context = fixture.CreateContext();
			var row = await context.Scalars.OrderBy(s => s.Id).FirstAsync();
			var request = new TableRequest { Filters = Where($"Code == \"{row.Code}\""), Columns = ["Code"] };

			var rows = (await Shaper(fixture.Preset).TableAsync(context.Scalars.OrderBy(s => s.Id), request)).Rows;

			Assert.NotEmpty(rows);
			Assert.All(rows, r => Assert.Equal(row.Code, r[0]));
		}

		/// <summary>PropertySelectors 1.2 compares them as double; as decimal, SQL Server rounded the double to two decimals.</summary>
		[Fact]
		public async Task ADecimalAndADouble_AreCompared()
		{
			await using var context = fixture.CreateContext();
			var request = new TableRequest { Filters = Where("Amount < Real"), Columns = ["Id"] };

			var rows = (await Shaper(fixture.Preset).TableAsync(context.Scalars.OrderBy(s => s.Id), request)).Rows;

			Assert.Equal([2], rows.Select(r => r[0]));
		}
	}

	public sealed class SqliteCollectionSelectorTests(SqliteFixture fixture) : CollectionSelectorTests<SqliteFixture>(fixture);

	public sealed class SqlServerCollectionSelectorTests(SqlServerFixture fixture) : CollectionSelectorTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlCollectionSelectorTests(PostgreSqlFixture fixture) : CollectionSelectorTests<PostgreSqlFixture>(fixture);
}
