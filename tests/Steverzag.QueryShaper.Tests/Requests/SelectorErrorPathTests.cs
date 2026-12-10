using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>Every selector error in a request is a <see cref="QueryRequestException"/> at its field (decision 062, Shapely Shop finding 17).</summary>
	public class SelectorErrorPathTests
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(SelectorPolicy? filter = null)
			=> new ServiceCollection()
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => { if (filter is not null) o.SelectorPolicy = filter; })
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();

		private static QueryRequest Bind(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		private static QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
		{
			var request = Bind(json);
			return Assert.Throws<QueryRequestException>(() => (shaper ?? Shaper()).Query(Enumerable.Empty<Product>().AsQueryable(), request));
		}

		private static string FilterOn(string field) => $$"""{ "filters": [ { "field": "{{field}}", "condition": "Equals", "value": "x" } ] }""";
		private static string OrderBy(string field) => $$"""{ "order": [ { "field": "{{field}}" } ] }""";

		[Theory]
		[InlineData("Name|", "Empty part: '|' must sit between two parts. Position 5 in 'Name|'.")]
		[InlineData("Nmae", "Property 'Nmae' was not found on type 'Product'. Position 0 in 'Nmae'.")]
		[InlineData("Name|Nope()", "Position 5 in 'Name|Nope()'.")]
		[InlineData("Name|Trim()|Nmae", "Property 'Nmae' was not found on type 'string'. Position 12 in 'Name|Trim()|Nmae'.")]
		[InlineData("Coalesce(Name, Nmae)", "Property 'Nmae' was not found on type 'Product'. Position 15 in 'Coalesce(Name, Nmae)'.")]
		public void AFilterField_AndAnOrderField_FailTheSameWay(string field, string detailEnd)
		{
			var filter = Rejected(FilterOn(field));
			var order = Rejected(OrderBy(field));

			Assert.Equal("filters[0].field", filter.Path);
			Assert.Equal("order[0].field", order.Path);
			Assert.EndsWith(detailEnd, filter.Detail);
			Assert.Equal(order.Detail, filter.Detail);
			Assert.IsType<SelectorParseException>(filter.InnerException);
		}

		[Theory]
		[InlineData("Price|$FN_MATH_ROUND(2)", "'$' is reserved; write it inside a quoted string to use it as text. Position 6 in 'Price|$FN_MATH_ROUND(2)'.")]
		[InlineData("Name|$FN_STR_LENGTH", "'$' is reserved; write it inside a quoted string to use it as text. Position 5 in 'Name|$FN_STR_LENGTH'.")]
		public void TheOldFunctionSyntax_IsAReservedDollar_ReportedAtTheField(string field, string detail)
		{
			var filter = Rejected(FilterOn(field));
			var order = Rejected(OrderBy(field));

			Assert.Equal("filters[0].field", filter.Path);
			Assert.Equal("order[0].field", order.Path);
			Assert.Equal(detail, filter.Detail);
			Assert.Equal(detail, order.Detail);
		}

		[Fact]
		public void ASyntaxErrorInANestedFilter_HasThePathToIt()
		{
			var ex = Rejected("""
				{ "filters": [ { "field": "Name", "condition": "IsEmpty" },
				               { "filters": [ { "field": "Name", "condition": "IsEmpty" },
				                              { "field": "Price +", "condition": "Equals", "value": 1 } ] } ] }
				""");

			Assert.Equal("filters[1].filters[1].field", ex.Path);
		}

		[Fact]
		public void ApplyFilters_ReportsItRelativeToTheList()
		{
			var request = Bind(FilterOn("Name|"));

			var ex = Assert.Throws<QueryRequestException>(() => Shaper().Filter(Enumerable.Empty<Product>().AsQueryable(), request.Filters));

			Assert.Equal("[0].field", ex.Path);
		}

		[Fact]
		public void ASyntaxError_IsReportedBeforeAHiddenMember()
		{
			var ex = Rejected(FilterOn("Quantity|"), Shaper(SelectorPolicy.All.Hide<Product>(p => p.Quantity)));

			Assert.Equal("filters[0].field", ex.Path);
			Assert.StartsWith("Empty part", ex.Detail);
		}

		[Fact]
		public void ASelectorOverTheLimits_IsReportedAtItsField()
		{
			var ex = Rejected(FilterOn(string.Join(".", Enumerable.Repeat("Category", 300))));

			Assert.Equal("filters[0].field", ex.Path);
		}

		[Fact]
		public void TheBodyStillFailsAtBinding_WhenItsShapeIsWrong()
		{
			var badCondition = Assert.Throws<JsonException>(() => Bind("""{ "filters": [ { "field": "Name|", "condition": "Nope" } ] }"""));
			var notAString = Assert.Throws<JsonException>(() => Bind("""{ "filters": [ { "field": 5, "condition": "Equals" } ] }"""));

			Assert.Equal("$.filters[0]", badCondition.Path);
			Assert.Contains("A selector must be a string, not a number", notAString.Message);
		}
	}
}
