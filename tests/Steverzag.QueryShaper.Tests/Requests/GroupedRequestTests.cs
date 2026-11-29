using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Aggregating;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Ordering;
using Steverzag.QueryShaper.Pagination;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// <see cref="IQueryShaper.ApplyGrouped{T}"/>: a grouped request from a client, checked like a grid request, with its
	/// order, filters on the groups and page run in the database (Shapely Shop finding 13, decision 064).
	/// Seed: Hammer (Tools, active, 100), Shovel (Garden, active, 0), Wrench (Tools, inactive, 50), Rake (Garden, active, 200).
	/// </summary>
	public class GroupedRequestTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static ServiceProvider Provider(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<ProductSearchAndMapConfiguration>(configure).BuildServiceProvider();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> Provider(configure).GetRequiredService<IQueryShaper>();

		private static GroupRequest Bind(string json) => JsonSerializer.Deserialize<GroupRequest>(json, Web)!;

		private GroupedPage Page(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return (shaper ?? Shaper()).ApplyGroupedPaged(context.Products, Bind(json));
		}

		private static object?[][] Rows(GroupedPage page) => [.. page.Rows];

		private QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return Assert.Throws<QueryRequestException>(() => (shaper ?? Shaper()).ApplyGroupedPaged(context.Products, Bind(json)));
		}

		[Fact]
		public void GroupsAndAggregates_OrderedByTheKeys_WhenNoOrderIsGiven()
		{
			var page = Page("""{ "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_COUNT", "Quantity|$FN_AGGR_SUM"] }""");

			Assert.Equal([["Garden", 2, 200], ["Tools", 2, 150]], Rows(page));
			Assert.Equal(
				[
					new GroupColumn("Category.Name", GroupColumnKind.Key, typeof(string)),
					new GroupColumn("$FN_AGGR_COUNT", GroupColumnKind.Aggregate, typeof(int)),
					new GroupColumn("Quantity|$FN_AGGR_SUM", GroupColumnKind.Aggregate, typeof(int)),
				],
				page.Columns);
			Assert.Equal((1, 10, 2, 1), (page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages));
		}

		[Fact]
		public void OrdersByAnAggregate_AndPages()
		{
			const string json = """
				{ "groupBy": ["Category.Name"], "aggregates": ["Quantity|$FN_AGGR_SUM"],
				  "order": [{ "column": 1, "direction": "Ascending" }], "page": { "index": 2, "size": 1 } }
				""";

			var page = Page(json);

			Assert.Equal([["Garden", 200]], Rows(page));
			Assert.Equal((2, 1, 2, 2), (page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages));
		}

		[Fact]
		public void TheKeys_BreakTies()
		{
			var descending = Page("""{ "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_COUNT"], "order": [{ "column": 1, "direction": "Descending" }] }""");
			var byKeyDescending = Page("""{ "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_COUNT"], "order": [{ "column": 0, "direction": "Descending" }] }""");

			Assert.Equal([["Garden", 2], ["Tools", 2]], Rows(descending));
			Assert.Equal([["Tools", 2], ["Garden", 2]], Rows(byKeyDescending));
		}

		[Fact]
		public void SeveralKeys_AreColumnsInOrder()
		{
			var page = Page("""{ "groupBy": ["IsActive", "Category.Name"], "aggregates": ["$FN_AGGR_COUNT"], "order": [{ "column": 0, "direction": "Descending" }] }""");

			Assert.Equal([[true, "Garden", 2], [true, "Tools", 1], [false, "Tools", 1]], Rows(page));
		}

		[Fact]
		public void AnAggregateOfAPerRowValue_CanBeOrdered()
		{
			var page = Page("""{ "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_SUM(Quantity * Rating)"], "order": [{ "column": 1, "direction": "Descending" }] }""");

			Assert.Equal([["Garden", 1000], ["Tools", 500]], Rows(page));
		}

		[Fact]
		public void SearchAndFilters_ApplyToTheRows_BeforeGrouping()
		{
			Assert.Equal([["Garden", 2], ["Tools", 1]],
				Rows(Page("""{ "filters": [{ "field": "IsActive", "condition": "Equals", "value": true }], "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_COUNT"] }""")));
			Assert.Equal([["Garden", 1]],
				Rows(Page("""{ "search": "ra", "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_COUNT"] }""")));
		}

		[Fact]
		public void Having_FiltersTheGroups_AndTheCount()
		{
			var page = Page("""
				{ "groupBy": ["IsActive"], "aggregates": ["$FN_AGGR_COUNT"],
				  "having": [{ "field": "$FN_AGGR_COUNT", "condition": "GreaterThan", "value": 1 }] }
				""");

			Assert.Equal([[true, 3]], Rows(page));
			Assert.Equal(1, page.TotalCount);
		}

		[Fact]
		public void Having_TakesGroupsAndAggregatesThatArentColumns()
		{
			var page = Page("""
				{ "groupBy": ["Category.Name"],
				  "having": [{ "filters": [
				    { "field": "Quantity|$FN_AGGR_MAX", "condition": "LessThan", "value": 150 },
				    { "connector": "Or", "field": "$FN_AGGR_SUM(Quantity * Rating)", "condition": "GreaterThan", "value": 999 } ] }] }
				""");

			Assert.Equal([["Garden"], ["Tools"]], Rows(page));
		}

		[Fact]
		public void TheResult_SerializesAsColumnsAndRows()
		{
			var page = Page("""{ "groupBy": ["Category.Name"], "aggregates": ["Score|$FN_AGGR_MAX"], "page": { "size": 1 } }""");

			var json = JsonSerializer.Serialize(page, Web);

			Assert.Equal(
				"""{"columns":[{"selector":"Category.Name","kind":"Key","typeName":"string"},{"selector":"Score|$FN_AGGR_MAX","kind":"Aggregate","typeName":"double?"}],"rows":[["Garden",5]],"pageIndex":1,"pageSize":1,"totalCount":2,"totalPages":2}""",
				json);
		}

		[Theory]
		[InlineData("""{ "groupBy": [] }""", "groupBy", "A grouped request needs between 1 and 5 keys, not 0.")]
		[InlineData("""{ }""", "groupBy", "A grouped request needs between 1 and 5 keys, not 0.")]
		[InlineData("""{ "groupBy": ["Id", "Name", "Rating", "Stock", "Quantity", "Views"] }""", "groupBy", "A grouped request needs between 1 and 5 keys, not 6.")]
		[InlineData("""{ "groupBy": ["Name", null] }""", "groupBy[1]", "A key can't be null.")]
		[InlineData("""{ "groupBy": ["Nme"] }""", "groupBy[0]", "Property 'Nme' was not found on type 'Product'. Position 0 in 'Nme'.")]
		[InlineData("""{ "groupBy": ["Tags"] }""", "groupBy[0]", "'Tags' can't be a key: it's a collection of string values. Group by one value per row.")]
		[InlineData("""{ "groupBy": ["Reviews.Stars"] }""", "groupBy[0]", "'Reviews.Stars' can't be a key: it's a collection of int values. Group by one value per row.")]
		[InlineData("""{ "groupBy": ["Category"] }""", "groupBy[0]", "'Category' can't be a key: it's an object (Category). Group by one of its members.")]
		[InlineData("""{ "groupBy": ["Name"], "aggregates": [null] }""", "aggregates[0]", "An aggregate can't be null.")]
		[InlineData("""{ "groupBy": ["Name"], "aggregates": ["$FN_AGGR_COUNT", "Quantity"] }""", "aggregates[1]", "'Quantity' gives one value per row (IEnumerable<int>), not one per group. Aggregate it, for example 'Quantity|$FN_AGGR_SUM'.")]
		[InlineData("""{ "groupBy": ["Name"], "aggregates": ["Key.GroupKey0"] }""", "aggregates[0]", "'Key.GroupKey0' reads the group's key. Aggregates are read on the group's rows, and the keys are already columns.")]
		[InlineData("""{ "groupBy": ["Name"], "having": [{ "field": "Key.GroupKey0", "condition": "Equals", "value": "Rake" }] }""", "having[0].field", "'Key.GroupKey0' reads the group's key. Filter the keys in 'filters', before grouping.")]
		[InlineData("""{ "groupBy": ["Name"], "having": [{ "field": "Nme|$FN_AGGR_COUNT", "condition": "Equals", "value": 1 }] }""", "having[0].field", "Property 'Nme' was not found on type 'Product'. Position 0 in 'Nme|$FN_AGGR_COUNT'.")]
		[InlineData("""{ "groupBy": ["Name"], "having": [{ "field": "Quantity", "condition": "Equals", "value": 1 }] }""", "having[0].condition", "Filter condition 'Equals' is not supported for type 'IEnumerable<int>'.")]
		[InlineData("""{ "groupBy": ["Name"], "order": [{ "column": 1 }] }""", "order[0].column", "The column must be one of the keys or aggregates, from 0 to 0, not 1.")]
		[InlineData("""{ "groupBy": ["Name"], "order": [{ "column": -1 }] }""", "order[0].column", "The column must be one of the keys or aggregates, from 0 to 0, not -1.")]
		[InlineData("""{ "groupBy": ["Name"], "order": [{ "column": 0 }, { "column": 0, "direction": "Descending" }] }""", "order[1].column", "Column 0 is already ordered by order[0].")]
		[InlineData("""{ "groupBy": ["Name"], "order": [null] }""", "order[0]", "An order can't be null.")]
		[InlineData("""{ "filters": [{ "field": "Nme", "condition": "Equals", "value": 1 }], "groupBy": ["Name"] }""", "filters[0].field", "Property 'Nme' was not found on type 'Product'. Position 0 in 'Nme'.")]
		[InlineData("""{ "groupBy": ["Name"], "page": { "size": 101 } }""", "page.size", "The page size can't be more than 100, not 101.")]
		public void AnInvalidRequest_IsReportedAtItsPath(string json, string path, string detail)
		{
			var ex = Rejected(json);

			Assert.Equal(path, ex.Path);
			Assert.Equal(detail, ex.Detail);
		}

		[Fact]
		public void TheCaps_ApplyToAggregatesOrdersAndHaving()
		{
			var shaper = Shaper(o => { o.MaxAggregates = 1; o.MaxOrders = 1; o.MaxFilters = 1; o.MaxGroupKeys = 1; });
			const string having = """{ "field": "$FN_AGGR_COUNT", "condition": "GreaterThan", "value": 0 }""";

			Assert.Equal(("aggregates", "A grouped request can have at most 1 aggregates, not 2."),
				Detail(Rejected("""{ "groupBy": ["Name"], "aggregates": ["$FN_AGGR_COUNT", "$FN_AGGR_COUNT"] }""", shaper)));
			Assert.Equal(("order", "A request can have at most 1 orders, not 2."),
				Detail(Rejected("""{ "groupBy": ["Name"], "aggregates": ["$FN_AGGR_COUNT"], "order": [{ "column": 0 }, { "column": 1 }] }""", shaper)));
			Assert.Equal(("having", "A request can have at most 1 filters, groups included."),
				Detail(Rejected($$"""{ "groupBy": ["Name"], "having": [{{having}}, {{having}}] }""", shaper)));
			Assert.Equal(("groupBy", "A grouped request needs between 1 and 1 keys, not 2."),
				Detail(Rejected("""{ "groupBy": ["Name", "Id"] }""", shaper)));

			static (string, string) Detail(QueryRequestException ex) => (ex.Path, ex.Detail);
		}

		[Fact]
		public void TheMemberFilter_AppliesToKeysAggregatesAndHaving()
		{
			var vendor = Provider().GetRequiredService<IQueryShaperFactory>().Create(MemberFilter.All.Hide<Product>(p => p.Quantity));

			AssertHidden("groupBy[0]", Rejected("""{ "groupBy": ["Quantity"] }""", vendor));
			AssertHidden("aggregates[0]", Rejected("""{ "groupBy": ["Name"], "aggregates": ["Quantity|$FN_AGGR_SUM"] }""", vendor));
			AssertHidden("aggregates[0]", Rejected("""{ "groupBy": ["Name"], "aggregates": ["$FN_AGGR_SUM(Quantity * 2)"] }""", vendor));
			AssertHidden("having[0].field",
				Rejected("""{ "groupBy": ["Name"], "having": [{ "field": "Quantity|$FN_AGGR_MAX", "condition": "GreaterThan", "value": 0 }] }""", vendor));
			Assert.Equal([["Garden", 2], ["Tools", 2]], Rows(Page("""{ "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_COUNT"] }""", vendor)));

			static void AssertHidden(string path, QueryRequestException ex)
			{
				Assert.Equal(path, ex.Path);
				Assert.StartsWith("Property 'Quantity' was not found on type 'Product'.", ex.Detail);
			}
		}

		[Fact]
		public void AnUnsortableColumn_IsReported_AndLeftOutOfTheTieBreakers()
		{
			var shaper = Shaper(o => o.UnsortableTypes.UnionWith(ProviderUnsortableTypes.Sqlite));

			var ex = Rejected("""{ "groupBy": ["Category.Name"], "aggregates": ["Price|$FN_AGGR_SUM"], "order": [{ "column": 1 }] }""", shaper);
			Assert.Equal("order[0].column", ex.Path);
			Assert.Equal("'Price|$FN_AGGR_SUM' can't be ordered: the database can't sort decimal values.", ex.Detail);

			var page = Page("""{ "groupBy": ["Price", "Name"], "order": [{ "column": 1 }] }""", shaper);
			Assert.Equal(["Hammer", "Rake", "Shovel", "Wrench"], page.Rows.Select(r => (string)r[1]!));
		}

		[Fact]
		public async Task TheEfAddOn_ReadsThePageAsynchronously()
		{
			using var context = Database.CreateContext();
			var request = Bind("""{ "groupBy": ["Category.Name"], "aggregates": ["$FN_AGGR_COUNT"], "page": { "size": 1 } }""");

			var page = await Shaper().ApplyGroupedPagedAsync(context.Products, request);

			Assert.Equal([["Garden", 2]], Rows(page));
			Assert.Equal(2, page.TotalPages);
		}

		[Fact]
		public void ApplyGrouped_ReturnsTheOrderedRows_WithoutAPage()
		{
			using var context = Database.CreateContext();
			var grouped = Shaper().ApplyGrouped(context.Products, new GroupRequest
			{
				GroupBy = ["Category.Name"],
				Aggregates = ["Quantity|$FN_AGGR_SUM"],
				Order = [new GroupOrder(1, OrderDirection.Descending)],
			});

			Assert.Equal([["Garden", 200], ["Tools", 150]], grouped.Rows.ToArray());
		}

		[Fact]
		public void ThePlainExtensions_GroupTheSameRowsInMemory()
		{
			var request = Bind("""{ "groupBy": ["Category.Name"], "aggregates": ["Quantity|$FN_AGGR_SUM"], "order": [{ "column": 1, "direction": "Descending" }] }""");
			var products = SeedData.Products();
			var categories = SeedData.Categories();
			foreach (var product in products)
			{
				product.Category = categories.Single(c => c.Id == product.CategoryId);
			}

			var page = Shaper().ApplyGroupedPaged(products.AsQueryable(), request);

			Assert.Equal([["Garden", 200], ["Tools", 150]], Rows(page));
		}

		[Fact]
		public void AnOrderWithoutAColumn_FailsToBind()
		{
			Assert.Throws<JsonException>(() => Bind("""{ "groupBy": ["Name"], "order": [{ "direction": "Descending" }] }"""));
		}

		[Theory]
		[InlineData(0)]
		[InlineData(22)]
		public void AnInvalidMaxGroupKeys_FailsWhenTheShaperIsResolved(int max)
		{
			Assert.Throws<InvalidOperationException>(() => Shaper(o => o.MaxGroupKeys = max));
		}

		[Fact]
		public void AShaperThatDoesntImplementIt_ThrowsNotSupported()
		{
			IQueryShaper shaper = new MinimalShaper();

			Assert.Throws<NotSupportedException>(() => shaper.ApplyGrouped(Array.Empty<Product>().AsQueryable(), new GroupRequest()));
		}

		private sealed class MinimalShaper : IQueryShaper
		{
			public IQueryable<T> ApplySearch<T>(IQueryable<T> source, string? search) => source;
			public IQueryable<T> ApplyFilters<T>(IQueryable<T> source, IReadOnlyList<Steverzag.QueryShaper.Filtering.FilterNode> filters) => source;
			public IQueryable<T> ApplyOrder<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order) => source;
			public IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source) => throw new NotImplementedException();
			public PageRequest ResolvePage(PageRequest? page) => page ?? new PageRequest(1, 10);
			public IQueryable<T> Apply<T>(IQueryable<T> source, QueryRequest request) => source;
			public IQueryable<T> ApplyForPaging<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? fallbackOrder = null) => source;
			public IQueryable<TOut> Apply<TIn, TOut>(IQueryable<TIn> source, QueryRequest request) => throw new NotImplementedException();
		}
	}
}
