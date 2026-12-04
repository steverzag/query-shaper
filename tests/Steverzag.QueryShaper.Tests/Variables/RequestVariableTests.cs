using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Variables
{
	public sealed class VariablesConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))]);
	}

	/// <summary>
	/// Decision 083 on SQLite: a request's <c>let</c> names literals (sent as parameters) and aggregates over the filtered
	/// rows or all rows (computed once, as a subquery, before the page and the cursor).
	/// </summary>
	public class RequestVariableTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// | Id | Name   | Quantity | Price | IsActive |    all rows: Sum(Quantity) 350, Average(Quantity) 87.5
		// | 1  | Hammer | 100      | 19.99 | true     |
		// | 2  | Shovel | 0        | 0     | true     |
		// | 3  | Wrench | 50       | 9.99  | false    |
		// | 4  | Rake   | 200      | 29.99 | true     |

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<VariablesConfiguration>(o => configure?.Invoke(o))
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static QueryRequest Request(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		private static string Where(string condition) => $$"""{ "field": "{{condition.Replace("\"", "\\\"")}}", "condition": "Equals", "value": true }""";

		private int[] Ids(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return (shaper ?? Shaper()).Apply(context.Products, Request(json)).Select(p => p.Id).ToArray();
		}

		private QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.Throws<QueryRequestException>(() => Ids(json, shaper));

		[Theory]
		[InlineData("60", "Quantity > :min", new[] { 1, 4 })]
		[InlineData("10", "Price > :min", new[] { 1, 4 })]
		[InlineData("9.99m", "Price == :min", new[] { 3 })]
		[InlineData("\\\"Rake\\\"", "Name == :min", new[] { 4 })]
		[InlineData("true", "IsActive == :min", new[] { 1, 2, 4 })]
		[InlineData("50 * 2", "Quantity >= :min", new[] { 1, 4 })]
		public void ALiteral_FiltersRows(string literal, string condition, int[] expected)
			=> Assert.Equal(expected, Ids($$"""{ "let": { "min": "{{literal}}" }, "filters": [{{Where(condition)}}] }"""));

		[Fact]
		public void ALiteral_IsAParameter()
		{
			using var context = Database.CreateContext();
			var request = Request($$"""{ "let": { "min": "987654" }, "filters": [{{Where("Quantity > :min")}}] }""");

			var sql = Shaper().Apply(context.Products, request).ToQueryString();

			Assert.DoesNotContain("987654", string.Concat(sql.Split('\n').Where(line => !line.StartsWith(".param set"))));
		}

		[Fact]
		public void AVariableOverAllRows_CanBeUsedInAFilter()
			=> Assert.Equal([1, 4], Ids($$"""
				{ "let": { "avg": { "selector": "Average(Quantity)", "over": "all" } },
				  "filters": [{{Where("Quantity > :avg")}}] }
				"""));

		[Fact]
		public void AVariableOverAllRows_IgnoresTheFilters()
			=> Assert.Equal([1], Ids($$"""
				{ "let": { "avg": { "selector": "Average(Quantity)", "over": "ALL" } },
				  "filters": [{{Where("Quantity < 150")}}, {{Where("Quantity > :avg")}}] }
				"""));

		[Fact]
		public void AVariableOverTheFilteredRows_IsRejectedInAFilter()
		{
			var exception = Rejected($$"""{ "let": { "total": "Sum(Quantity)" }, "filters": [{{Where("Quantity < 150")}}, { "filters": [{{Where("Quantity * 2 > :total")}}] }] }""");

			Assert.Equal("filters[1].filters[0].field", exception.Path);
			Assert.Equal("':total' is computed over the filtered rows, so a filter can't use it. Give it \"over\": \"all\" to compute it over every row.", exception.Detail);
		}

		[Theory]
		[InlineData("filtered", new[] { 1, 3, 2 })]
		[InlineData("all", new[] { 1, 2, 3 })]
		public void AnOrder_UsesTheVariableOverItsRows(string over, int[] expected)
			=> Assert.Equal(expected, Ids($$"""
				{ "let": { "avg": { "selector": "Average(Quantity)", "over": "{{over}}" } },
				  "filters": [{{Where("Quantity < 150")}}],
				  "order": [{ "field": "Quantity >= :avg", "direction": "Descending" }] }
				"""));

		[Fact]
		public void ATotal_IsComputedOnce_AsASubquery()
		{
			using var context = Database.CreateContext();
			var request = Request($$"""{ "let": { "total": "Sum(Quantity)" }, "filters": [{{Where("IsActive")}}], "order": [{ "field": "Quantity / :total" }] }""");

			var sql = Shaper().Apply(context.Products, request).ToQueryString();

			Assert.Contains("SELECT COALESCE(SUM(", sql);
			Assert.Equal(1, sql.Split("ORDER BY").Length - 1);
		}

		[Fact]
		public async Task APage_UsesTheTotalOfEveryFilteredRow_NotOfThePage()
		{
			await using var context = Database.CreateContext();
			var request = Request("""
				{ "let": { "avg": "Average(Quantity)" },
				  "filters": [{ "field": "Quantity < 150", "condition": "Equals", "value": true }],
				  "order": [{ "field": "Quantity >= :avg", "direction": "Descending" }],
				  "page": { "index": 2, "size": 1 } }
				""");

			var page = await Shaper().ApplyPagedAsync(context.Products, request);

			Assert.Equal([3], page.Select(p => p.Id));
			Assert.Equal(3, page.TotalCount);
		}

		[Fact]
		public async Task ACursor_WalksTheSameOrder_AndRejectsOtherVariables()
		{
			var shaper = Shaper();
			var json = """
				{ "let": { "avg": "Average(Quantity)" },
				  "filters": [{ "field": "Quantity < 150", "condition": "Equals", "value": true }],
				  "order": [{ "field": "Quantity >= :avg", "direction": "Descending" }] }
				""";
			var ids = new List<int>();
			string? after = null;
			do
			{
				await using var context = Database.CreateContext();
				var page = await shaper.ApplyCursorPagedAsync(context.Products, Request(json) with { Page = new PageRequest(Size: 1) { After = after } });
				ids.AddRange(page.Items.Select(p => p.Id));
				after = page.NextCursor;
			}
			while (after is not null && ids.Count < 10);

			Assert.Equal([1, 3, 2], ids);

			await using var other = Database.CreateContext();
			var first = await shaper.ApplyCursorPagedAsync(other.Products, Request(json) with { Page = new PageRequest(Size: 1) });
			var changed = Request(json.Replace("Average(Quantity)", "Max(Quantity)")) with { Page = new PageRequest(Size: 1) { After = first.NextCursor } };
			var exception = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ApplyCursorPagedAsync(other.Products, changed));
			Assert.Equal("page.after", exception.Path);
		}

		[Fact]
		public void NoRows_LeaveTheTotalAtZero_WithoutAnError()
			=> Assert.Empty(Ids($$"""
				{ "let": { "total": "Sum(Quantity)" }, "filters": [{{Where("Quantity > 1000")}}],
				  "order": [{ "field": "Quantity / :total" }] }
				"""));

		[Theory]
		[InlineData("""{ "order": [{ "field": ":nope" }] }""", "order[0].field", "Unknown name ':nope'.")]
		[InlineData("""{ "let": { "a": "1", "b": ":a" } }""", "let.b", "Unknown name ':a'.")]
		[InlineData("""{ "let": { "1x": "1" } }""", "let.1x", "'1x' isn't a valid variable name: use a letter or '_', then letters, digits or '_'.")]
		[InlineData("""{ "let": { "x": null } }""", "let.x", "A variable needs a selector.")]
		[InlineData("""{ "let": { "q": "Quantity" } }""", "let.q", "'Quantity' is a collection of int values. A variable is one value: a literal, or an aggregate over the rows such as Sum(Quantity) or Count().")]
		[InlineData("""{ "let": { "s": "Sum(Missing)" } }""", "let.s", null)]
		public void AnInvalidVariable_IsRejectedAtItsPath(string json, string path, string? detail)
		{
			var exception = Rejected(json);

			Assert.Equal(path, exception.Path);
			if (detail is not null)
			{
				Assert.StartsWith(detail, exception.Detail);
			}
		}

		[Fact]
		public void TooManyVariables_AreRejected()
		{
			var exception = Rejected("""{ "let": { "a": "1", "b": "2" } }""", Shaper(o => o.MaxVariables = 1));

			Assert.Equal("let", exception.Path);
			Assert.Equal("A request can have at most 1 variables, not 2.", exception.Detail);
		}

		[Fact]
		public void AVariable_IsCheckedAgainstTheMemberFilter()
		{
			var shaper = Shaper(o => o.MemberFilter = MemberFilter.All.Hide<Product>(p => p.Price));

			Assert.Equal("let.p", Rejected("""{ "let": { "p": "Sum(Price)" } }""", shaper).Path);
		}

		[Fact]
		public void Json_ReadsTheShorthandAndTheObject()
		{
			var request = Request("""{ "let": { "a": "Sum(Quantity)", "b": { "selector": "Count()", "over": "all" } } }""");

			Assert.Equal(new QueryVariable("Sum(Quantity)"), request.Let["a"]);
			Assert.Equal(new QueryVariable("Count()", VariableRows.All), request.Let["b"]);
			Assert.Equal("""{"a":"Sum(Quantity)","b":{"selector":"Count()","over":"All"}}""", JsonSerializer.Serialize(request.Let, Web));
		}

		[Theory]
		[InlineData("""{ "let": { "a": 5 } }""")]
		[InlineData("""{ "let": { "a": { "over": "all" } } }""")]
		[InlineData("""{ "let": { "a": { "selector": "Count()", "over": "some" } } }""")]
		public void Json_RejectsAMalformedVariable(string json)
			=> Assert.ThrowsAny<JsonException>(() => Request(json));

		[Fact]
		public void TheLimit_IsDescribed()
			=> Assert.Equal(7, Shaper(o => o.MaxVariables = 7).DescribeFields<Product>().Limits.MaxVariables);
	}
}
