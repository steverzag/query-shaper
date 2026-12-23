using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class TablesConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureSearch<Product>([nameof(Product.Name)]);
	}

	public sealed class TablesWithoutDefaultOrderConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureSearch<Product>([nameof(Product.Name)]);
	}

	/// <summary>
	/// <see cref="IQueryShaper.QueryTable{T}"/> (decision 083.6–7): one request for custom reports, a row per source row
	/// without <c>groupBy</c> and a row per group with it, always as columns + rows, with <c>let</c> in both modes.
	/// </summary>
	public class TableRequestTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// | Id | Name   | Category | IsActive | Quantity |    all rows: Sum(Quantity) 350; active rows: 300
		// | 1  | Hammer | Tools    | true     | 100      |
		// | 2  | Shovel | Garden   | true     | 0        |
		// | 3  | Wrench | Tools    | false    | 50       |
		// | 4  | Rake   | Garden   | true     | 200      |

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private const string Active = """{ "field": "IsActive", "condition": "Equals", "value": true }""";

		private static ServiceProvider Provider<TConfiguration>(Action<QueryShaperOptions>? configure = null)
			where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(configure).BuildServiceProvider();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> Provider<TablesConfiguration>(configure).GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private TablePage Page(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return (shaper ?? Shaper()).Table(context.Products, Bind(json));
		}

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		private QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.Throws<QueryRequestException>(() => Page(json, shaper));

		[Fact]
		public void WithoutGroupBy_EachRowIsATableRow_InTheDefaultOrder()
		{
			var page = Page("""{ "columns": ["Name", "Quantity", "Category.Name"] }""");

			Assert.Equal([["Hammer", 100, "Tools"], ["Shovel", 0, "Garden"], ["Wrench", 50, "Tools"], ["Rake", 200, "Garden"]], Rows(page));
			Assert.Equal(
				[
					new TableColumn("Name", TableColumnKind.Value, typeof(string)),
					new TableColumn("Quantity", TableColumnKind.Value, typeof(int)),
					new TableColumn("Category.Name", TableColumnKind.Value, typeof(string)),
				],
				page.Columns);
			Assert.Equal((1, 10, 4, 1), (page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages));
		}

		[Fact]
		public void WithoutGroupBy_AColumnUsesAVariable_OverTheFilteredRowsOrAll()
		{
			var page = Page($$"""
				{ "let": { "total": "Sum(Quantity)", "grand": { "selector": "Sum(Quantity)", "over": "all" } },
				  "filters": [{{Active}}],
				  "columns": ["Name", "Quantity * 100 / :total", "Quantity * 100 / :grand"] }
				""");

			Assert.Equal([["Hammer", 33, 28], ["Shovel", 0, 0], ["Rake", 66, 57]], Rows(page));
		}

		[Fact]
		public void WithoutGroupBy_AnOrderByField_NeedntBeAColumn()
		{
			var page = Page("""{ "columns": ["Name"], "order": [{ "field": "Quantity", "direction": "Descending" }] }""");

			Assert.Equal([["Rake"], ["Hammer"], ["Wrench"], ["Shovel"]], Rows(page));
			Assert.Single(page.Columns);
		}

		[Fact]
		public void WithGroupBy_AnOrderByField_IsAValueReadOnTheGroup_OrAKey()
		{
			Assert.Equal([["Tools"], ["Garden"]],
				Rows(Page("""{ "groupBy": ["Category.Name"], "order": [{ "field": "Sum(Quantity)" }] }""")));
			Assert.Equal([["Tools", 2], ["Garden", 2]],
				Rows(Page("""{ "groupBy": ["Category.Name"], "columns": ["Count()"], "order": [{ "field": "Category.Name", "direction": "Descending" }] }""")));
		}

		[Fact]
		public void AnOrderByField_CanBeBuiltInCode()
		{
			var request = new TableRequest { Columns = ["Name"], Order = [new TableOrder("Quantity", OrderDirection.Descending), new TableOrder(0)] };
			using var context = Database.CreateContext();

			Assert.Equal([["Rake"], ["Hammer"], ["Wrench"], ["Shovel"]], Rows(Shaper().Table(context.Products, request)));
		}

		[Fact]
		public void WithoutGroupBy_TheOrderIsByColumn_AndTheDefaultOrderBreaksTies()
		{
			var page = Page("""{ "columns": ["Category.Name", "Name"], "order": [{ "column": 0, "direction": "Descending" }] }""");

			Assert.Equal([["Tools", "Hammer"], ["Tools", "Wrench"], ["Garden", "Shovel"], ["Garden", "Rake"]], Rows(page));
		}

		[Fact]
		public void WithoutGroupBy_AComputedColumnCanBeOrdered_AndPaged()
		{
			var page = Page("""
				{ "let": { "total": "Sum(Quantity)" }, "columns": ["Name", "Quantity * 100 / :total"],
				  "order": [{ "column": 1, "direction": "Descending" }], "page": { "index": 2, "size": 2 } }
				""");

			Assert.Equal([["Wrench", 14], ["Shovel", 0]], Rows(page));
			Assert.Equal((2, 2, 4, 2), (page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages));
		}

		[Fact]
		public void APage_SaysWhetherThereArePagesAroundIt()
		{
			var first = Page("""{ "columns": ["Name"], "page": { "index": 1, "size": 2 } }""");
			var last = Page("""{ "columns": ["Name"], "page": { "index": 2, "size": 2 } }""");

			Assert.Equal((false, true), (first.HasPreviousPage, first.HasNextPage));
			Assert.Equal((true, false), (last.HasPreviousPage, last.HasNextPage));
		}

		[Fact]
		public void WithoutGroupBy_SearchAndFiltersApply()
		{
			Assert.Equal([["Rake"]], Rows(Page("""{ "search": "ra", "columns": ["Name"] }""")));
			Assert.Equal([["Hammer"], ["Shovel"], ["Rake"]], Rows(Page($$"""{ "filters": [{{Active}}], "columns": ["Name"] }""")));
		}

		[Fact]
		public void WithGroupBy_TheKeysComeFirst_AndColumnsAreReadOnTheGroup()
		{
			var page = Page("""
				{ "let": { "total": "Sum(Quantity)" }, "groupBy": ["Category.Name"],
				  "columns": ["Count()", "Sum(Quantity) * 100 / :total"], "order": [{ "column": 2, "direction": "Descending" }] }
				""");

			Assert.Equal([["Garden", 2, 57], ["Tools", 2, 42]], Rows(page));
			Assert.Equal(
				[
					new TableColumn("Category.Name", TableColumnKind.Key, typeof(string)),
					new TableColumn("Count()", TableColumnKind.Aggregate, typeof(int)),
					new TableColumn("Sum(Quantity) * 100 / :total", TableColumnKind.Aggregate, typeof(int?)),
				],
				page.Columns);
		}

		[Fact]
		public void WithGroupBy_HavingCanUseAVariableOverTheFilteredRows()
		{
			var page = Page("""
				{ "let": { "half": "Sum(Quantity) / 2" }, "groupBy": ["Category.Name"],
				  "having": [{ "field": "Sum(Quantity) > :half", "condition": "Equals", "value": true }] }
				""");

			Assert.Equal([["Garden"]], Rows(page));
			Assert.Equal(1, page.TotalCount);
		}

		[Fact]
		public void WithGroupBy_GroupsAsTheGroupedRequestDid()
		{
			var page = Page($$"""
				{ "filters": [{{Active}}], "groupBy": ["Category.Name"], "columns": ["Quantity|Sum()"],
				  "order": [{ "column": 1, "direction": "Descending" }], "page": { "size": 1 } }
				""");

			Assert.Equal([["Garden", 200]], Rows(page));
			Assert.Equal((1, 2, 2), (page.PageSize, page.TotalCount, page.TotalPages));
		}

		[Fact]
		public void TheResult_SerializesAsColumnsAndRows()
		{
			var json = JsonSerializer.Serialize(Page("""{ "columns": ["Name", "NullableQuantity"], "page": { "size": 1 } }"""), Web);

			Assert.Equal(
				"""{"columns":[{"selector":"Name","kind":"Value","typeName":"string"},{"selector":"NullableQuantity","kind":"Value","typeName":"int?"}],"rows":[["Hammer",100]],"pageIndex":1,"pageSize":1,"totalCount":4,"hasExactCount":true,"totalPages":4,"hasPreviousPage":false,"hasNextPage":true}""",
				json);
		}

		[Theory]
		[InlineData("""{ }""", "columns", "A table without 'groupBy' needs between 1 and 20 columns, not 0.")]
		[InlineData("""{ "columns": [null] }""", "columns[0]", "A column can't be null.")]
		[InlineData("""{ "columns": ["Nme"] }""", "columns[0]", "Property 'Nme' was not found on type 'Product'. Position 0 in 'Nme'.")]
		[InlineData("""{ "columns": ["Sum(Quantity)"] }""", "columns[0]", "'Sum(Quantity)' is read over all the rows, and a table without 'groupBy' has one value per row. Name it in 'let' and use it as ':name', or group the rows.")]
		[InlineData("""{ "columns": ["Tags"] }""", "columns[0]", "'Tags' can't be a column: it's a collection of string values. A column is one value per row: aggregate it, for example 'Tags|Count()'.")]
		[InlineData("""{ "columns": ["Category"] }""", "columns[0]", "'Category' can't be a column: it's an object (Category). Pick one of its members.")]
		[InlineData("""{ "columns": ["Name"], "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 1 }] }""", "having", "'having' filters groups, and this table has no 'groupBy'. Filter the rows in 'filters'.")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "column": 1 }] }""", "order[0].column", "The column must be one of the columns, from 0 to 0, not 1.")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "column": 0 }, { "column": 0 }] }""", "order[1].column", "Column 0 is already ordered by order[0].")]
		[InlineData("""{ "columns": ["Name"], "order": [null] }""", "order[0]", "An order can't be null.")]
		[InlineData("""{ "columns": ["Name"], "page": { "size": 101 } }""", "page.size", "The page size can't be more than 100, not 101.")]
		[InlineData("""{ "let": { "total": "Sum(Quantity)" }, "columns": ["Name"], "filters": [{ "field": "Quantity < :total", "condition": "Equals", "value": true }] }""",
			"filters[0].field", "':total' is computed over the filtered rows, so a filter can't use it. Give it \"over\": \"all\" to compute it over every row.")]
		[InlineData("""{ "let": { "total": "Sum(Nme)" }, "columns": ["Name"] }""", "let.total", "Property 'Nme' was not found on type 'Product'. Position 4 in 'Sum(Nme)'.")]
		[InlineData("""{ "groupBy": ["Name"], "columns": [null] }""", "columns[0]", "A column can't be null.")]
		[InlineData("""{ "groupBy": ["Name"], "columns": ["Quantity"] }""", "columns[0]", "'Quantity' gives one value per row (IEnumerable<int>), not one per group. Aggregate it, for example 'Quantity|Sum()'.")]
		[InlineData("""{ "groupBy": ["Name"], "columns": ["Key.GroupKey0"] }""", "columns[0]", "'Key.GroupKey0' reads the group's key. With 'groupBy', columns are read on the group's rows, and the keys are already columns.")]
		[InlineData("""{ "groupBy": ["Name"], "order": [{ "column": 1 }] }""", "order[0].column", "The column must be one of the keys or columns, from 0 to 0, not 1.")]
		[InlineData("""{ "groupBy": ["Tags"] }""", "groupBy[0]", "'Tags' can't be a key: it's a collection of string values. Group by one value per row.")]
		[InlineData("""{ "groupBy": ["Id", "Name", "Rating", "Stock", "Quantity", "Views"] }""", "groupBy", "A table can group by at most 5 keys, not 6.")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "direction": "Descending" }] }""", "order[0]", "An order needs a 'column' (its index) or a 'field' (a selector).")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "column": 0, "field": "Name" }] }""", "order[0]", "An order takes a 'column' or a 'field', not both.")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "field": " " }] }""", "order[0].field", "The field can't be empty.")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "field": "Nme" }] }""", "order[0].field", "Property 'Nme' was not found on type 'Product'. Position 0 in 'Nme'.")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "field": "Tags" }] }""", "order[0].field", "'Tags' can't be ordered: it's a collection of string values. Order by one value per row, such as 'Tags|Count()'.")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "field": "Quantity|Previous()" }] }""", "order[0].field", "'Quantity|Previous()' is computed after the rows are read, so it can't be ordered. Order by a value it's computed from.")]
		[InlineData("""{ "groupBy": ["Name"], "order": [{ "field": "Quantity" }] }""", "order[0].field", "'Quantity' gives one value per row (IEnumerable<int>), not one per group. Aggregate it, for example 'Quantity|Sum()'.")]
		[InlineData("""{ "groupBy": ["Name"], "order": [{ "field": "Key.GroupKey0" }] }""", "order[0].field", "'Key.GroupKey0' reads the group's key. Order by the key as 'groupBy' writes it, or by a value read on the group's rows, such as 'Count()'.")]
		[InlineData("""{ "groupBy": ["Name"], "order": [{ "column": 0 }, { "field": "Name" }] }""", "order[1].field", "Column 0 is already ordered by order[0].")]
		public void AnInvalidRequest_IsReportedAtItsPath(string json, string path, string detail)
		{
			var ex = Rejected(json);

			Assert.Equal(path, ex.Path);
			Assert.Equal(detail, ex.Detail);
		}

		[Fact]
		public void MaxColumns_CapsTheColumnsInBothModes()
		{
			var shaper = Shaper(o => o.MaxColumns = 1);

			Assert.Equal(("columns", "A table without 'groupBy' needs between 1 and 1 columns, not 2."),
				Detail(Rejected("""{ "columns": ["Name", "Id"] }""", shaper)));
			Assert.Equal(("columns", "A table can have at most 1 columns, not 2."),
				Detail(Rejected("""{ "groupBy": ["Name"], "columns": ["Count()", "Count()"] }""", shaper)));

			static (string, string) Detail(QueryRequestException ex) => (ex.Path, ex.Detail);
		}

		[Fact]
		public void TheMemberFilter_AppliesToColumnsKeysVariablesAndHaving()
		{
			var vendor = Provider<TablesConfiguration>().GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Hide<Product>(p => p.Quantity));

			AssertHidden("columns[0]", Rejected("""{ "columns": ["Quantity"] }""", vendor));
			AssertHidden("columns[1]", Rejected("""{ "columns": ["Name", "Quantity * 2"] }""", vendor));
			AssertHidden("let.total", Rejected("""{ "let": { "total": "Sum(Quantity)" }, "columns": ["Name"] }""", vendor));
			AssertHidden("groupBy[0]", Rejected("""{ "groupBy": ["Quantity"] }""", vendor));
			AssertHidden("columns[0]", Rejected("""{ "groupBy": ["Name"], "columns": ["Quantity|Sum()"] }""", vendor));
			AssertHidden("having[0].field",
				Rejected("""{ "groupBy": ["Name"], "having": [{ "field": "Quantity|Max()", "condition": "GreaterThan", "value": 0 }] }""", vendor));
			Assert.Equal([["Hammer"], ["Shovel"], ["Wrench"], ["Rake"]], Rows(Page("""{ "columns": ["Name"] }""", vendor)));

			static void AssertHidden(string path, QueryRequestException ex)
			{
				Assert.Equal(path, ex.Path);
				Assert.StartsWith("Property 'Quantity' was not found on type 'Product'.", ex.Detail);
			}
		}

		[Fact]
		public void AnUnsortableColumn_IsReported()
		{
			var shaper = Shaper(o => o.QueryPreset = new() { UnsortableTypes = new HashSet<Type> { typeof(decimal) } });

			var ex = Rejected("""{ "columns": ["Name", "Price"], "order": [{ "column": 1 }] }""", shaper);

			Assert.Equal("order[0].column", ex.Path);
			Assert.Equal("'Price' can't be ordered: the database can't sort decimal values.", ex.Detail);
		}

		[Fact]
		public async Task WithoutGroupBy_NothingToOrderBy_IsAServerError_UnlessTheEfAddOnFindsTheKey()
		{
			var shaper = Provider<TablesWithoutDefaultOrderConfiguration>().GetRequiredService<IQueryShaper>();
			using var context = Database.CreateContext();
			var request = Bind("""{ "columns": ["Name"] }""");

			var ex = Assert.Throws<InvalidOperationException>(() => shaper.Table(context.Products, request));
			Assert.StartsWith("Product can't be paged in a stable order", ex.Message);

			Assert.Equal([["Hammer"], ["Shovel"], ["Wrench"], ["Rake"]], (await shaper.TableAsync(context.Products, request)).Rows);
			Assert.Equal([["Rake"], ["Wrench"]],
				shaper.Table(context.Products.OrderByDescending(p => p.Id), request with { Page = new PageRequest(1, 2) }).Rows);
		}

		[Fact]
		public async Task WithoutGroupBy_ColumnsThatDontReadTheRows_ReadOnlyTheKey_AndEachRowHasItsOwnArray()
		{
			using var context = Database.CreateContext();
			var request = Bind("""{ "columns": ["2.7m", "7|ToText()", "2.7m|Round(0)"], "page": { "size": 3 } }""");

			var page = await Shaper().TableAsync(context.Products, request);
			var sql = Shaper().QueryTable(context.Products, request).Rows.ToQueryString();

			Assert.Equal([[2.7m, "7", 3m], [2.7m, "7", 3m], [2.7m, "7", 3m]], Rows(page));
			Assert.Equal(4, page.TotalCount);
			Assert.NotSame(page.Rows[0], page.Rows[1]);
			Assert.Equal(Rows(page), Rows(Shaper().Table(SeedData.Products().AsQueryable(), request)));
			Assert.Contains("\"Id\"", sql);
			Assert.DoesNotContain("\"Name\"", sql);
		}

		[Fact]
		public void WithoutGroupBy_ColumnsThatDontReadTheRows_WithNoKeyToRead_AreReportedAtColumns()
		{
			var shaper = Provider<TablesWithoutDefaultOrderConfiguration>().GetRequiredService<IQueryShaper>();
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => shaper.Table(context.Products.OrderByDescending(p => p.Id), Bind("""{ "columns": ["1"] }""")));

			Assert.Equal("columns", ex.Path);
			Assert.Equal("No column reads the rows, and Product has no key or default order, so the database can't read one value per row. Add a column that reads the rows.", ex.Detail);
		}

		[Fact]
		public async Task TheEfAddOn_ReadsThePageAsynchronously_InBothModes()
		{
			using var context = Database.CreateContext();

			var rows = await Shaper().TableAsync(context.Products, Bind("""{ "columns": ["Name"], "page": { "size": 3 } }"""));
			var groups = await Shaper().TableAsync(context.Products, Bind("""{ "groupBy": ["Category.Name"], "columns": ["Count()"], "page": { "size": 1 } }"""));

			Assert.Equal([["Hammer"], ["Shovel"], ["Wrench"]], Rows(rows));
			Assert.Equal((4, 2), (rows.TotalCount, rows.TotalPages));
			Assert.Equal([["Garden", 2]], Rows(groups));
			Assert.Equal(2, groups.TotalPages);
		}

		[Fact]
		public void QueryTable_ReturnsTheOrderedRows_WithoutAPage()
		{
			using var context = Database.CreateContext();
			var table = Shaper().QueryTable(context.Products, new TableRequest
			{
				Columns = ["Name", "Quantity"],
				Order = [new TableOrder(1, OrderDirection.Descending)],
			});

			Assert.Equal([["Rake", 200], ["Hammer", 100], ["Wrench", 50], ["Shovel", 0]], table.Rows.ToArray());
		}

		[Fact]
		public void ThePlainExtensions_ReadTheSameRowsInMemory()
		{
			var request = Bind("""{ "let": { "total": "Sum(Quantity)" }, "columns": ["Name", "Quantity * 100 / :total"], "order": [{ "column": 1, "direction": "Descending" }] }""");

			var page = Shaper().Table(SeedData.Products().AsQueryable(), request);

			Assert.Equal([["Rake", 57], ["Hammer", 28], ["Wrench", 14], ["Shovel", 0]], Rows(page));
		}

		[Fact]
		public void AShaperThatDoesntImplementIt_ThrowsNotSupported()
		{
			IQueryShaper shaper = new MinimalShaper();

			Assert.Throws<NotSupportedException>(() => shaper.QueryTable(Array.Empty<Product>().AsQueryable(), new TableRequest()));
		}

		private sealed class MinimalShaper : IQueryShaper
		{
			public IQueryable<T> Search<T>(IQueryable<T> source, string? search) => source;
			public IQueryable<T> Filter<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters) => source;
			public IQueryable<T> Order<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order) => source;
			public IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source) => throw new NotImplementedException();
			public IQueryable<T> Query<T>(IQueryable<T> source, QueryRequest request) => source;
			public IQueryable<TOut> Query<TIn, TOut>(IQueryable<TIn> source, QueryRequest request) => throw new NotImplementedException();
		}
	}
}
