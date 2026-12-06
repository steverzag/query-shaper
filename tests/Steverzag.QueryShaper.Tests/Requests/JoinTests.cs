using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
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
			.AddRelationMany("ActiveProducts", to: "Products", (Category c) => c.Id, (Product p) => p.CategoryId)
			.AddRelationOne("Product", to: "Products", (Review r) => r.ProductId, (Product p) => p.Id)
			.AddRelationMany("ReviewRows", to: "Reviews", (Product p) => p.Id, (Review r) => r.ProductId)
			.AddSource("Products", (TestDbContext db) => db.Products.Where(p => p.IsActive))
			.AddSource("AllProducts", (TestDbContext db) => db.Products)
			.AddSource("Categories", (TestDbContext db) => db.Categories)
			.AddSource("Reviews", (TestDbContext db) => db.Reviews);
	}

	public sealed class JoinsWithoutOrdersConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.AddRelationMany("ReviewRows", to: "Reviews", (Product p) => p.Id, (Review r) => r.ProductId)
			.AddSource("Products", (TestDbContext db) => db.Products.Where(p => p.IsActive))
			.AddSource("Categories", (TestDbContext db) => db.Categories)
			.AddSource("Reviews", (TestDbContext db) => db.Reviews);
	}

	/// <summary>Joins in the request (decision 091): relations and navigations joined by alias, one row per match.</summary>
	public class JoinTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Categories: 1 Tools (no parent), 2 Garden (parent Tools).
		// Products: 1 Hammer (Tools), 2 Shovel (Garden), 3 Wrench (Tools, inactive, no reviews), 4 Rake (Garden). "Products" keeps the active ones.
		// Reviews (stars): 1 (5), 2 (4) on Hammer; 3 (3) on Shovel; 4 (4), 5 (4), 6 (2) on Rake.

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static ServiceProvider Provider<TConfiguration>(Action<QueryShaperOptions>? options = null) where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(options).BuildServiceProvider();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? options = null) => Provider<JoinsConfiguration>(options).GetRequiredService<IQueryShaper>();

		private static IQueryShaper Shaper(MemberFilter filter) => Provider<JoinsConfiguration>().GetRequiredService<IQueryShaperFactory>().Create(filter);

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private TablePage Table(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return (shaper ?? Shaper()).WithContext(context).Table(Bind(json));
		}

		private QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.Throws<QueryRequestException>(() => Table(json, shaper));

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		// ---- the rows

		[Fact]
		public void ARelation_GivesARowPerMatch_InKeyOrder()
		{
			var page = Table("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "r.Id", "r.Stars"] }""");

			Assert.Equal([["Hammer", 1, 5], ["Hammer", 2, 4], ["Shovel", 3, 3], ["Rake", 4, 4], ["Rake", 5, 4], ["Rake", 6, 2]], Rows(page));
			Assert.Equal(["Name", "r.Id", "r.Stars"], page.Columns.Select(c => c.Selector));
		}

		[Fact]
		public void ALeftJoin_KeepsARowWithNoMatch_WithTheSideNull()
		{
			var page = Table("""
				{ "source": "AllProducts", "join": [{ "relation": "Reviews", "as": "r", "kind": "left" }],
				  "filters": [{ "field": "Id", "condition": "In", "value": [2, 3] }],
				  "columns": ["Name", "r.Stars"] }
				""");

			Assert.Equal([["Shovel", 3], ["Wrench", null]], Rows(page));
		}

		[Fact]
		public void AnInnerJoin_DropsARowWithNoMatch()
		{
			var page = Table("""{ "source": "AllProducts", "join": [{ "relation": "Reviews", "as": "r" }], "groupBy": ["Name"], "columns": ["Count()"] }""");

			Assert.DoesNotContain(Rows(page), row => Equals(row[0], "Wrench"));
		}

		[Theory]
		[InlineData("inner", new[] { "Garden" })]
		[InlineData("left", new[] { "Tools", "Garden" })]
		public void AReferenceNavigation_Joins(string kind, string[] names)
		{
			var page = Table($$"""{ "source": "Categories", "join": [{ "relation": "Parent", "as": "pc", "kind": "{{kind}}" }], "columns": ["Name", "pc.Name"] }""");

			Assert.Equal(names, Rows(page).Select(r => (string)r[0]!));
			Assert.Equal("Tools", Rows(page).Single(r => Equals(r[0], "Garden"))[1]);
		}

		[Fact]
		public void AOneRelation_Joins_UnderTheTargetsRestriction()
		{
			var page = Table("""
				{ "source": "Reviews", "join": [{ "relation": "Product", "as": "p" }],
				  "filters": [{ "field": "p.Name", "condition": "Equals", "value": "Shovel" }],
				  "columns": ["Id", "p.Name", "Stars"] }
				""");

			Assert.Equal([[3, "Shovel", 3]], Rows(page));
		}

		[Fact]
		public void AJoin_StartsFromAnEarlierAlias()
		{
			var page = Table("""
				{ "source": "Categories",
				  "join": [{ "relation": "ActiveProducts", "as": "p" }, { "relation": "p.ReviewRows", "as": "r" }],
				  "columns": ["Name", "p.Name", "r.Stars"] }
				""");

			Assert.Equal([["Tools", "Hammer", 5], ["Tools", "Hammer", 4], ["Garden", "Shovel", 3], ["Garden", "Rake", 4], ["Garden", "Rake", 4], ["Garden", "Rake", 2]], Rows(page));
		}

		[Fact]
		public void TwoJoinsFromTheSameSide_Multiply()
		{
			var page = Table("""
				{ "source": "Categories",
				  "join": [{ "relation": "ActiveProducts", "as": "a" }, { "relation": "ActiveProducts", "as": "b" }],
				  "groupBy": ["Name"], "columns": ["Count()"] }
				""");

			Assert.Equal([["Garden", 4], ["Tools", 1]], Rows(page));
		}

		[Fact]
		public void SidesWork_InFiltersOrderGroupsAggregatesAndHaving()
		{
			var page = Table("""
				{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }],
				  "groupBy": ["Category.Name"],
				  "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 2 }],
				  "columns": ["Count()", "Sum(r.Stars)", "r.Stars|Max()", "Max(Id)"] }
				""");

			Assert.Equal([["Garden", 4, 13, 4, 4]], Rows(page));
		}

		[Fact]
		public void TheOrder_ComesBeforeTheSidesKeys()
		{
			var page = Table("""
				{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }],
				  "columns": ["r.Stars", "Name", "r.Id"], "order": [{ "column": 0, "direction": "Descending" }] }
				""");

			Assert.Equal([5, 4, 4, 4, 3, 2], Rows(page).Select(r => (int)r[0]!));
			Assert.Equal([1, 2, 4, 5, 3, 6], Rows(page).Select(r => (int)r[2]!));
		}

		[Fact]
		public void AnElementsArguments_AreNotRewritten_ButAGroupsAre()
		{
			var page = Table("""
				{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }],
				  "filters": [{ "field": "r.Stars", "condition": "Equals", "value": 4 }],
				  "columns": ["Name", "ReviewRows|Max(Stars)", "ReviewRows|Sum(Stars + Id)", "r.Stars"] }
				""");

			Assert.Equal([["Hammer", 5, 12, 4], ["Rake", 4, 25, 4], ["Rake", 4, 25, 4]], Rows(page));
		}

		[Fact]
		public void Let_ReadsTheJoinedRows()
		{
			var page = Table("""
				{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }],
				  "let": { "total": "Sum(r.Stars)" }, "columns": ["r.Id", "r.Stars * 100 / :total"] }
				""");

			Assert.Equal([22, 18, 13, 18, 18, 9], Rows(page).Select(r => (int)r[1]!));
		}

		[Fact]
		public void Search_UsesTheSourcesConfiguration_BeforeTheJoin()
		{
			var page = Table("""{ "source": "Products", "search": "rak", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "r.Id"] }""");

			Assert.Equal([["Rake", 4], ["Rake", 5], ["Rake", 6]], Rows(page));
		}

		[Fact]
		public void TheSql_HasAJoin_AndTheTargetsRestriction()
		{
			using var context = Database.CreateContext();
			var sql = Shaper().WithContext(context)
				.QueryTable(Bind("""{ "source": "Reviews", "join": [{ "relation": "Product", "as": "p", "kind": "left" }], "columns": ["Id", "p.Name"] }"""))
				.Rows.ToQueryString();

			Assert.Contains("LEFT JOIN", sql);
			Assert.Contains("\"IsActive\"", sql);
		}

		[Fact]
		public async Task TheEfAddOn_OrdersEachSideByItsPrimaryKey()
		{
			using var context = Database.CreateContext();
			var shaper = Provider<JoinsWithoutOrdersConfiguration>().GetRequiredService<IQueryShaper>().WithContext(context);

			var relation = await shaper.TableAsync(Bind("""{ "source": "Categories", "join": [{ "relation": "Parent", "as": "pc", "kind": "left" }], "columns": ["Name", "pc.Name"] }"""));
			var navigation = await shaper.TableAsync(Bind("""{ "source": "Products", "join": [{ "relation": "Reviews", "as": "r" }], "columns": ["Name", "r.Id"] }"""));
			var target = await shaper.TableAsync(Bind("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "r.Id"] }"""));

			Assert.Equal([["Tools", null], ["Garden", "Tools"]], Rows(relation));
			Assert.Equal([1, 2, 3, 4, 5, 6], Rows(navigation).Select(r => (int)r[1]!));
			Assert.Equal(Rows(navigation), Rows(target));
		}

		[Fact]
		public void ASideWithNoKey_IsA400_ForRowByRowReads_ButGroupsWork()
		{
			var shaper = Provider<JoinsWithoutOrdersConfiguration>().GetRequiredService<IQueryShaper>();

			var ex = Rejected("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "r.Id"] }""", shaper);
			var grouped = Table("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "groupBy": ["Name"], "columns": ["Count()"] }""", shaper);

			Assert.Equal("join[0].relation", ex.Path);
			Assert.Contains("'ReviewRows' has no key", ex.Detail);
			Assert.Equal([["Hammer", 2], ["Rake", 3], ["Shovel", 1]], Rows(grouped));
		}

		[Fact]
		public void Validate_ChecksTheJoins_ButNotTheSidesKeys()
		{
			using var context = Database.CreateContext();
			var shaper = Provider<JoinsWithoutOrdersConfiguration>().GetRequiredService<IQueryShaper>().WithContext(context);

			shaper.Validate(Bind("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "r.Id"] }"""));
			var ex = Assert.Throws<QueryRequestException>(() => shaper.Validate(Bind("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["r.Nope"] }""")));

			Assert.Equal("columns[0]", ex.Path);
		}

		// ---- rules per side

		[Fact]
		public void AHiddenFieldOnASide_IsA400_InTheClientsText()
		{
			var ex = Rejected("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "r.Stars"] }""",
				Shaper(MemberFilter.All.Except(c => c.Type == typeof(Review) && c.Property.Name == nameof(Review.Stars))));

			Assert.Equal("columns[1]", ex.Path);
			Assert.Contains("'Stars' was not found", ex.Detail);
			Assert.Contains("'r.Stars'", ex.Detail);
			Assert.DoesNotContain("Right", ex.Detail);
			Assert.DoesNotContain("Left", ex.Detail);
		}

		[Fact]
		public void AnErrorsPosition_IsInTheClientsText()
		{
			var ex = Rejected("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "Price + r.Nope"] }""");

			Assert.Equal("columns[1]", ex.Path);
			Assert.Equal("Property 'Nope' was not found on type 'Review'. Position 10 in 'Price + r.Nope'.", ex.Detail);
		}

		[Fact]
		public void AFilterThatAllowsOnlyTheModel_StillReadsThePair()
		{
			var page = Table("""{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name", "r.Stars"] }""",
				Shaper(MemberFilter.All.Only((type, _) => type.Namespace == typeof(Product).Namespace)));

			Assert.Equal(6, page.Rows.Count);
		}

		[Fact]
		public void AHiddenNavigation_IsA400AtTheRelation()
		{
			var ex = Rejected("""{ "source": "AllProducts", "join": [{ "relation": "Reviews", "as": "r" }], "columns": ["Name"] }""",
				Shaper(MemberFilter.All.Except(c => c.Property.Name == nameof(Product.Reviews))));

			Assert.Equal("join[0].relation", ex.Path);
			Assert.Contains("'Reviews' was not found", ex.Detail);
		}

		// ---- request errors

		[Theory]
		[InlineData("""[{ "relation": "ReviewRows" }]""", "join[0].as", "needs an alias")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "1r" }]""", "join[0].as", "isn't a valid alias")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "null" }]""", "join[0].as", "isn't a valid alias")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "name" }]""", "join[0].as", "the source's member 'Name'")]
		[InlineData("""[{ "relation": "ReviewRows", "as": "r" }, { "relation": "ReviewRows", "as": "R" }]""", "join[1].as", "already used")]
		[InlineData("""[{ "as": "r" }]""", "join[0].relation", "needs a 'relation'")]
		[InlineData("""[{ "relation": "x.Reviews", "as": "r" }]""", "join[0].relation", "'x' isn't the alias of an earlier join")]
		[InlineData("""[{ "relation": "r.Product", "as": "r" }]""", "join[0].relation", "'r' isn't the alias of an earlier join")]
		[InlineData("""[{ "relation": "Category.Parent", "as": "c" }]""", "join[0].relation", "'Category' isn't the alias")]
		[InlineData("""[{ "relation": "ReviewRows|Count()", "as": "r" }]""", "join[0].relation", "isn't a relation to join")]
		[InlineData("""[{ "relation": "Name", "as": "n" }]""", "join[0].relation", "is a value (string)")]
		[InlineData("""[{ "relation": "Tags", "as": "t" }]""", "join[0].relation", "collection of string values")]
		[InlineData("""[{ "relation": "Nope", "as": "n" }]""", "join[0].relation", "'Nope' was not found")]
		[InlineData("""[null]""", "join[0]", "can't be null")]
		public void AWrongJoin_IsA400AtIt(string join, string path, string message)
		{
			var ex = Rejected($$"""{ "source": "Products", "join": {{join}}, "columns": ["Name"] }""");

			Assert.Equal(path, ex.Path);
			Assert.Contains(message, ex.Detail);
		}

		[Theory]
		[InlineData(1, "join[1]", "at most 1 joins, not 2")]
		[InlineData(0, "join[0]", "doesn't join sources")]
		public void MaxJoins_Caps_AndZeroTurnsJoinsOff(int max, string path, string message)
		{
			var ex = Rejected("""
				{ "source": "Categories",
				  "join": [{ "relation": "ActiveProducts", "as": "p" }, { "relation": "p.ReviewRows", "as": "r" }], "columns": ["Name"] }
				""", Shaper(o => o.MaxJoins = max));

			Assert.Equal(path, ex.Path);
			Assert.Contains(message, ex.Detail);
		}

		[Fact]
		public void ANegativeMaxJoins_FailsWhenTheShaperIsResolved()
			=> Assert.Throws<InvalidOperationException>(() => Shaper(o => o.MaxJoins = -1));

		[Fact]
		public void AJoinNextToAUnion_IsA400()
		{
			var ex = Rejected("""
				{ "union": [{ "source": "Products", "columns": { "Name": "Name" } }],
				  "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": ["Name"] }
				""");

			Assert.Equal("join", ex.Path);
		}

		[Fact]
		public void AJoinOnAnEndpointsOwnSource_IsA400()
		{
			using var context = Database.CreateContext();
			var ex = Assert.Throws<QueryRequestException>(() => Shaper().Table(context.Products,
				Bind("""{ "join": [{ "relation": "Reviews", "as": "r" }], "columns": ["Name"] }""")));

			Assert.Equal("join", ex.Path);
		}

		[Fact]
		public void TheLimits_DescribeMaxJoins()
		{
			using var context = Database.CreateContext();
			Assert.Equal(2, Shaper(o => o.MaxJoins = 2).WithContext(context).DescribeSource("Products").Limits.MaxJoins);
		}

		// ---- unions

		[Fact]
		public void AUnionBranch_Joins_WithItsOwnAliases()
		{
			var page = Table("""
				{ "union": [
				    { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }],
				      "filters": [{ "field": "r.Stars", "condition": "GreaterThanOrEqual", "value": 4 }],
				      "columns": { "Kind": "\"review\"", "Name": "Name", "Stars": "r.Stars" } },
				    { "source": "Categories", "join": [{ "relation": "Parent", "as": "r", "kind": "left" }],
				      "columns": { "Kind": "\"category\"", "Name": "r.Name|Coalesce(Name)", "Stars": null } }
				  ],
				  "columns": ["Kind", "Name", "Stars"] }
				""");

			Assert.Equal([["review", "Hammer", 5L], ["review", "Hammer", 4L], ["review", "Rake", 4L], ["review", "Rake", 4L], ["category", "Tools", null], ["category", "Tools", null]], Rows(page));
		}

		[Fact]
		public void AUnionBranch_Joins_Grouped()
		{
			var page = Table("""
				{ "union": [
				    { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": { "Name": "Name", "Stars": "r.Stars" } }
				  ],
				  "groupBy": ["Name"], "columns": ["Sum(Stars)"] }
				""");

			Assert.Equal([["Hammer", 9L], ["Rake", 10L], ["Shovel", 3L]], Rows(page));
		}

		[Fact]
		public void AUnionBranchsJoinError_IsAtItsPath_InTheClientsText()
		{
			var ex = Rejected("""
				{ "union": [{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }], "columns": { "Stars": "r.Nope" } }],
				  "columns": ["Stars"] }
				""");

			Assert.Equal("union[0].columns.Stars", ex.Path);
			Assert.Contains("'r.Nope'", ex.Detail);
			Assert.DoesNotContain("Right", ex.Detail);
		}

		[Fact]
		public void AUnionBranchsJoin_IsCappedOnItsOwn()
		{
			var ex = Rejected("""
				{ "union": [{ "source": "Categories", "join": [{ "relation": "ActiveProducts", "as": "p" }, { "relation": "p.ReviewRows", "as": "r" }], "columns": { "Name": "Name" } }],
				  "columns": ["Name"] }
				""", Shaper(o => o.MaxJoins = 1));

			Assert.Equal("union[0].join[1]", ex.Path);
		}
	}
}
