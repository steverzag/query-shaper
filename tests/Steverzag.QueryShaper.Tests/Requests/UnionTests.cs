using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class UnionSourcesConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.ConfigureSearch<Product>([nameof(Product.Name)])
			.AddSource("Products", (TestDbContext db) => db.Products.Where(p => p.IsActive))
			.AddSource("Categories", (TestDbContext db) => db.Categories)
			.AddSource("Reviews", (TestDbContext db) => db.Reviews);
	}

	/// <summary>Unions of named sources (decision 089.2–8, 12): branches appended into typed slots, used by alias.</summary>
	public class UnionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Products (active): 1 Hammer (Active, Tools), 2 Shovel (Draft, Garden), 4 Rake (Active, Garden).
		// Categories: 1 Tools, 2 Garden. Reviews: 6 (stars 5, 4 | 3 | 4, 4, 2), 4 of them with 4 stars or more.

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private const string Kinds = """
			"union": [
			  { "source": "Products",   "columns": { "Kind": "\"Products\"",   "Name": "Name" } },
			  { "source": "Categories", "columns": { "Kind": "\"Categories\"", "Name": "Name" } },
			  { "source": "Reviews",    "columns": { "Kind": "\"Reviews\"",    "Name": null } }
			]
			""";

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private TablePage Table(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return (shaper ?? Shaper()).WithContext(context).Table(Bind(json));
		}

		private async Task<TablePage> TableAsync(string json)
		{
			using var context = Database.CreateContext();
			return await Shaper().WithContext(context).TableAsync(Bind(json));
		}

		private QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.Throws<QueryRequestException>(() => Table(json, shaper));

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		[Fact]
		public void AUnion_CountedByKind_GivesOneRowPerBranch()
		{
			var page = Table($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""");

			Assert.Equal([["Categories", 2], ["Products", 3], ["Reviews", 6]], Rows(page));
			Assert.Equal(["Kind", "Count()"], page.Columns.Select(c => c.Selector));
		}

		[Fact]
		public async Task APerRowUnion_IsOrderedByBranch_ThenEachSourcesKey()
		{
			var page = await TableAsync("""
				{ "union": [
				    { "source": "Products",   "columns": { "Name": "Name" } },
				    { "source": "Categories", "columns": { "Name": "Name" } } ],
				  "columns": ["Name"] }
				""");

			Assert.Equal([["Hammer"], ["Shovel"], ["Rake"], ["Tools"], ["Garden"]], Rows(page));
			Assert.Equal(5, page.TotalCount);
		}

		[Fact]
		public async Task TheRequestsOrder_ComesFirst_AndPagesAreStable()
		{
			var page = await TableAsync($$"""{ {{Kinds}}, "filters": [{ "field": "Name", "condition": "IsNotEmpty" }], "columns": ["Name", "Kind"], "order": [{ "column": 0 }], "page": { "index": 2, "size": 2 } }""");

			Assert.Equal([["Rake", "Products"], ["Shovel", "Products"]], Rows(page));
		}

		[Fact]
		public void FiltersAndAliases_WorkAcrossTheUnion_AndPerBranch()
		{
			var page = Table("""
				{ "union": [
				    { "source": "Products", "columns": { "Kind": "\"Products\"", "Score": "Quantity" } },
				    { "source": "Reviews",  "columns": { "Kind": "\"Reviews\"",  "Score": "Stars" },
				      "filters": [{ "field": "Stars", "condition": "GreaterThanOrEqual", "value": 4 }] } ],
				  "filters": [{ "field": "Score", "condition": "GreaterThan", "value": 0 }],
				  "groupBy": ["Kind"], "columns": ["Count()", "Score|Max()", "Sum(Score)"] }
				""");

			Assert.Equal([["Products", 2, 200L, 300L], ["Reviews", 4, 5L, 17L]], Rows(page));
			Assert.Equal(typeof(long?), page.Columns[2].Type);
		}

		[Fact]
		public void AnIntegerWithADecimal_WidensToDecimal_AndEnumsGoByName()
		{
			var page = Table("""
				{ "union": [
				    { "source": "Products", "columns": { "Value": "Price", "Label": "Status" } },
				    { "source": "Reviews",  "columns": { "Value": "Stars", "Label": null } } ],
				  "filters": [{ "field": "Label", "condition": "Equals", "value": "Draft" }],
				  "groupBy": ["Label"], "columns": ["Count()"] }
				""");

			Assert.Equal([["Draft", 1]], Rows(page));

			var types = Table("""
				{ "union": [
				    { "source": "Products", "columns": { "Value": "Price", "Label": "Status" } },
				    { "source": "Reviews",  "columns": { "Value": "Stars", "Label": null } } ],
				  "groupBy": ["Label"], "columns": ["Count()"] }
				""");
			Assert.Equal(typeof(string), types.Columns[0].Type);
		}

		[Fact]
		public void ADecimalWithADouble_IsA400AtTheBranchsColumn()
		{
			var ex = Rejected("""
				{ "union": [
				    { "source": "Products", "columns": { "Value": "Price" } },
				    { "source": "Products", "columns": { "Value": "Score" } } ],
				  "groupBy": ["Value"], "columns": ["Count()"] }
				""");

			Assert.Equal("union[1].columns.Value", ex.Path);
			Assert.Contains("precision", ex.Detail);
		}

		[Fact]
		public void TextWithANumber_IsA400AtTheBranchsColumn()
		{
			var ex = Rejected("""
				{ "union": [
				    { "source": "Products", "columns": { "Value": "Name" } },
				    { "source": "Reviews",  "columns": { "Value": "Stars" } } ],
				  "groupBy": ["Value"], "columns": ["Count()"] }
				""");

			Assert.Equal("union[1].columns.Value", ex.Path);
			Assert.Equal("'Value' is string in union[0] and int here. Every branch fills a column with the same kind of value.", ex.Detail);
		}

		[Theory]
		[InlineData("""[{ "source": "Products", "columns": { "A": "Name" } }, { "source": "Reviews", "columns": { } }]""", "union[1].columns")]
		[InlineData("""[{ "source": "Products", "columns": { "A": "Name" } }, { "source": "Reviews", "columns": { "A": null, "B": "Stars" } }]""", "union[1].columns.B")]
		[InlineData("""[{ "source": "Products", "columns": { "true": "Name" } }]""", "union[0].columns.true")]
		[InlineData("""[{ "source": "Products", "columns": { "A": "Name", "a": "Name" } }]""", "union[0].columns.a")]
		[InlineData("""[{ "source": "Products", "columns": { } }]""", "union[0].columns")]
		[InlineData("""[{ "source": "Products", "columns": { "A": null } }]""", "union[0].columns.A")]
		[InlineData("""[{ "source": "Products", "columns": { "A": "Nope" } }]""", "union[0].columns.A")]
		[InlineData("""[{ "source": "Products", "columns": { "A": "Category" } }]""", "union[0].columns.A")]
		[InlineData("""[{ "source": "Secrets", "columns": { "A": "Name" } }]""", "union[0].source")]
		[InlineData("""[{ "columns": { "A": "Name" } }]""", "union[0].source")]
		[InlineData("""[{ "source": "Products", "columns": { "A": "Name" }, "filters": [{ "field": "Nope", "condition": "Equals", "value": 1 }] }]""", "union[0].filters[0].field")]
		[InlineData("""[]""", "union")]
		public void ABadBranch_IsA400AtItsPart(string union, string path)
			=> Assert.Equal(path, Rejected($$"""{ "union": {{union}}, "groupBy": ["A"], "columns": ["Count()"] }""").Path);

		[Fact]
		public void TheClientWritesAliases_NeverSlots_AndErrorsUseTheAliases()
		{
			var slot = Rejected($$"""{ {{Kinds}}, "groupBy": ["S0"], "columns": ["Count()"] }""");
			Assert.Equal("groupBy[0]", slot.Path);
			Assert.Equal("'S0' isn't a column of the union. Use one of the columns its branches fill.", slot.Detail);

			var condition = Rejected($$"""{ {{Kinds}}, "filters": [{ "field": "Kind", "condition": "GreaterThan", "value": 1 }], "groupBy": ["Kind"], "columns": ["Count()"] }""");
			Assert.Equal("filters[0]", condition.Path[..10]);
			Assert.DoesNotContain("S0", condition.Detail);
			Assert.DoesNotContain("S1", condition.Detail);
		}

		[Fact]
		public void AliasesResolve_InLetAndInsideFunctions_ButNotInStringsOrAfterAPipe()
		{
			var page = Table($$"""
				{ {{Kinds}},
				  "let": { "total": "Count()" },
				  "filters": [{ "field": "If(Kind == \"Kind\", 0, Name|Length)", "condition": "GreaterThanOrEqual", "value": 0 }],
				  "groupBy": ["Kind"], "columns": ["Count() * 100 / :total"] }
				""");

			Assert.Equal([["Categories", 40], ["Products", 60]], Rows(page));
		}

		[Fact]
		public void BaseSearch_AppliesPerBranch_WithEachSourcesSearch()
		{
			var page = Table("""{ "union": [{ "source": "Products", "columns": { "Name": "Name" } }], "search": "ham", "groupBy": ["Name"], "columns": ["Count()"] }""");
			Assert.Equal([["Hammer", 1]], Rows(page));

			var ex = Rejected($$"""{ {{Kinds}}, "search": "ham", "groupBy": ["Kind"], "columns": ["Count()"] }""");
			Assert.Equal("search", ex.Path);
			Assert.Contains("'Categories' in union[1]", ex.Detail);
		}

		[Fact]
		public void APerRowUnion_OverASourceWithNoKey_IsA400AtThatBranch()
		{
			var ex = Rejected($$"""{ {{Kinds}}, "columns": ["Kind"] }""");

			Assert.Equal("union[1].source", ex.Path);
		}

		[Fact]
		public void AHiddenMember_IsRejectedInsideABranch_InColumnsAndFilters()
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>().BuildServiceProvider()
				.GetRequiredService<IQueryShaperFactory>()
				.Create(PropertySelectors.MemberFilter.All.Hide<Product>(p => p.Quantity))
				.WithContext(context);

			var column = Assert.Throws<QueryRequestException>(() => shaper.Table(Bind("""
				{ "union": [{ "source": "Products", "columns": { "Stock": "Quantity" } }], "groupBy": ["Stock"], "columns": ["Count()"] }
				""")));
			var filter = Assert.Throws<QueryRequestException>(() => shaper.Table(Bind("""
				{ "union": [{ "source": "Products", "columns": { "Name": "Name" },
				    "filters": [{ "field": "Quantity", "condition": "GreaterThan", "value": 0 }] }],
				  "groupBy": ["Name"], "columns": ["Count()"] }
				""")));

			Assert.Equal("union[0].columns.Stock", column.Path);
			Assert.Equal("Property 'Quantity' was not found on type 'Product'. Position 0 in 'Quantity'.", column.Detail);
			Assert.Equal("union[0].filters[0].field", filter.Path);
		}

		[Fact]
		public async Task ABranchOfLiteralsOnly_NeedsItsSourcesKey()
		{
			const string Literals = """
				{ "union": [
				    { "source": "Products",   "columns": { "Kind": "\"Products\"" } },
				    { "source": "Categories", "columns": { "Kind": "\"Categories\"" } } ],
				  "groupBy": ["Kind"], "columns": ["Count()"] }
				""";

			var ex = Rejected(Literals);
			Assert.Equal("union[1].columns", ex.Path);

			Assert.Equal([["Categories", 2], ["Products", 3]], Rows(await TableAsync(Literals)));
		}

		[Fact]
		public void SourceAndUnion_AndAUnionWhereTheEndpointPassesItsOwn_AreA400AtUnion()
		{
			Assert.Equal("union", Rejected($$"""{ "source": "Products", {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""").Path);

			using var context = Database.CreateContext();
			var request = Bind($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""");
			Assert.Equal("union", Assert.Throws<QueryRequestException>(() => Shaper().Table(context.Products, request)).Path);
			Assert.Equal("union", Assert.Throws<QueryRequestException>(() => Shaper().Table(request)).Path);
		}

		[Fact]
		public void TheCaps_AreConfigurable_AndInTheDescription()
		{
			Assert.Equal("union", Rejected($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""", Shaper(o => o.MaxUnionBranches = 2)).Path);
			Assert.Equal("union[0].columns", Rejected($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""", Shaper(o => o.MaxUnionColumns = 1)).Path);
			Assert.Throws<InvalidOperationException>(() => Shaper(o => o.MaxUnionColumns = 21));

			var limits = Shaper(o => o.MaxUnionBranches = 3).DescribeFields<Product>().Limits;
			Assert.Equal((20, 3), (limits.MaxUnionColumns, limits.MaxUnionBranches));
		}

		[Fact]
		public void Validate_ChecksAUnion()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper().WithContext(context);

			shaper.Validate(Bind($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }"""));
			Assert.Equal("columns[0]", Assert.Throws<QueryRequestException>(() => shaper.Validate(Bind($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Nope|Count()"] }"""))).Path);
		}
	}
}
