#pragma warning disable CS0618 // GroupRequest and ApplyGrouped are obsolete (decision 083) and still tested until removed.
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// <see cref="QueryShaperOptions.UnsupportedConditions"/>: a filter condition the database can't run on a type is a request
	/// error. The guard doesn't depend on the type, so these use <see cref="decimal"/>; the SQLite preset is checked against a
	/// real database in <c>ConditionGuardProviderTests</c>.
	/// </summary>
	public class UnsupportedConditionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly UnsupportedCondition[] DecimalComparisons =
		[
			new(typeof(decimal), FilterCondition.GreaterThan),
			new(typeof(decimal), FilterCondition.LessThan),
		];

		private static IQueryShaper Shaper(IEnumerable<UnsupportedCondition>? unsupported = null)
			=> new ServiceCollection()
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => { if (unsupported is not null) o.UnsupportedConditions.UnionWith(unsupported); })
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();

		private static QueryRequest Bind(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		[Fact]
		public void TheDefault_IsEmpty_SoEveryConditionIsBuilt()
		{
			Assert.Empty(new QueryShaperOptions().UnsupportedConditions);
			using var context = Database.CreateContext();

			var rows = Shaper().Apply(context.Products, Bind("""{ "filters": [ { "field": "Price", "condition": "GreaterThan", "value": 0 } ] }""")).ToList();

			Assert.NotEmpty(rows);
		}

		[Theory]
		[InlineData("Price")]
		[InlineData("Price|Round()")]
		[InlineData("Greatest(Price, 1)")]
		public void AnUnsupportedCondition_IsReportedAtItsCondition(string field)
		{
			using var context = Database.CreateContext();
			var json = $$"""{ "filters": [ { "field": "Name", "condition": "IsNotEmpty" }, { "field": {{JsonSerializer.Serialize(field)}}, "condition": "GreaterThan", "value": 1 } ] }""";

			var ex = Assert.Throws<QueryRequestException>(() => Shaper(DecimalComparisons).Apply(context.Products, Bind(json)));

			Assert.Equal("filters[1].condition", ex.Path);
			Assert.Equal($"'{field}' can't use GreaterThan: the database can't run it on decimal values.", ex.Detail);
		}

		[Fact]
		public void InAGroup_ThePathPointsInsideIt()
		{
			var json = """{ "filters": [ { "connector": "Or", "filters": [ { "field": "Name", "condition": "IsNotEmpty" }, { "field": "Price", "condition": "LessThan", "value": 5 } ] } ] }""";

			var ex = Assert.Throws<QueryRequestException>(() => Shaper(DecimalComparisons).Apply(Array.Empty<Product>().AsQueryable(), Bind(json)));

			Assert.Equal("filters[0].filters[1].condition", ex.Path);
		}

		[Fact]
		public void OtherConditions_AndOtherTypes_StillRun()
		{
			using var context = Database.CreateContext();
			var json = """
				{ "filters": [
					{ "field": "Price", "condition": "GreaterThanOrEqual", "value": 0 },
					{ "field": "Price", "condition": "NotEquals", "value": -1 },
					{ "field": "Score", "condition": "GreaterThan", "value": -1 } ] }
				""";

			Assert.NotEmpty(Shaper(DecimalComparisons).Apply(context.Products, Bind(json)).ToList());
		}

		[Fact]
		public void AHavingFilter_IsCheckedOnTheAggregate()
		{
			var request = new GroupRequest
			{
				GroupBy = ["Category.Name"],
				Having = [new ConditionNode { Field = "Price|Sum()", Condition = FilterCondition.GreaterThan, Value = 10m }],
			};

			var ex = Assert.Throws<QueryRequestException>(() => Shaper(DecimalComparisons).ApplyGrouped(Array.Empty<Product>().AsQueryable(), request));

			Assert.Equal("having[0].condition", ex.Path);
		}

		[Fact]
		public void ANullSet_FailsWhenTheShaperIsResolved()
		{
			var provider = new ServiceCollection()
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.UnsupportedConditions = null!)
				.BuildServiceProvider();

			var ex = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IQueryShaper>());
			Assert.Contains(nameof(QueryShaperOptions.UnsupportedConditions), ex.Message);
		}
	}
}
