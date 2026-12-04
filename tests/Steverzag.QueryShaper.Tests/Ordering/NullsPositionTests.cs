#pragma warning disable CS0618 // GroupRequest and ApplyGrouped are obsolete (decision 083) and still tested until removed.
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Ordering
{
	public class ProductNullableDefaultOrderConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.NullableQuantity)), new(nameof(Product.Id))]);
	}

	/// <summary>
	/// <see cref="QueryShaperOptions.OrderNulls"/>: where null values go in every order the shaper applies, whatever the
	/// direction and the database (Shapely Shop finding N5, decision 073).
	/// </summary>
	public class NullsPositionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// NullableQuantity: 1 → 100, 2 → null, 3 → 0, 4 → 200
		// Reviews.Stars average: 1 → 4.5, 2 → 3, 3 → null (no reviews), 4 → 3.33
		// Category: 1 Tools, 2 Garden, 3 Tools, 4 Garden

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper<TConfiguration>(NullsPosition? nulls) where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(o => o.OrderNulls = nulls)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static IQueryShaper Shaper(NullsPosition? nulls) => Shaper<ProductSearchAndMapConfiguration>(nulls);

		private static QueryRequest Request(string field, string direction)
			=> JsonSerializer.Deserialize<QueryRequest>($$"""{ "order": [ { "field": "{{field}}", "direction": "{{direction}}" } ] }""", Web)!;

		private int[] Ids(IQueryShaper shaper, QueryRequest request)
		{
			using var context = Database.CreateContext();
			return [.. shaper.Apply(context.Products, request).Select(p => p.Id)];
		}

		private int[] IdsInMemory(IQueryShaper shaper, QueryRequest request)
		{
			using var context = Database.CreateContext();
			return [.. shaper.Apply(context.Products.ToList().AsQueryable(), request).Select(p => p.Id)];
		}

		[Theory]
		[InlineData("Ascending", null, new[] { 2, 3, 1, 4 })]
		[InlineData("Ascending", NullsPosition.First, new[] { 2, 3, 1, 4 })]
		[InlineData("Ascending", NullsPosition.Last, new[] { 3, 1, 4, 2 })]
		[InlineData("Descending", null, new[] { 4, 1, 3, 2 })]
		[InlineData("Descending", NullsPosition.First, new[] { 2, 4, 1, 3 })]
		[InlineData("Descending", NullsPosition.Last, new[] { 4, 1, 3, 2 })]
		public void ANullableProperty(string direction, NullsPosition? nulls, int[] expected)
		{
			var request = Request(nameof(Product.NullableQuantity), direction);
			Assert.Equal(expected, Ids(Shaper(nulls), request));
			Assert.Equal(expected, IdsInMemory(Shaper(nulls), request));
		}

		[Theory]
		[InlineData("Descending", NullsPosition.Last, new[] { 1, 4, 2, 3 })]
		[InlineData("Descending", NullsPosition.First, new[] { 3, 1, 4, 2 })]
		[InlineData("Ascending", NullsPosition.Last, new[] { 2, 4, 1, 3 })]
		public void AnAverageOfNoReviews_IsNull(string direction, NullsPosition nulls, int[] expected)
		{
			Assert.Equal(expected, Ids(Shaper(nulls), Request("Reviews.Stars|Average()", direction)));
		}

		[Fact]
		public void AValueThatCantBeNull_IsOrderedAsWithout()
		{
			Assert.Equal([4, 1, 3, 2], Ids(Shaper(NullsPosition.First), Request(nameof(Product.Quantity), "Descending")));
		}

		[Fact]
		public void EveryOrderOfARequest_UsesIt()
		{
			var request = JsonSerializer.Deserialize<QueryRequest>(
				"""{ "order": [ { "field": "Category.Name" }, { "field": "NullableQuantity", "direction": "Descending" } ] }""", Web)!;
			Assert.Equal([2, 4, 1, 3], Ids(Shaper(NullsPosition.First), request));
		}

		[Fact]
		public void ADefaultOrder_UsesIt()
		{
			Assert.Equal([3, 1, 4, 2], Ids(Shaper<ProductNullableDefaultOrderConfiguration>(NullsPosition.Last), new QueryRequest()));
			Assert.Equal([2, 3, 1, 4], Ids(Shaper<ProductNullableDefaultOrderConfiguration>(null), new QueryRequest()));
		}

		[Fact]
		public void TheExtensionMethods_HaveNoOptions_AndLeaveItToTheDatabase()
		{
			using var context = Database.CreateContext();
			var ids = context.Products.ApplyOrder([new OrderParameters(nameof(Product.NullableQuantity), OrderDirection.Descending)])
				.Select(p => p.Id).ToArray();
			Assert.Equal([4, 1, 3, 2], ids);
		}

		[Theory]
		[InlineData("Ascending", NullsPosition.Last, new object?[] { 0, 100, 200, null })]
		[InlineData("Descending", NullsPosition.First, new object?[] { null, 200, 100, 0 })]
		[InlineData("Descending", NullsPosition.Last, new object?[] { 200, 100, 0, null })]
		public void AGroupedRequest_UsesIt(string direction, NullsPosition nulls, object?[] expected)
		{
			var request = JsonSerializer.Deserialize<GroupRequest>(
				$$"""{ "groupBy": ["NullableQuantity"], "order": [ { "column": 0, "direction": "{{direction}}" } ] }""", Web)!;

			using var context = Database.CreateContext();
			var keys = Shaper(nulls).ApplyGroupedPaged(context.Products, request).Rows.Select(row => row[0]).ToArray();
			Assert.Equal(expected, keys);
		}

		[Fact]
		public void AGroupedRequestsKeyTieBreaker_UsesIt()
		{
			var request = JsonSerializer.Deserialize<GroupRequest>("""{ "groupBy": ["NullableQuantity"] }""", Web)!;

			using var context = Database.CreateContext();
			var keys = Shaper(NullsPosition.Last).ApplyGroupedPaged(context.Products, request).Rows.Select(row => row[0]).ToArray();
			Assert.Equal([0, 100, 200, null], keys);
		}
	}
}
