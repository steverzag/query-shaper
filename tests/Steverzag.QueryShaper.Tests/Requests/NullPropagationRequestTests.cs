using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Describing;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Ordering;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// What Shapely Shop findings N4 and N6 broke, now that a value that can be null is typed nullable: <c>OrderNulls</c>
	/// moves it, <c>IsEmpty</c> finds it, and the description offers <c>IsEmpty</c>.
	/// </summary>
	public class NullPropagationRequestTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Reviews.Stars average: 1 → 4.5, 2 → 3, 3 → null (no reviews), 4 → 3.33
		// Category.Parent (optional): null for 1 and 3, Tools (Id 1) for 2 and 4

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(NullsPosition? nulls = null) => new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.OrderNulls = nulls)
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private int[] Ids(IQueryShaper shaper, string json)
		{
			using var context = Database.CreateContext();
			return [.. shaper.Apply(context.Products, JsonSerializer.Deserialize<QueryRequest>(json, Web)!).Select(p => p.Id)];
		}

		[Fact]
		public void OrderNulls_MovesARoundedAverage()
		{
			const string json = """{ "order": [ { "field": "Reviews.Stars|$FN_AGGR_AVG|$FN_MATH_ROUND(2)", "direction": "Descending" } ] }""";

			Assert.Equal([1, 4, 2, 3], Ids(Shaper(NullsPosition.Last), json));
			Assert.Equal([3, 1, 4, 2], Ids(Shaper(NullsPosition.First), json));
		}

		[Fact]
		public void OrderNulls_MovesAValueBehindAnOptionalNavigation()
		{
			const string json = """{ "order": [ { "field": "Category.Parent.Id" }, { "field": "Id" } ] }""";

			Assert.Equal([2, 4, 1, 3], Ids(Shaper(NullsPosition.Last), json));
			Assert.Equal([1, 3, 2, 4], Ids(Shaper(NullsPosition.First), json));
		}

		[Theory]
		[InlineData("Category.Parent.Id", "IsEmpty", new[] { 1, 3 })]
		[InlineData("Category.Parent.Id", "IsNotEmpty", new[] { 2, 4 })]
		[InlineData("Category.Parent.Name|$FN_STR_LENGTH", "IsEmpty", new[] { 1, 3 })]
		[InlineData("Reviews.Stars|$FN_AGGR_AVG|$FN_MATH_ROUND(2)", "IsNotEmpty", new[] { 1, 2, 4 })]
		public void IsEmpty_FindsTheNulls(string field, string condition, int[] expected)
		{
			var json = $$"""{ "filters": [ { "field": "{{field}}", "condition": "{{condition}}" } ], "order": [ { "field": "Id" } ] }""";
			Assert.Equal(expected, Ids(Shaper(), json));
		}

		[Fact]
		public void TheDescription_OffersIsEmpty()
		{
			var parent = Shaper().DescribeFields<Product>("Category.Parent");
			var id = parent.Fields.Single(f => f.Selector == "Category.Parent.Id");
			Assert.Equal(typeof(int?), id.ChainType);
			Assert.Contains(FilterCondition.IsEmpty, id.Conditions);

			var rounded = Shaper().DescribeFields<Product>("Reviews.Stars|$FN_AGGR_AVG|$FN_MATH_ROUND(2)");
			Assert.Equal(typeof(double?), rounded.ChainType);
		}
	}
}
