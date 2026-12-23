using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class JoinsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Category>([new(nameof(Category.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.ConfigureSearch<Product>([nameof(Product.Name)])
			.Store((TestDbContext db) => db, StorePreset.FromServices, s => s
				.AddSource("Products", db => db.Products.Where(p => p.IsActive), out var products)
				.AddSource("AllProducts", db => db.Products)
				.AddSource("Categories", db => db.Categories)
				.AddSource("Reviews", db => db.Reviews, out var reviews)
				.AddRelationMany("ActiveProducts", products, (Category c) => c.Id, p => p.CategoryId)
				.AddRelationOne("Product", products, (Review r) => r.ProductId, p => p.Id)
				.AddRelationMany("ReviewRows", reviews, (Product p) => p.Id, r => r.ProductId));
	}

	public sealed class JoinsWithoutOrdersConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.Store((TestDbContext db) => db, StorePreset.FromServices, s => s
				.AddSource("Products", db => db.Products.Where(p => p.IsActive))
				.AddSource("Categories", db => db.Categories)
				.AddSource("Reviews", db => db.Reviews, out var reviews)
				.AddRelationMany("ReviewRows", reviews, (Product p) => p.Id, r => r.ProductId));
	}

	/// <summary>Joins in the request (decision 091): relations and navigations joined by alias, one row per match.</summary>
	public class JoinTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Categories: 1 Tools (no parent), 2 Garden (parent Tools).
		// Products: 1 Hammer (Tools), 2 Shovel (Garden), 3 Wrench (Tools, inactive, no reviews), 4 Rake (Garden). "Products" keeps the active ones.
		// Reviews (stars): 1 (5), 2 (4) on Hammer; 3 (3) on Shovel; 4 (4), 5 (4), 6 (2) on Rake.

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static ServiceProvider Provider<TConfiguration>(Action<QueryShaperOptions>? options = null, QueryPreset? preset = null) where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddSingleton(new StorePreset(preset ?? new QueryPreset())).AddQueryShaper<TConfiguration>(options).BuildServiceProvider();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? options = null) => Provider<JoinsConfiguration>(options).GetRequiredService<IQueryShaper>();

		private static IQueryShaper Shaper(SelectorPolicy filter) => Provider<JoinsConfiguration>().GetRequiredService<IQueryShaperFactory>().Create(filter);

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private async Task<TablePage> Table(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return await (shaper ?? Shaper()).WithContext(context).TableAsync(Bind(json));
		}

		private Task<QueryRequestException> Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Table(json, shaper));

		private async Task<QueryRequestException> RejectedWithoutTheAddOn(string json, IQueryShaper shaper)
		{
			using var context = Database.CreateContext();
			return await Assert.ThrowsAsync<QueryRequestException>(async () => await shaper.WithContext(context).QueryTableAsync(Bind(json)));
		}

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		// ---- the rows

		[Fact]
		public async Task ARelation_GivesARowPerMatch_InKeyOrder()
		{
			var page = await Table("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Id", "r.Stars"] }""");

			Assert.Equal([["Hammer", 1, 5], ["Hammer", 2, 4], ["Shovel", 3, 3], ["Rake", 4, 4], ["Rake", 5, 4], ["Rake", 6, 2]], Rows(page));
			Assert.Equal(["Name", "r.Id", "r.Stars"], page.Columns.Select(c => c.Selector));
		}

		[Fact]
		public async Task ALeftJoin_KeepsARowWithNoMatch_WithTheSideNull()
		{
			var page = await Table("""
				{ "dataSource": { "source": "AllProducts", "join": [{ "relation": "Reviews", "as": "r", "kind": "left" }] },
				  "filters": [{ "field": "Id", "condition": "In", "value": [2, 3] }],
				  "columns": ["Name", "r.Stars"] }
				""");

			Assert.Equal([["Shovel", 3], ["Wrench", null]], Rows(page));
		}

		[Theory]
		[InlineData("inner", typeof(int))]
		[InlineData("left", typeof(int?))]
		public async Task AColumnsType_TurnsNullable_OnlyOnALeftJoinsSide(string kind, Type sideType)
		{
			var page = await Table($$"""
				{ "dataSource": { "source": "AllProducts", "join": [{ "relation": "Reviews", "as": "r", "kind": "{{kind}}" }, { "relation": "Category", "as": "c" }] },
				  "columns": ["Quantity", "IsActive", "r.Stars", "c.Id"] }
				""");

			Assert.Equal([typeof(int), typeof(bool), sideType, typeof(int)], page.Columns.Select(c => c.Type));
		}

		[Fact]
		public async Task AnInnerJoin_DropsARowWithNoMatch()
		{
			var page = await Table("""{ "dataSource": { "source": "AllProducts", "join": [{ "relation": "Reviews", "as": "r" }] }, "groupBy": ["Name"], "columns": ["Count()"] }""");

			Assert.DoesNotContain(Rows(page), row => Equals(row[0], "Wrench"));
		}

		[Theory]
		[InlineData("inner", new[] { "Garden" })]
		[InlineData("left", new[] { "Tools", "Garden" })]
		public async Task AReferenceNavigation_Joins(string kind, string[] names)
		{
			var page = await Table($$"""{ "dataSource": { "source": "Categories", "join": [{ "relation": "Parent", "as": "pc", "kind": "{{kind}}" }] }, "columns": ["Name", "pc.Name"] }""");

			Assert.Equal(names, Rows(page).Select(r => (string)r[0]!));
			Assert.Equal("Tools", Rows(page).Single(r => Equals(r[0], "Garden"))[1]);
		}

		[Fact]
		public async Task AOneRelation_Joins_UnderTheTargetsRestriction()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Reviews", "join": [{ "relation": "Product", "as": "p" }] },
				  "filters": [{ "field": "p.Name", "condition": "Equals", "value": "Shovel" }],
				  "columns": ["Id", "p.Name", "Stars"] }
				""");

			Assert.Equal([[3, "Shovel", 3]], Rows(page));
		}

		[Fact]
		public async Task AJoin_StartsFromAnEarlierAlias()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Categories",
				  "join": [{ "relation": "ActiveProducts", "as": "p" }, { "relation": "p.ReviewRows", "as": "r" }] },
				  "columns": ["Name", "p.Name", "r.Stars"] }
				""");

			Assert.Equal([["Tools", "Hammer", 5], ["Tools", "Hammer", 4], ["Garden", "Shovel", 3], ["Garden", "Rake", 4], ["Garden", "Rake", 4], ["Garden", "Rake", 2]], Rows(page));
		}

		[Fact]
		public async Task TwoJoinsFromTheSameSide_Multiply()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Categories",
				  "join": [{ "relation": "ActiveProducts", "as": "a" }, { "relation": "ActiveProducts", "as": "b" }] },
				  "groupBy": ["Name"], "columns": ["Count()"] }
				""");

			Assert.Equal([["Garden", 4], ["Tools", 1]], Rows(page));
		}

		[Fact]
		public async Task SidesWork_InFiltersOrderGroupsAggregatesAndHaving()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				  "groupBy": ["Category.Name"],
				  "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 2 }],
				  "columns": ["Count()", "Sum(r.Stars)", "r.Stars|Max()", "Max(Id)"] }
				""");

			Assert.Equal([["Garden", 4, 13, 4, 4]], Rows(page));
		}

		[Fact]
		public async Task AnOrderByField_ReadsAJoinedSide()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				  "columns": ["r.Id"], "order": [{ "field": "r.Stars", "direction": "Descending" }] }
				""");

			Assert.Equal([1, 2, 4, 5, 3, 6], Rows(page).Select(r => (int)r[0]!));
		}

		[Theory]
		[InlineData("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Id"], "order": [{ "field": "r.Stars", "direction": "Descending" }], "page": { "size": 2 } }""")]
		[InlineData("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "groupBy": ["r.Stars"], "columns": ["Count()"], "page": { "size": 1 } }""")]
		public async Task ACursor_WalksAJoin_InTheNumberedTablesOrder(string json)
		{
			using var context = Database.CreateContext();
			var shaper = Shaper().WithContext(context);
			var walked = new List<object?[]>();
			string? after = null;
			do
			{
				var request = Bind(json);
				var page = await shaper.CursorTableAsync(request with { Page = request.Page! with { After = after } });
				walked.AddRange(page.Rows);
				after = page.NextCursor;
			}
			while (after is not null);

			var numbered = await shaper.TableAsync(Bind(json) with { Page = new PageRequest(1, 100) });
			Assert.Equal(Rows(numbered), walked);
			Assert.NotEmpty(walked);
		}

		[Fact]
		public async Task TheOrder_ComesBeforeTheSidesKeys()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				  "columns": ["r.Stars", "Name", "r.Id"], "order": [{ "column": 0, "direction": "Descending" }] }
				""");

			Assert.Equal([5, 4, 4, 4, 3, 2], Rows(page).Select(r => (int)r[0]!));
			Assert.Equal([1, 2, 4, 5, 3, 6], Rows(page).Select(r => (int)r[2]!));
		}

		[Fact]
		public async Task AnElementsArguments_AreNotRewritten_ButAGroupsAre()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				  "filters": [{ "field": "r.Stars", "condition": "Equals", "value": 4 }],
				  "columns": ["Name", "ReviewRows|Max(Stars)", "ReviewRows|Sum(Stars + Id)", "r.Stars"] }
				""");

			Assert.Equal([["Hammer", 5, 12, 4], ["Rake", 4, 25, 4], ["Rake", 4, 25, 4]], Rows(page));
		}

		[Theory]
		[InlineData("Where(r.Stars > 3)|Sum(r.Stars)", 9, 0, 8)]
		[InlineData("Where(Id > 1)|Sum(r.Stars)", 0, 3, 10)]
		[InlineData("(Where(r.Stars > 3))|Sum(r.Stars)", 9, 0, 8)]
		[InlineData("Where(r.Stars > 2)|Where(Id > 1)|Sum(r.Stars)", 0, 3, 8)]
		[InlineData("Where(r.Stars > 3)|Count(r.Stars > 4)", 1, 0, 0)]
		[InlineData("Where(r.Stars > 3)|Select(r.Stars)|Distinct()|Count()", 2, 0, 1)]
		[InlineData("Where(r.Stars > 3)|Sum(r.Stars) + Sum(r.Stars)", 18, 3, 18)]
		[InlineData("OrderByDescending(r.Stars)|Take(1)|Sum(r.Stars)", 5, 3, 4)]
		[InlineData("OrderBy(Id)|ThenBy(r.Stars)|Skip(1)|Sum(r.Stars)", 5, 0, 8)]
		[InlineData("Select(r.Stars)|Where($ > 3)|Sum($)", 9, 0, 8)]
		[InlineData("Sum(Reviews|Where(Stars > 3)|Sum(Stars))", 18, 0, 24)]
		[InlineData("Sum(r.Stars % Id)", 0, 1, 2)]
		[InlineData("Sum(Id % r.Stars)", 2, 2, 0)]
		[InlineData("Sum($.r.Stars)", 9, 3, 10)]
		[InlineData("Where($.r.Stars > 3)|Sum($.Id)", 2, 0, 8)]
		[InlineData("$root|Where(r.Stars > 3)|Sum(r.Stars)", 9, 0, 8)]
		[InlineData("$root.r.Stars|Max()", 5, 3, 4)]
		[InlineData("Where(r.Stars > 3)|r.Stars|Sum()", 9, 0, 8)]
		[InlineData("Sum(Reviews|Count($.Stars > 3))", 4, 0, 6)]
		public async Task AChainOnTheGroup_ReadsTheJoinedRows_WhileItKeepsThem(string column, int hammer, int shovel, int rake)
		{
			var page = await Table($$"""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				  "groupBy": ["Id"], "columns": ["{{column}}"], "order": [{ "field": "Id" }] }
				""");

			Assert.Equal([[1, hammer], [2, shovel], [4, rake]], Rows(page));
		}

		[Theory]
		[InlineData("$root.Id", new[] { 1, 1, 2, 4, 4, 4 })]
		[InlineData("$root.r.Stars", new[] { 5, 4, 3, 4, 4, 2 })]
		[InlineData("Reviews|Count(Stars > $root.Id)", new[] { 2, 2, 1, 0, 0, 0 })]
		[InlineData("Reviews|Count($.Stars > $root.r.Stars)", new[] { 0, 1, 0, 0, 0, 2 })]
		[InlineData("Reviews|Count($root.Id != 2 && Stars > 4)", new[] { 1, 1, 0, 0, 0, 0 })]
		[InlineData("Reviews|Count($root.Reviews|Any(Stars > $root.Id))", new[] { 2, 2, 1, 0, 0, 0 })]
		public async Task RootReference_ReadsTheJoinedRow(string column, int[] expected)
		{
			var page = await Table($$"""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["{{column}}"] }
				""");

			Assert.Equal(expected.Select(e => (object?)e), page.Rows.Select(r => r[0]));
		}

		[Fact]
		public async Task RootReference_InAStringLiteral_IsText()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["\"$root.Id\""] }
				""");

			Assert.All(page.Rows, row => Assert.Equal("$root.Id", row[0]));
		}

		[Theory]
		[InlineData("Reviews|Any(Stars > $root.", "$root", "", false)]
		[InlineData("Reviews|Any(Stars > $root.Qua", "$root", "Qua", false)]
		[InlineData("OrderBy(r.Stars)|First()|Qua", "OrderBy(r.Stars)|First()", "Qua", true)]
		[InlineData("Sum($.", "$", "", true)]
		[InlineData("Where(Id > 1)|", "Where(Id > 1)", "", true)]
		public async Task Complete_AfterAJoinedRow_OffersTheSourcesFields_AndTheAliases(string prefix, string before, string partial, bool grouped)
		{
			using var context = Database.CreateContext();
			var source = Bind("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Id"] }""").DataSource!;

			var next = await Shaper().WithContext(context).CompleteAsync(source, prefix, grouped);

			var members = next.Members.Select(m => m.Text).ToArray();
			Assert.Contains("Quantity", members);
			Assert.Contains("r", members);
			Assert.DoesNotContain("Left", members);
			Assert.DoesNotContain("Right", members);
			Assert.Equal((before, partial), (next.Prefix, next.Partial));
		}

		[Fact]
		public async Task Complete_NamesTheReferencesTypes_AsTheSources()
		{
			using var context = Database.CreateContext();
			var source = Bind("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Id"] }""").DataSource!;
			var shaper = Shaper().WithContext(context);

			var inReviews = await shaper.CompleteAsync(source, "Reviews|Any(");
			Assert.Equal((typeof(Review), typeof(Product)), (inReviews.ElementReferenceType, inReviews.RootReferenceType));

			var onGroup = await shaper.CompleteAsync(source, "Sum(", grouped: true);
			Assert.Equal((typeof(Product), typeof(IGrouping<GroupByKeys, Product>)), (onGroup.ElementReferenceType, onGroup.RootReferenceType));
		}

		[Theory]
		[InlineData("\"groupBy\": [\"Id\"], \"columns\": [\"First()\"]", "it's a whole row")]
		[InlineData("\"columns\": [\"$root\"]", "it's a whole row")]
		[InlineData("\"groupBy\": [\"Id\"], \"columns\": [\"Distinct()|Count()\"]", "'Count' can't read the distinct whole rows")]
		public async Task AWholeJoinedRow_IsNoValue(string rest, string message)
		{
			var error = await Rejected($$"""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, {{rest}} }""");

			Assert.Equal("columns[0]", error.Path);
			Assert.Contains(message, error.Detail, StringComparison.Ordinal);
		}

		[Theory]
		[InlineData("Sum(r.Nope)", SelectorErrorCode.UnknownProperty)]
		[InlineData("Nope(r.Stars)", SelectorErrorCode.UnknownFunction)]
		public async Task AnError_HasTheSelectorsCode(string column, SelectorErrorCode code)
			=> Assert.Equal(code, (await Rejected($$"""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "groupBy": ["Id"], "columns": ["{{column}}"] }""")).SelectorCode);

		[Fact]
		public async Task AMessage_NamesAJoinedRow()
			=> Assert.Contains("not a joined row", (await Rejected("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "groupBy": ["Id"], "columns": ["Sum(Distinct()|Count())"] }""")).Detail, StringComparison.Ordinal);

		[Theory]
		[InlineData("OrderBy(r.Id)|First()|r.Stars", 5, 3, 4)]
		[InlineData("OrderBy(r.Id)|Last()|r.Stars + 1", 5, 4, 3)]
		[InlineData("OrderBy(r.Id) | ElementAt(1) | r.Stars", 4, null, 4)]
		[InlineData("OrderBy(r.Id)|First()|r|Stars", 5, 3, 4)]
		[InlineData("$root|OrderBy(r.Id)|First()|Id", 1, 2, 4)]
		[InlineData("Where(r.Stars > 4)|First()|r.Stars", 5, null, null)]
		[InlineData("Where(r.Stars > 4)|First()|Id", 1, null, null)]
		[InlineData("OrderBy(r.Id)|First()|Reviews|Count()", 2, 1, 3)]
		public async Task ANameAfterFirst_ReadsThatRow_AndIsNullWithoutOne(string column, int? first, int? second, int? fourth)
		{
			var page = await Table($$"""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				  "groupBy": ["Id"], "columns": ["{{column}}"], "order": [{ "field": "Id" }] }
				""");

			Assert.Equal([first, second, fourth], page.Rows.Select(r => (int?)r[1]));
			Assert.Equal(column, page.Columns[1].Selector);
		}

		[Theory]
		[InlineData("Count($.r.Nope > 1)", 10)]
		[InlineData("Where(r.Stars > 3)|Sum(r.Nope)", 25)]
		[InlineData("Take(1)|Sum(Nope)", 12)]
		[InlineData("OrderBy(r.Stars)|First()|r.Nope", 27)]
		[InlineData("First()|Nope", 8)]
		[InlineData("ElementAt(1)|r.Stars + Last()|r.Nope", 32)]
		public async Task AnErrorAfterWhereOrTake_IsInTheClientsText(string column, int position)
		{
			var error = await Rejected($$"""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "groupBy": ["Id"], "columns": ["{{column}}"] }
				""");

			Assert.Equal("columns[0]", error.Path);
			Assert.Contains("'Nope' was not found", error.Message, StringComparison.Ordinal);
			Assert.Contains($"Position {position} in '{column}'", error.Message, StringComparison.Ordinal);
		}

		[Theory]
		[InlineData("Where(r.Stars > 3)|Sum(r.")]
		[InlineData("Take(1)|Sum(r.")]
		[InlineData("OrderBy(r.Stars)|First()|r.")]
		public async Task Complete_AfterWhereOrTake_OffersTheSidesFields(string prefix)
		{
			using var context = Database.CreateContext();
			var source = Bind("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Id"] }""").DataSource!;

			var next = await Shaper().WithContext(context).CompleteAsync(source, prefix, grouped: true);

			Assert.Contains("Stars", next.Members.Select(m => m.Text));
		}

		[Fact]
		public async Task Let_ReadsTheJoinedRows()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				  "let": { "total": "Sum(r.Stars)" }, "columns": ["r.Id", "r.Stars * 100 / :total"] }
				""");

			Assert.Equal([22, 18, 13, 18, 18, 9], Rows(page).Select(r => (int)r[1]!));
		}

		[Theory]
		[InlineData("""{ "dataSource": { "source": "Reviews" }, "columns": ["Id"], "search": "a" }""", "search")]
		[InlineData("""{ "dataSource": { "source": "Reviews", "join": [{ "relation": "Product", "as": "p" }] }, "columns": ["Id"], "search": "a" }""", "search")]
		[InlineData("""{ "dataSource": { "blend": [{ "as": "r", "dataSource": { "source": "Reviews" }, "search": "a", "columns": { "S": "Stars" } }] }, "columns": ["r.S"] }""", "dataSource.blend[0].search")]
		public async Task ASearch_OnASourceWithNone_IsA400(string json, string path)
			=> Assert.Equal(path, (await Rejected(json, Shaper(o => o.MaxBlendSides = 2))).Path);

		[Fact]
		public async Task Search_UsesTheSourcesConfiguration_BeforeTheJoin()
		{
			var page = await Table("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "search": "rak", "columns": ["Name", "r.Id"] }""");

			Assert.Equal([["Rake", 4], ["Rake", 5], ["Rake", 6]], Rows(page));
		}

		[Fact]
		public async Task TheSql_HasAJoin_AndTheTargetsRestriction()
		{
			using var context = Database.CreateContext();
			var sql = (await Shaper().WithContext(context)
				.QueryTableAsync(Bind("""{ "dataSource": { "source": "Reviews", "join": [{ "relation": "Product", "as": "p", "kind": "left" }] }, "columns": ["Id", "p.Name"] }""")))
				.Rows.ToQueryString();

			Assert.Contains("LEFT JOIN", sql);
			Assert.Contains("\"IsActive\"", sql);
		}

		[Fact]
		public async Task TheEfAddOn_OrdersEachSideByItsPrimaryKey()
		{
			using var context = Database.CreateContext();
			var shaper = Provider<JoinsWithoutOrdersConfiguration>().GetRequiredService<IQueryShaper>().WithContext(context);

			var relation = await shaper.TableAsync(Bind("""{ "dataSource": { "source": "Categories", "join": [{ "relation": "Parent", "as": "pc", "kind": "left" }] }, "columns": ["Name", "pc.Name"] }"""));
			var navigation = await shaper.TableAsync(Bind("""{ "dataSource": { "source": "Products", "join": [{ "relation": "Reviews", "as": "r" }] }, "columns": ["Name", "r.Id"] }"""));
			var target = await shaper.TableAsync(Bind("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Id"] }"""));

			Assert.Equal([["Tools", null], ["Garden", "Tools"]], Rows(relation));
			Assert.Equal([1, 2, 3, 4, 5, 6], Rows(navigation).Select(r => (int)r[1]!));
			Assert.Equal(Rows(navigation), Rows(target));
		}

		[Fact]
		public async Task ASideWithNoKey_IsA400_ForRowByRowReads_ButGroupsWork()
		{
			var shaper = Provider<JoinsWithoutOrdersConfiguration>().GetRequiredService<IQueryShaper>();

			var ex = await RejectedWithoutTheAddOn("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Id"] }""", shaper);
			var grouped = await Table("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "groupBy": ["Name"], "columns": ["Count()"] }""", shaper);

			Assert.Equal("dataSource.join[0].relation", ex.Path);
			Assert.Contains("'ReviewRows' has no key", ex.Detail);
			Assert.Equal([["Hammer", 2], ["Rake", 3], ["Shovel", 1]], Rows(grouped));
		}

		[Fact]
		public async Task Validate_ChecksTheJoins_ButNotTheSidesKeys()
		{
			using var context = Database.CreateContext();
			var shaper = Provider<JoinsWithoutOrdersConfiguration>().GetRequiredService<IQueryShaper>().WithContext(context);

			await shaper.ValidateAsync(Bind("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Id"] }"""));
			var ex = await Assert.ThrowsAsync<QueryRequestException>(async () => await shaper.ValidateAsync(Bind("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["r.Nope"] }""")));

			Assert.Equal("columns[0]", ex.Path);
		}

		// ---- rules per side

		[Fact]
		public async Task AHiddenFieldOnASide_IsA400_InTheClientsText()
		{
			var ex = await Rejected("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Stars"] }""",
				Shaper(SelectorPolicy.All.Except(c => c.Type == typeof(Review) && c.Property.Name == nameof(Review.Stars))));

			Assert.Equal("columns[1]", ex.Path);
			Assert.Contains("'Stars' was not found", ex.Detail);
			Assert.Contains("'r.Stars'", ex.Detail);
			Assert.DoesNotContain("Right", ex.Detail);
			Assert.DoesNotContain("Left", ex.Detail);
		}

		[Fact]
		public async Task AnErrorsPosition_IsInTheClientsText()
		{
			var ex = await Rejected("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "Price + r.Nope"] }""");

			Assert.Equal("columns[1]", ex.Path);
			Assert.Equal("Property 'Nope' was not found on type 'Review'. Position 10 in 'Price + r.Nope'.", ex.Detail);
		}

		[Fact]
		public async Task AFilterThatAllowsOnlyTheModel_RefusesThePair_UntilItAllowsJoinRows()
		{
			const string request = """{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Stars"] }""";
			var modelOnly = SelectorPolicy.All.Only((type, _) => type.Namespace == typeof(Product).Namespace);

			var ex = await Rejected(request, Shaper(modelOnly));
			Assert.Equal("columns[0]", ex.Path);

			var withJoinRows = SelectorPolicy.All.Only((type, _) => type.Namespace == typeof(Product).Namespace || type.Namespace == typeof(JoinRow<,>).Namespace);
			Assert.Equal(6, (await Table(request, Shaper(withJoinRows))).Rows.Count);
		}

		[Fact]
		public async Task AFunctionRule_AppliesInAJoin()
		{
			var ex = await Rejected("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Stars|Sqrt()"] }""",
				Shaper(SelectorPolicy.All.ExceptFunctions(f => f.Name == "Sqrt")));

			Assert.Equal("columns[1]", ex.Path);
			Assert.Contains("'Sqrt' isn't available", ex.Detail);
		}

		[Fact]
		public async Task ThePresetsVersions_ApplyInAJoin()
		{
			var plusTen = new QueryPreset { Policy = SelectorPolicy.All.RewriteBuiltIn("Round", _ => true, e => Expression.Add(e, Expression.Constant(10m))) };
			var page = await Table("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["r.Id", "r.Product.Price|Round()"], "order": [{ "column": 0 }] }""",
				Provider<JoinsConfiguration>(preset: plusTen).GetRequiredService<IQueryShaper>());

			Assert.All(page.Rows, row => Assert.True((decimal)row[1]! >= 10m));
		}

		[Fact]
		public async Task AHiddenNavigation_IsA400AtTheRelation()
		{
			var ex = await Rejected("""{ "dataSource": { "source": "AllProducts", "join": [{ "relation": "Reviews", "as": "r" }] }, "columns": ["Name"] }""",
				Shaper(SelectorPolicy.All.Except(c => c.Property.Name == nameof(Product.Reviews))));

			Assert.Equal("dataSource.join[0].relation", ex.Path);
			Assert.Contains("'Reviews' was not found", ex.Detail);
		}

		// ---- request errors

		[Theory]
		[InlineData("""[{ "relation": "ReviewRows" }]""", "dataSource.join[0].as", "needs an alias")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "1r" }]""", "dataSource.join[0].as", "isn't a valid alias")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "null" }]""", "dataSource.join[0].as", "isn't a valid alias")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "name" }]""", "dataSource.join[0].as", "the source's member 'Name'")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "r" }, { "relation": "ReviewRows", "as": "R" }]""", "dataSource.join[1].as", "already used")]
		[InlineData("""[{ "as": "r" }]""", "dataSource.join[0].relation", "needs a 'relation'")]
		[InlineData("""[{ "relation": "x.Reviews", "as": "r" }]""", "dataSource.join[0].relation", "'x' isn't the alias of an earlier join")]
		[InlineData("""[{ "relation": "r.Product", "as": "r" }]""", "dataSource.join[0].relation", "'r' isn't the alias of an earlier join")]
		[InlineData("""[{ "relation": "Category.Parent", "as": "c" }]""", "dataSource.join[0].relation", "'Category' isn't the alias")]
		[InlineData("""[{ "relation": "ReviewRows|Count()", "as": "r" }]""", "dataSource.join[0].relation", "isn't a relation to join")]
		[InlineData("""[{ "relation": "Name", "as": "n" }]""", "dataSource.join[0].relation", "is a value (string)")]
		[InlineData("""[{ "relation": "Tags", "as": "t" }]""", "dataSource.join[0].relation", "collection of string values")]
		[InlineData("""[{ "relation": "Nope", "as": "n" }]""", "dataSource.join[0].relation", "'Nope' was not found")]
		[InlineData("""[null]""", "dataSource.join[0]", "can't be null")]
		public async Task AWrongJoin_IsA400AtIt(string join, string path, string message)
		{
			var ex = await Rejected($$"""{ "dataSource": { "source": "Products", "join": {{join}} }, "columns": ["Name"] }""");

			Assert.Equal(path, ex.Path);
			Assert.Contains(message, ex.Detail);
		}

		[Theory]
		[InlineData(1, "dataSource.join[1]", "at most 1 joins, not 2")]
		[InlineData(0, "dataSource.join[0]", "doesn't join sources")]
		public async Task MaxJoins_Caps_AndZeroTurnsJoinsOff(int max, string path, string message)
		{
			var ex = await Rejected("""
				{ "dataSource": { "source": "Categories",
				  "join": [{ "relation": "ActiveProducts", "as": "p" }, { "relation": "p.ReviewRows", "as": "r" }] }, "columns": ["Name"] }
				""", Shaper(o => o.MaxJoins = max));

			Assert.Equal(path, ex.Path);
			Assert.Contains(message, ex.Detail);
		}

		[Fact]
		public void ANegativeMaxJoins_FailsWhenTheShaperIsResolved()
			=> Assert.Throws<InvalidOperationException>(() => Shaper(o => o.MaxJoins = -1));

		[Fact]
		public async Task AJoinNextToAUnion_IsA400()
		{
			var ex = await Rejected("""
				{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } }],
				  "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name"] }
				""");

			Assert.Equal("dataSource.join", ex.Path);
		}

		[Fact]
		public void AJoinOnAnEndpointsOwnSource_IsA400()
		{
			using var context = Database.CreateContext();
			var ex = Assert.Throws<QueryRequestException>(() => Shaper().Table(context.Products,
				Bind("""{ "dataSource": { "join": [{ "relation": "Reviews", "as": "r" }] }, "columns": ["Name"] }""")));

			Assert.Equal("dataSource", ex.Path);
		}

		[Fact]
		public void TheLimits_DescribeMaxJoins()
		{
			using var context = Database.CreateContext();
			Assert.Equal(2, Shaper(o => o.MaxJoins = 2).WithContext(context).DescribeSource("Products").Limits.MaxJoins);
		}

		// ---- unions

		[Fact]
		public async Task AUnionBranch_Joins_WithItsOwnAliases()
		{
			var page = await Table("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] },
				      "filters": [{ "field": "r.Stars", "condition": "GreaterThanOrEqual", "value": 4 }],
				      "columns": { "Kind": "\"review\"", "Name": "Name", "Stars": "r.Stars" } },
				    { "dataSource": { "source": "Categories", "join": [{ "relation": "Parent", "as": "r", "kind": "left" }] },
				      "columns": { "Kind": "\"category\"", "Name": "r.Name|Coalesce(Name)", "Stars": null } }
				  ] },
				  "columns": ["Kind", "Name", "Stars"] }
				""");

			Assert.Equal([["review", "Hammer", 5L], ["review", "Hammer", 4L], ["review", "Rake", 4L], ["review", "Rake", 4L], ["category", "Tools", null], ["category", "Tools", null]], Rows(page));
		}

		[Fact]
		public async Task AUnionBranch_Joins_Grouped()
		{
			var page = await Table("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": { "Name": "Name", "Stars": "r.Stars" } }
				  ] },
				  "groupBy": ["Name"], "columns": ["Sum(Stars)"] }
				""");

			Assert.Equal([["Hammer", 9L], ["Rake", 10L], ["Shovel", 3L]], Rows(page));
		}

		[Fact]
		public async Task AUnionBranchsJoinError_IsAtItsPath_InTheClientsText()
		{
			var ex = await Rejected("""
				{ "dataSource": { "union": [{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": { "Stars": "r.Nope" } }] },
				  "columns": ["Stars"] }
				""");

			Assert.Equal("dataSource.union[0].columns.Stars", ex.Path);
			Assert.Contains("'r.Nope'", ex.Detail);
			Assert.DoesNotContain("Right", ex.Detail);
		}

		[Fact]
		public async Task AUnionBranchsJoin_IsCappedOnItsOwn()
		{
			var ex = await Rejected("""
				{ "dataSource": { "union": [{ "dataSource": { "source": "Categories", "join": [{ "relation": "ActiveProducts", "as": "p" }, { "relation": "p.ReviewRows", "as": "r" }] }, "columns": { "Name": "Name" } }] },
				  "columns": ["Name"] }
				""", Shaper(o => o.MaxJoins = 1));

			Assert.Equal("dataSource.union[0].dataSource.join[1]", ex.Path);
		}

		// ---- completion and descriptions (091.c)

		private static readonly TableDataSource WithReviews = new() { Source = "Products", Join = [new() { Relation = "ReviewRows", As = "r", Kind = JoinKind.Left }] };

		private async Task<TResult> Bound<TResult>(Func<IQueryShaper, ValueTask<TResult>> use, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return await use((shaper ?? Shaper()).WithContext(context));
		}

		private Task<TResult> Bound<TResult>(Func<IQueryShaper, TResult> use, IQueryShaper? shaper = null)
			=> Bound(s => ValueTask.FromResult(use(s)), shaper);

		private Task<QueryRequestException> Refused<TResult>(Func<IQueryShaper, ValueTask<TResult>> use, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Bound(use, shaper));

		private Task<QueryRequestException> Refused<TResult>(Func<IQueryShaper, TResult> use, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Bound(use, shaper));

		[Fact]
		public async Task Complete_AtTheStart_OffersTheSourcesFields_AndTheAliases()
		{
			var next = await Bound(s => s.CompleteAsync(WithReviews, ""));

			Assert.Equal(("", SelectorSeparator.None, null), (next.Prefix, next.Separator, next.ChainType));
			Assert.Contains(next.Members, m => m.Name == nameof(Product.Name) && m.ChainType == typeof(string));
			Assert.Contains(next.Members, m => m.Name == "ReviewRows");
			var alias = Assert.Single(next.Members, m => m.Name == "r");
			Assert.Equal(typeof(Review), alias.ChainType);
			Assert.DoesNotContain(next.Members, m => m.Name is "Left" or "Right");
		}

		[Theory]
		[InlineData("Na")]
		[InlineData("r")]
		[InlineData("Price + r")]
		public async Task Complete_WhileANameIsTyped_OffersTheSameList(string prefix)
		{
			var next = await Bound(s => s.CompleteAsync(WithReviews, prefix));

			Assert.Equal(prefix.Split(' ')[^1], next.Partial);
			Assert.Equal(SelectorSeparator.None, next.Separator);
			Assert.Contains(next.Members, m => m.Name == "r");
			Assert.Contains(next.Members, m => m.Name == nameof(Product.Price));
		}

		[Fact]
		public async Task Complete_AfterAnAlias_OffersTheSidesFields_InClientTerms()
		{
			var next = await Bound(s => s.CompleteAsync(WithReviews, "r.St"));

			Assert.Equal(("r", SelectorSeparator.Dot, "St", typeof(Review)), (next.Prefix, next.Separator, next.Partial, next.ChainType));
			Assert.Contains(next.Members, m => m.Name == nameof(Review.Stars));
			Assert.Equal("Category", (await Bound(s => s.CompleteAsync(WithReviews, "Category."))).Prefix);
			Assert.NotEmpty((await Bound(s => s.CompleteAsync(WithReviews, "r.Stars"))).Operators);
			Assert.NotEmpty((await Bound(s => s.CompleteAsync(WithReviews, "Price"))).Operators);
		}

		[Fact]
		public async Task Complete_InFunctionArguments_AsForAnyRow()
		{
			var side = await Bound(s => s.CompleteAsync(WithReviews, "Coalesce(r."));
			Assert.Equal("r", side.Prefix);
			Assert.Contains(side.Members, m => m.Name == nameof(Review.Stars));

			var head = await Bound(s => s.CompleteAsync(WithReviews, "Coalesce("));
			Assert.Equal(typeof(Product), head.Argument!.ScopeType);
			Assert.Contains(head.Members, m => m.Name == "r");

			var element = await Bound(s => s.CompleteAsync(WithReviews, "ReviewRows|Sum("));
			Assert.Equal(typeof(Review), element.Argument!.ScopeType);
			Assert.Contains(element.Members, m => m.Name == nameof(Review.Stars));
			Assert.DoesNotContain(element.Members, m => m.Name == "r");
		}

		[Fact]
		public async Task Complete_Grouped_StartsOnTheGroup_AndAnAggregatesArgumentsOnItsRows()
		{
			var argument = await Bound(s => s.CompleteAsync(WithReviews, "Average(r.", grouped: true));
			Assert.Equal(("r", typeof(Review)), (argument.Prefix, argument.ChainType));
			Assert.Contains(argument.Members, m => m.Name == nameof(Review.Stars));
			Assert.Empty((await Bound(s => s.CompleteAsync(WithReviews, "Average(r."))).Members);

			var rows = await Bound(s => s.CompleteAsync(WithReviews, "Sum(", grouped: true));
			Assert.Equal(typeof(Product), rows.Argument!.ScopeType);
			Assert.Contains(rows.Members, m => m.Name == "r");
			Assert.Contains(rows.Members, m => m.Name == nameof(Product.Price));

			var start = await Bound(s => s.CompleteAsync(WithReviews, "", grouped: true));
			Assert.DoesNotContain(start.Members, m => m.Name is "Left" or "Right");
			Assert.Equal(typeof(IEnumerable<Review>), Assert.Single(start.Members, m => m.Name == "r").ChainType);
			Assert.Equal(typeof(IEnumerable<string>), Assert.Single(start.Members, m => m.Name == nameof(Product.Name)).ChainType);

			var side = await Bound(s => s.CompleteAsync(WithReviews, "r.", grouped: true));
			Assert.Equal(("r", typeof(IEnumerable<Review>)), (side.Prefix, side.ChainType));
			Assert.Contains(side.Members, m => m.Name == nameof(Review.Stars) && m.ChainType == typeof(IEnumerable<int?>));

			var piped = await Bound(s => s.CompleteAsync(WithReviews, "Sum(r.Stars + Price)|", grouped: true));
			Assert.Equal("Sum(r.Stars + Price)", piped.Prefix);
		}

		[Fact]
		public async Task Complete_Grouped_WithoutJoins_IsOnTheSourcesGroup()
		{
			var next = await Bound(s => s.CompleteAsync(new TableDataSource { Source = "Products" }, "Sum(", grouped: true));

			Assert.Equal(typeof(Product), next.Argument!.ScopeType);
			Assert.Equal((await Bound(s => s.Complete(typeof(IGrouping<Linq.GroupByKeys, Product>), "Sum("))).Members.Select(m => m.Name), next.Members.Select(m => m.Name));
		}

		[Fact]
		public async Task CompleteWithInMemory_AddsTheInMemoryFunctions()
		{
			var next = await Bound(s => s.CompleteWithInMemoryAsync(WithReviews, "r.Stars|"));

			Assert.Equal("r.Stars", next.Prefix);
			Assert.Contains(next.Functions, f => f.Text.StartsWith("Previous", StringComparison.Ordinal));
			Assert.DoesNotContain((await Bound(s => s.CompleteAsync(WithReviews, "r.Stars|"))).Functions, f => f.Text.StartsWith("Previous", StringComparison.Ordinal));
		}

		[Fact]
		public async Task Complete_UnderTheMemberFilter()
		{
			var next = await Bound(s => s.CompleteAsync(WithReviews, "r."), Shaper(SelectorPolicy.All.Except(c => c.Type == typeof(Review) && c.Property.Name == nameof(Review.Stars))));

			Assert.DoesNotContain(next.Members, m => m.Name == nameof(Review.Stars));
			Assert.Contains(next.Members, m => m.Name == nameof(Review.Id));
		}

		[Fact]
		public async Task Complete_WithoutJoins_IsTheSourcesTypes()
		{
			var next = await Bound(s => s.CompleteAsync(new TableDataSource { Source = "Products" }, "Category."));

			Assert.Equal(typeof(Category), next.ChainType);
			Assert.Equal((await Bound(s => s.Complete(typeof(Product), "Category."))).Members.Select(m => m.Name), next.Members.Select(m => m.Name));
		}

		[Fact]
		public async Task Complete_ABranch_WithItsOwnDataSource()
		{
			var request = Bind("""
				{ "dataSource": { "union": [{ "dataSource": { "source": "Categories", "join": [{ "relation": "ActiveProducts", "as": "p" }] }, "columns": { "Name": "p.Name" } }] },
				  "columns": ["Name"] }
				""");

			var next = await Bound(s => s.CompleteAsync(request.DataSource!.Union![0].DataSource!, "p."));

			Assert.Equal(typeof(Product), next.ChainType);
		}

		[Fact]
		public async Task Complete_Errors_AreTheRequests_OrAtThePrefix()
		{
			var prefix = await Refused(s => s.CompleteAsync(WithReviews, "r.Nope."));
			Assert.Equal("prefix", prefix.Path);
			Assert.Contains("'Nope'", prefix.Detail);
			Assert.DoesNotContain("Right", prefix.Detail);
			Assert.DoesNotContain("JoinRow", prefix.Detail);

			Assert.Equal("dataSource.join[0].relation",
				(await Refused(s => s.CompleteAsync(new TableDataSource { Source = "Products", Join = [new() { Relation = "Nope", As = "n" }] }, ""))).Path);
			Assert.Equal("dataSource.source", (await Refused(s => s.CompleteAsync(new TableDataSource { Source = "Nope" }, ""))).Path);
			Assert.Equal("dataSource.union", (await Refused(s => s.CompleteAsync(new TableDataSource { Union = [] }, ""))).Path);
			await Assert.ThrowsAsync<InvalidOperationException>(async () => await Shaper().CompleteAsync(WithReviews, ""));
		}

		[Fact]
		public async Task DescribeSource_AddsAnAliasField_PerJoin()
		{
			var description = await Bound(s => s.DescribeSourceAsync(WithReviews));

			Assert.Equal((typeof(Product), "", null), (description.Root, description.From, description.ChainType));
			Assert.Contains(description.Fields, f => f.Selector == nameof(Product.Name) && f.Join is null);
			var alias = Assert.Single(description.Fields, f => f.Join is not null);
			Assert.Equal(("r", "r", JoinKind.Left, typeof(Review)), (alias.Name, alias.Selector, alias.Join, alias.ChainType));
			Assert.Contains(alias.Fields, f => f.Selector == "r.Stars" && f.Sortable);
			Assert.Equal(3, description.Limits.MaxJoins);
		}

		[Fact]
		public async Task DescribeSource_FromAnAlias_DescribesTheSide()
		{
			var side = await Bound(s => s.DescribeSourceAsync(WithReviews, "r"));
			Assert.Equal((typeof(Product), "r", typeof(Review)), (side.Root, side.From, side.ChainType));
			Assert.Contains(side.Fields, f => f.Selector == "r.Stars");

			var stars = await Bound(s => s.DescribeSourceAsync(WithReviews, "r.Stars"));
			Assert.Equal((typeof(int), true), (stars.ChainType, stars.Sortable));

			Assert.Equal(typeof(Category), (await Bound(s => s.DescribeSourceAsync(WithReviews, "Category"))).ChainType);
		}

		[Fact]
		public async Task DescribeSource_AtDepthOne_LeavesTheSidesFieldsForMore()
		{
			var alias = Assert.Single((await Bound(s => s.DescribeSourceAsync(WithReviews, depth: 1))).Fields, f => f.Join is not null);

			Assert.Empty(alias.Fields);
			Assert.True(alias.HasMore);
		}

		[Fact]
		public async Task DescribeSource_AtDepthZero_DescribesTheFieldAlone()
		{
			var side = await Bound(s => s.DescribeSourceAsync(WithReviews, "r", depth: 0));
			Assert.Equal(("r", typeof(Review)), (side.From, side.ChainType));
			Assert.Empty(side.Fields);

			var stars = await Bound(s => s.DescribeSourceAsync(WithReviews, "r.Stars", depth: 0));
			Assert.Equal((typeof(int), true), (stars.ChainType, stars.Sortable));
			Assert.Empty((await Bound(s => s.DescribeSourceAsync(WithReviews, "Category", depth: 0))).Fields);

			Assert.Equal("depth", (await Refused(s => s.DescribeSourceAsync(WithReviews, depth: 0))).Path);
			Assert.Equal("depth", (await Refused(s => s.DescribeSource("Products", depth: 0))).Path);
			Assert.Equal("depth", (await Refused(s => s.DescribeSources(depth: 0))).Path);
			Assert.Equal("depth", (await Refused(s => s.DescribeSources(depth: 6))).Path);
		}

		[Fact]
		public async Task DescribeSource_WithoutJoins_IsTheNamedSources()
			=> Assert.Equal(
				(await Bound(s => s.DescribeSource("Products"))).Fields.Select(f => f.Selector),
				(await Bound(s => s.DescribeSourceAsync(new TableDataSource { Source = "Products" }))).Fields.Select(f => f.Selector));

		[Fact]
		public async Task DescribeSource_Errors_AreTheRequests()
		{
			Assert.Equal("dataSource.join[0].as",
				(await Refused(s => s.DescribeSourceAsync(new TableDataSource { Source = "Products", Join = [new() { Relation = "ReviewRows" }] }))).Path);
			Assert.Equal("dataSource.union", (await Refused(s => s.DescribeSourceAsync(new TableDataSource { Union = [] }))).Path);
			Assert.Equal("from", (await Refused(s => s.DescribeSourceAsync(WithReviews, "r.Nope"))).Path);
		}
	}
}
