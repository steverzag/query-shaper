using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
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
			.Store((TestDbContext db) => db, new QueryPreset(), s => s
				.AddSource("Products", db => db.Products.Where(p => p.IsActive))
				.AddSource("Categories", db => db.Categories)
				.AddSource("Reviews", db => db.Reviews));
	}

	/// <summary>Unions of named sources (decision 089.2–8, 12): branches appended into typed slots, used by alias.</summary>
	public class UnionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Products (active): 1 Hammer (Active, Tools), 2 Shovel (Draft, Garden), 4 Rake (Active, Garden).
		// Categories: 1 Tools, 2 Garden. Reviews: 6 (stars 5, 4 | 3 | 4, 4, 2), 4 of them with 4 stars or more.

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private const string Kinds = """
			"dataSource": { "union": [
			  { "dataSource": { "source": "Products" },   "columns": { "Kind": "\"Products\"",   "Name": "Name" } },
			  { "dataSource": { "source": "Categories" }, "columns": { "Kind": "\"Categories\"", "Name": "Name" } },
			  { "dataSource": { "source": "Reviews" },    "columns": { "Kind": "\"Reviews\"",    "Name": null } }
			] }
			""";

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private async Task<TablePage> Table(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return await (shaper ?? Shaper()).WithContext(context).TableAsync(Bind(json));
		}

		private Task<QueryRequestException> Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Table(json, shaper));

		private async Task<QueryRequestException> RejectedWithoutTheAddOn(string json)
		{
			using var context = Database.CreateContext();
			return await Assert.ThrowsAsync<QueryRequestException>(async () => await Shaper().WithContext(context).QueryTableAsync(Bind(json)));
		}

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		private const string Amounts = """
			"dataSource": { "union": [
			  { "dataSource": { "source": "Products" }, "columns": { "Kind": "\"P\"", "N": "Quantity", "Name": "Name" } },
			  { "dataSource": { "source": "Reviews" },  "columns": { "Kind": "\"R\"", "N": "Stars",    "Name": null } }
			] }
			""";

		[Theory]
		[InlineData("Sum(Nope)", SelectorErrorCode.UnknownProperty)]
		[InlineData("Nope(N)", SelectorErrorCode.UnknownFunction)]
		[InlineData("Sum(Name)", SelectorErrorCode.TypeMismatch)]
		public async Task AnError_HasTheSelectorsCode(string column, SelectorErrorCode code)
			=> Assert.Equal(code, (await Rejected($$"""{ {{Amounts}}, "groupBy": ["Kind"], "columns": ["{{column}}"] }""")).SelectorCode);

		[Fact]
		public async Task AMessage_NamesARowOfTheUnion()
			=> Assert.Contains("not a row of the union", (await Rejected($$"""{ {{Amounts}}, "groupBy": ["Kind"], "columns": ["Sum(Distinct()|Count())"] }""")).Detail, StringComparison.Ordinal);

		[Theory]
		[InlineData("Sum($.N)", "Sum(N)")]
		[InlineData("Count($.N > 3)", "Count(N > 3)")]
		[InlineData("Where($.N > 3)|Count()", "Count(N > 3)")]
		[InlineData("$root.N|Max()", "Max(N)")]
		[InlineData("$root|Where(N > 3)|N|Sum()", "Where(N > 3)|Sum(N)")]
		[InlineData("Where(N > 3)|N|Sum()", "Where(N > 3)|Sum(N)")]
		[InlineData("OrderByDescending(N)|First()|N", "Max(N)")]
		[InlineData("OrderBy(N)|Last()|N", "Max(N)")]
		[InlineData("Where(N > 9999)|First()|N", "Where(N > 9999)|Max(N)")]
		[InlineData("Select(Name)|Count(Length > 4)", "Count(Name|Length > 4)")]
		[InlineData("Count(Name == \"$.N\")", "Count(Name == \"N\" && Name == \"$.N\")")]
		public async Task OnAGroup_RootAndElementReferences_ReadTheUnionsColumns(string written, string same)
		{
			async Task<object?[][]> Run(string column) => Rows(await Table($$"""{ {{Amounts}}, "groupBy": ["Kind"], "columns": [{{JsonSerializer.Serialize(column)}}], "order": [{ "column": 0 }] }"""));

			Assert.Equal(await Run(same), await Run(written));
		}

		[Fact]
		public async Task OnARow_RootReadsTheUnionsColumns_InEveryPart()
		{
			var page = await Table($$"""{ {{Amounts}}, "let": { "top": "Max($.N)" }, "filters": [{ "field": "$root.N", "condition": "GreaterThan", "value": 99 }], "columns": ["$root.Name", "N + $root.N"], "order": [{ "field": "$root.N", "direction": "Descending" }] }""");

			Assert.Equal([["Rake", 400L], ["Hammer", 200L]], Rows(page).Select(r => new[] { r[0], Convert.ToInt64(r[1], System.Globalization.CultureInfo.InvariantCulture) }));
		}

		[Theory]
		[InlineData("Sum($.Nope)", "'Nope' isn't a column of the union.")]
		[InlineData("Sum($.L0)", "'L0' isn't a column of the union.")]
		public async Task ANameAfterAReference_ThatIsNoColumn_IsRefused(string column, string message)
			=> Assert.StartsWith(message, (await Rejected($$"""{ {{Amounts}}, "groupBy": ["Kind"], "columns": ["{{column}}"] }""")).Detail, StringComparison.Ordinal);

		[Fact]
		public async Task AUnion_CountedByKind_GivesOneRowPerBranch()
		{
			var page = await Table($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""");

			Assert.Equal([["Categories", 2], ["Products", 3], ["Reviews", 6]], Rows(page));
			Assert.Equal(["Kind", "Count()"], page.Columns.Select(c => c.Selector));
		}

		[Fact]
		public async Task APerRowUnion_IsOrderedByBranch_ThenEachSourcesKey()
		{
			var page = await Table("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" },   "columns": { "Name": "Name" } },
				    { "dataSource": { "source": "Categories" }, "columns": { "Name": "Name" } } ] },
				  "columns": ["Name"] }
				""");

			Assert.Equal([["Hammer"], ["Shovel"], ["Rake"], ["Tools"], ["Garden"]], Rows(page));
			Assert.Equal(5, page.TotalCount);
		}

		[Fact]
		public async Task AnOrderByField_UsesTheUnionsColumns()
		{
			var page = await Table($$"""{ {{Kinds}}, "filters": [{ "field": "Name", "condition": "IsNotEmpty" }], "columns": ["Kind"], "order": [{ "field": "Name", "direction": "Descending" }] }""");

			Assert.Equal([["Categories"], ["Products"], ["Products"], ["Products"], ["Categories"]], Rows(page));
		}

		[Theory]
		[InlineData("Quantity|Previous()", "Previous")]
		[InlineData("Quantity|Format(\"0000\")", "Format")]
		public async Task ABranch_RefusesInMemoryFunctions_AndPointsToTheUnionsColumns(string column, string function)
		{
			var json = $$"""{ "dataSource": { "union": [ { "dataSource": { "source": "Products" }, "columns": { "N": {{JsonSerializer.Serialize(column)}} } } ] }, "columns": ["N"] }""";

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Table(json));

			Assert.Equal("dataSource.union[0].columns.N", ex.Path);
			Assert.Equal($"'{function}' is computed after the rows are read, and a branch's rows are read in the database. Use it in the union's columns, which are computed after the branches are stacked and ordered.", ex.Detail);
		}

		[Fact]
		public async Task TheUnionsColumns_RunTheInMemoryFunctions()
		{
			var page = await Table("""{ "dataSource": { "union": [ { "dataSource": { "source": "Products" }, "columns": { "N": "Quantity" } } ] }, "columns": ["N", "N|Previous()"], "order": [{ "column": 0 }] }""");

			Assert.Equal([[0L, null], [100L, 0L], [200L, 100L]], Rows(page));
		}

		[Fact]
		public async Task TheRequestsOrder_ComesFirst_AndPagesAreStable()
		{
			var page = await Table($$"""{ {{Kinds}}, "filters": [{ "field": "Name", "condition": "IsNotEmpty" }], "columns": ["Name", "Kind"], "order": [{ "column": 0 }], "page": { "index": 2, "size": 2 } }""");

			Assert.Equal([["Rake", "Products"], ["Shovel", "Products"]], Rows(page));
		}

		[Fact]
		public async Task FiltersAndAliases_WorkAcrossTheUnion_AndPerBranch()
		{
			var page = await Table("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" }, "columns": { "Kind": "\"Products\"", "Score": "Quantity" } },
				    { "dataSource": { "source": "Reviews" },  "columns": { "Kind": "\"Reviews\"",  "Score": "Stars" },
				      "filters": [{ "field": "Stars", "condition": "GreaterThanOrEqual", "value": 4 }] } ] },
				  "filters": [{ "field": "Score", "condition": "GreaterThan", "value": 0 }],
				  "groupBy": ["Kind"], "columns": ["Count()", "Score|Max()", "Sum(Score)"] }
				""");

			Assert.Equal([["Products", 2, 200L, 300L], ["Reviews", 4, 5L, 17L]], Rows(page));
			Assert.Equal(typeof(long?), page.Columns[2].Type);
		}

		[Fact]
		public async Task AnIntegerWithADecimal_WidensToDecimal_AndEnumsGoByName()
		{
			var page = await Table("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" }, "columns": { "Value": "Price", "Label": "Status" } },
				    { "dataSource": { "source": "Reviews" },  "columns": { "Value": "Stars", "Label": null } } ] },
				  "filters": [{ "field": "Label", "condition": "Equals", "value": "Draft" }],
				  "groupBy": ["Label"], "columns": ["Count()"] }
				""");

			Assert.Equal([["Draft", 1]], Rows(page));

			var types = await Table("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" }, "columns": { "Value": "Price", "Label": "Status" } },
				    { "dataSource": { "source": "Reviews" },  "columns": { "Value": "Stars", "Label": null } } ] },
				  "groupBy": ["Label"], "columns": ["Count()"] }
				""");
			Assert.Equal(typeof(string), types.Columns[0].Type);
		}

		[Fact]
		public async Task ADecimalWithADouble_IsA400AtTheBranchsColumn()
		{
			var ex = await Rejected("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" }, "columns": { "Value": "Price" } },
				    { "dataSource": { "source": "Products" }, "columns": { "Value": "Score" } } ] },
				  "groupBy": ["Value"], "columns": ["Count()"] }
				""");

			Assert.Equal("dataSource.union[1].columns.Value", ex.Path);
			Assert.Contains("precision", ex.Detail);
		}

		[Fact]
		public async Task TextWithANumber_IsA400AtTheBranchsColumn()
		{
			var ex = await Rejected("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" }, "columns": { "Value": "Name" } },
				    { "dataSource": { "source": "Reviews" },  "columns": { "Value": "Stars" } } ] },
				  "groupBy": ["Value"], "columns": ["Count()"] }
				""");

			Assert.Equal("dataSource.union[1].columns.Value", ex.Path);
			Assert.Equal("'Value' is string in union[0] and int here. Every branch fills a column with the same kind of value.", ex.Detail);
		}

		[Theory]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "A": "Name" } }, { "dataSource": { "source": "Reviews" }, "columns": { } }]""", "dataSource.union[1].columns")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "A": "Name" } }, { "dataSource": { "source": "Reviews" }, "columns": { "A": null, "B": "Stars" } }]""", "dataSource.union[1].columns.B")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "true": "Name" } }]""", "dataSource.union[0].columns.true")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "A": "Name", "a": "Name" } }]""", "dataSource.union[0].columns.a")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { } }]""", "dataSource.union[0].columns")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "A": null } }]""", "dataSource.union[0].columns.A")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "A": "Nope" } }]""", "dataSource.union[0].columns.A")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "A": "Category" } }]""", "dataSource.union[0].columns.A")]
		[InlineData("""[{ "dataSource": { "source": "Secrets" }, "columns": { "A": "Name" } }]""", "dataSource.union[0].dataSource.source")]
		[InlineData("""[{ "columns": { "A": "Name" } }]""", "dataSource.union[0].dataSource")]
		[InlineData("""[{ "dataSource": { "union": [] }, "columns": { "A": "Name" } }]""", "dataSource.union[0].dataSource.union")]
		[InlineData("""[{ "dataSource": { "source": "Products" }, "columns": { "A": "Name" }, "filters": [{ "field": "Nope", "condition": "Equals", "value": 1 }] }]""", "dataSource.union[0].filters[0].field")]
		[InlineData("""[]""", "dataSource.union")]
		public async Task ABadBranch_IsA400AtItsPart(string union, string path)
			=> Assert.Equal(path, (await Rejected($$"""{ "dataSource": { "union": {{union}} }, "groupBy": ["A"], "columns": ["Count()"] }""")).Path);

		[Theory]
		[InlineData("""
			"groupBy": ["A"]
			""", "dataSource.union[0].groupBy", "A branch's rows are appended one by one, so it has no groupBy. Group the union in the request's own 'groupBy'.")]
		[InlineData("""
			"having": [{ "field": "1 > 2", "condition": "Equals", "value": true }]
			""", "dataSource.union[0].having", "A branch's rows are appended one by one, so it has no having. Filter its rows in the branch's 'filters', or the union's groups in the request's own 'having'.")]
		[InlineData("""
			"order": [{ "column": 0 }]
			""", "dataSource.union[0].order", "A branch's rows are appended one by one, so it has no order. Order the union's rows in the request's own 'order'.")]
		[InlineData("""
			"Page": { "size": 2 }
			""", "dataSource.union[0].page", "A branch's rows are appended one by one, so it has no page. Page the union's rows with the request's own 'page'.")]
		[InlineData("""
			"search": "pen"
			""", "dataSource.union[0].search", "A branch has no search: the request's own 'search' searches every branch.")]
		[InlineData("""
			"let": { "X": "Name" }
			""", "dataSource.union[0].let", "A branch has no let. Write the value in its columns, or name values on the union's rows in the request's own 'let'.")]
		[InlineData("""
			"filter": [{ "field": "Name", "condition": "Equals", "value": "x" }]
			""", "dataSource.union[0].filter", "A branch has no 'filter'. Its fields are 'dataSource', 'columns' and 'filters'.")]
		public async Task ABranchField_ThatABranchDoesntHave_IsA400WithAdvice(string field, string path, string detail)
		{
			var ex = await Rejected($$"""{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "A": "Name" }, {{field}} }] }, "columns": ["A"] }""");

			Assert.Equal(path, ex.Path);
			Assert.Equal(detail, ex.Detail);
		}

		[Fact]
		public async Task ValidateAsync_RejectsABranchsUnknownField()
		{
			using var context = Database.CreateContext();
			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().WithContext(context).ValidateAsync(Bind(
				"""{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "A": "Name" }, "having": [] }] }, "columns": ["A"] }""")));

			Assert.Equal("dataSource.union[0].having", ex.Path);
		}

		[Fact]
		public async Task ABranchsUnknownField_IsReportedBeforeItsColumns()
		{
			var ex = await Rejected("""{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "colums": { "A": "Name" } }] }, "columns": ["A"] }""");

			Assert.Equal("dataSource.union[0].colums", ex.Path);
		}

		[Fact]
		public async Task ABranchWithAnEmptyDataSource_IsToldItNeedsASource()
		{
			var ex = await Rejected("""{ "dataSource": { "union": [{ "dataSource": { }, "columns": { "A": "Name" } }] }, "groupBy": ["A"], "columns": ["Count()"] }""");

			Assert.Equal("dataSource.union[0].dataSource.source", ex.Path);
			Assert.Equal("A branch's data source needs a 'source'.", ex.Detail);
		}

		[Fact]
		public async Task TheClientWritesAliases_NeverSlots_AndErrorsUseTheAliases()
		{
			var slot = await Rejected($$"""{ {{Kinds}}, "groupBy": ["S0"], "columns": ["Count()"] }""");
			Assert.Equal("groupBy[0]", slot.Path);
			Assert.Equal("'S0' isn't a column of the union. Use one of the columns its branches fill.", slot.Detail);

			var condition = await Rejected($$"""{ {{Kinds}}, "filters": [{ "field": "Kind", "condition": "GreaterThan", "value": 1 }], "groupBy": ["Kind"], "columns": ["Count()"] }""");
			Assert.Equal("filters[0]", condition.Path[..10]);
			Assert.DoesNotContain("S0", condition.Detail);
			Assert.DoesNotContain("S1", condition.Detail);
		}

		[Fact]
		public async Task AliasesResolve_InLetAndInsideFunctions_ButNotInStringsOrAfterAPipe()
		{
			var page = await Table($$"""
				{ {{Kinds}},
				  "let": { "total": "Count()" },
				  "filters": [{ "field": "If(Kind == \"Kind\", 0, Name|Length)", "condition": "GreaterThanOrEqual", "value": 0 }],
				  "groupBy": ["Kind"], "columns": ["Count() * 100 / :total"] }
				""");

			Assert.Equal([["Categories", 40], ["Products", 60]], Rows(page));
		}

		[Fact]
		public async Task BaseSearch_AppliesPerBranch_WithEachSourcesSearch()
		{
			var page = await Table("""{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } }] }, "search": "ham", "groupBy": ["Name"], "columns": ["Count()"] }""");
			Assert.Equal([["Hammer", 1]], Rows(page));

			var ex = await Rejected($$"""{ {{Kinds}}, "search": "ham", "groupBy": ["Kind"], "columns": ["Count()"] }""");
			Assert.Equal("search", ex.Path);
			Assert.Contains("'Categories' in union[1]", ex.Detail);
		}

		[Fact]
		public async Task APerRowUnion_OverASourceWithNoKey_IsA400AtThatBranch()
		{
			var ex = await RejectedWithoutTheAddOn($$"""{ {{Kinds}}, "columns": ["Kind"] }""");

			Assert.Equal("dataSource.union[1].dataSource.source", ex.Path);
		}

		[Fact]
		public async Task AHiddenMember_IsRejectedInsideABranch_InColumnsAndFilters()
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>().BuildServiceProvider()
				.GetRequiredService<IQueryShaperFactory>()
				.Create(PropertySelectors.SelectorPolicy.All.Hide<Product>(p => p.Quantity))
				.WithContext(context);

			var column = await Assert.ThrowsAsync<QueryRequestException>(async () => await shaper.TableAsync(Bind("""
				{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "Stock": "Quantity" } }] }, "groupBy": ["Stock"], "columns": ["Count()"] }
				""")));
			var filter = await Assert.ThrowsAsync<QueryRequestException>(async () => await shaper.TableAsync(Bind("""
				{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "Name": "Name" },
				    "filters": [{ "field": "Quantity", "condition": "GreaterThan", "value": 0 }] }] },
				  "groupBy": ["Name"], "columns": ["Count()"] }
				""")));

			Assert.Equal("dataSource.union[0].columns.Stock", column.Path);
			Assert.Equal("Property 'Quantity' was not found on type 'Product'. Position 0 in 'Quantity'.", column.Detail);
			Assert.Equal("dataSource.union[0].filters[0].field", filter.Path);
		}

		[Fact]
		public async Task ABranchOfLiteralsOnly_NeedsItsSourcesKey()
		{
			const string Literals = """
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" },   "columns": { "Kind": "\"Products\"" } },
				    { "dataSource": { "source": "Categories" }, "columns": { "Kind": "\"Categories\"" } } ] },
				  "groupBy": ["Kind"], "columns": ["Count()"] }
				""";

			var ex = await RejectedWithoutTheAddOn(Literals);
			Assert.Equal("dataSource.union[1].columns", ex.Path);

			Assert.Equal([["Categories", 2], ["Products", 3]], Rows(await Table(Literals)));
		}

		[Fact]
		public async Task SourceAndUnion_AndAUnionWhereTheEndpointPassesItsOwn_AreA400AtTheDataSource()
		{
			Assert.Equal("dataSource.union", (await Rejected("""
				{ "dataSource": { "source": "Products", "union": [{ "dataSource": { "source": "Products" }, "columns": { "Kind": "Name" } }] },
				  "groupBy": ["Kind"], "columns": ["Count()"] }
				""")).Path);

			using var context = Database.CreateContext();
			var request = Bind($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""");
			Assert.Equal("dataSource", Assert.Throws<QueryRequestException>(() => Shaper().Table(context.Products, request)).Path);
			Assert.Equal("dataSource", (await Assert.ThrowsAsync<QueryRequestException>(async () => await Shaper().TableAsync(request))).Path);
		}

		[Fact]
		public async Task TheCaps_AreConfigurable_AndInTheDescription()
		{
			Assert.Equal("dataSource.union", (await Rejected($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""", Shaper(o => o.MaxUnionBranches = 2))).Path);
			Assert.Equal("dataSource.union[0].columns", (await Rejected($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }""", Shaper(o => o.MaxUnionColumns = 1))).Path);
			Assert.Throws<InvalidOperationException>(() => Shaper(o => o.MaxUnionColumns = 21));

			var limits = Shaper(o => o.MaxUnionBranches = 3).DescribeFields<Product>().Limits;
			Assert.Equal((20, 3), (limits.MaxUnionColumns, limits.MaxUnionBranches));
		}

		[Fact]
		public async Task Validate_ChecksAUnion()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper().WithContext(context);

			await shaper.ValidateAsync(Bind($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Count()"] }"""));
			Assert.Equal("columns[0]", (await Assert.ThrowsAsync<QueryRequestException>(async () => await shaper.ValidateAsync(Bind($$"""{ {{Kinds}}, "groupBy": ["Kind"], "columns": ["Nope|Count()"] }""")))).Path);
		}
	}
}
