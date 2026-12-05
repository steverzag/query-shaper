using System.Collections;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// <c>shaper.Validate</c> (Shapely Shop N12): the checks of <c>Page</c> and <c>Table</c>, page included, at the same
	/// paths, without reading the source.
	/// </summary>
	public class ValidateTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper<TConfiguration>(Action<QueryShaperOptions>? configure = null)
			where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null) => Shaper<TablesConfiguration>(configure);

		private static T Bind<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

		private static IQueryable<Product> Unreadable() => new NeverRead().AsQueryable();

		[Fact]
		public void AValidRequest_Passes_WithoutReadingTheSource()
		{
			Shaper().Validate(Unreadable(), Bind<QueryRequest>("""
				{ "search": "ham", "filters": [{ "field": "Quantity", "condition": "GreaterThan", "value": 1 }],
				  "order": [{ "field": "Name" }], "page": { "index": 2, "size": 50 } }
				"""));
			Shaper().Validate(Unreadable(), Bind<TableRequest>("""{ "groupBy": ["Category.Name"], "columns": ["Count()"] }"""));
			Shaper().Validate(Unreadable(), Bind<TableRequest>("""{ "let": { "total": "Sum(Quantity)" }, "columns": ["Quantity * 100 / :total"] }"""));
		}

		[Theory]
		[InlineData("""{ "page": { "size": 101 } }""", "page.size")]
		[InlineData("""{ "page": { "index": 0 } }""", "page.index")]
		[InlineData("""{ "page": { "after": "abc" } }""", "page.after")]
		[InlineData("""{ "filters": [{ "field": "Nme", "condition": "Equals", "value": 1 }] }""", "filters[0].field")]
		[InlineData("""{ "order": [{ "field": "Nme" }] }""", "order[0].field")]
		[InlineData("""{ "let": { "total": "Sum(Nme)" } }""", "let.total")]
		public void AnInvalidRequest_IsReportedAsPageReportsIt(string json, string path)
		{
			var request = Bind<QueryRequest>(json);
			using var context = Database.CreateContext();

			var validated = Assert.Throws<QueryRequestException>(() => Shaper().Validate(Unreadable(), request));
			var paged = Assert.Throws<QueryRequestException>(() => Shaper().Page(context.Products, request));

			Assert.Equal(path, validated.Path);
			Assert.Equal((paged.Path, paged.Detail), (validated.Path, validated.Detail));
		}

		[Theory]
		[InlineData("""{ "columns": ["Name"], "page": { "size": 101 } }""", "page.size")]
		[InlineData("""{ "groupBy": ["Category.Name"], "page": { "size": 101 } }""", "page.size")]
		[InlineData("""{ "columns": ["Sum(Quantity)"] }""", "columns[0]")]
		[InlineData("""{ "columns": [] }""", "columns")]
		[InlineData("""{ "groupBy": ["Category.Name"], "columns": ["Count()"], "order": [{ "column": 5 }] }""", "order[0].column")]
		[InlineData("""{ "groupBy": ["Tags"] }""", "groupBy[0]")]
		public void AnInvalidTable_IsReportedAsTableReportsIt(string json, string path)
		{
			var request = Bind<TableRequest>(json);
			using var context = Database.CreateContext();

			var validated = Assert.Throws<QueryRequestException>(() => Shaper().Validate(Unreadable(), request));
			var paged = Assert.Throws<QueryRequestException>(() => Shaper().Table(context.Products, request));

			Assert.Equal(path, validated.Path);
			Assert.Equal((paged.Path, paged.Detail), (validated.Path, validated.Detail));
		}

		[Fact]
		public void AGroupedTable_IsCheckedAgainstTheGroupPageSizes()
		{
			var shaper = Shaper(o => o.MaxGroupPageSize = 500);

			shaper.Validate(Unreadable(), Bind<TableRequest>("""{ "groupBy": ["Category.Name"], "page": { "size": 300 } }"""));
			var ex = Assert.Throws<QueryRequestException>(() => shaper.Validate(Unreadable(), Bind<TableRequest>("""{ "columns": ["Name"], "page": { "size": 300 } }""")));

			Assert.Equal(("page.size", "The page size can't be more than 100, not 300."), (ex.Path, ex.Detail));
		}

		[Fact]
		public void TheServersOrder_IsntPartOfTheCheck()
		{
			var shaper = Shaper<TablesWithoutDefaultOrderConfiguration>();

			shaper.Validate(Unreadable(), Bind<QueryRequest>("{}"));
			shaper.Validate(Unreadable(), Bind<TableRequest>("""{ "columns": ["Name"] }"""));
		}

		private sealed class NeverRead : IEnumerable<Product>
		{
			public IEnumerator<Product> GetEnumerator() => throw new InvalidOperationException("The source was read.");
			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
		}
	}
}
