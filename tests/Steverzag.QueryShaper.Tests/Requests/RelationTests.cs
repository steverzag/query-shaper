using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class RelationsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Category>([new(nameof(Category.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.Store((TestDbContext db) => db, new QueryPreset(), s => s
				.AddSource("Products", db => db.Products.Where(p => p.IsActive), out var products)
				.AddSource("Categories", db => db.Categories, out var categories)
				.AddSource("Reviews", db => db.Reviews, out var reviews)
				.AddRelationMany("ActiveProducts", products, (Category c) => c.Id, p => p.CategoryId)
				.AddRelationOne("ParentCategory", categories, (Category c) => c.ParentId, p => p.Id)
				.AddRelationOne("Product", products, (Review r) => r.ProductId, p => p.Id)
				.AddRelationMany("ReviewRows", reviews, (Product p) => p.Id, r => r.ProductId))
			.Store((OtherContext other) => other, new QueryPreset(), s => s
				.AddSource("Elsewhere", other => Array.Empty<Review>().AsQueryable()));
	}

	public sealed class ClashingRelationConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.Store((TestDbContext db) => db, new QueryPreset(), s => s.AddRelationMany("reviews", db => db.Reviews, (Product p) => p.Id, r => r.ProductId));
	}

	public sealed class DuplicateRelationConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.Store((TestDbContext db) => db, new QueryPreset(), s => s
				.AddRelationMany("ReviewRows", db => db.Reviews, (Product p) => p.Id, r => r.ProductId)
				.AddRelationMany("REVIEWROWS", db => db.Reviews, (Product p) => p.Id, r => r.ProductId));
	}

	public sealed class MismatchedKeysConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.Store((TestDbContext db) => db, new QueryPreset(), s => s.AddRelationMany("ReviewRows", db => db.Reviews, (Product p) => p.Code, r => r.ProductId));
	}

	/// <summary>
	/// Relations between named sources (decision 090): declared on the configuration, offered as members on a shaper bound
	/// with <c>WithContext</c>, with the related source's row restrictions.
	/// </summary>
	public class RelationTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Categories: 1 Tools (no parent), 2 Garden (parent Tools).
		// Products: 1 Hammer (Tools), 2 Shovel (Garden), 3 Wrench (Tools, inactive), 4 Rake (Garden). Source "Products" keeps the active ones.
		// Reviews: 1, 2 on Hammer; 3 on Shovel; 4, 5, 6 on Rake.

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static ServiceProvider Provider(Action<QueryShaperOptions>? options = null)
			=> new ServiceCollection().AddQueryShaper<RelationsConfiguration>(options).BuildServiceProvider();

		private static IQueryShaper Shaper() => Provider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private async Task<TablePage> Table(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return await (shaper ?? Shaper()).WithContext(context).TableAsync(Bind(json));
		}

		private Task<QueryRequestException> Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Table(json, shaper));

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		[Fact]
		public async Task AManyRelation_IsACollection_WithTheTargetsRowRestrictions()
		{
			var page = await Table("""{ "dataSource": { "source": "Categories" }, "columns": ["Name", "ActiveProducts|Count()", "ActiveProducts|Max(Name)"] }""");

			Assert.Equal([["Tools", 1, "Hammer"], ["Garden", 2, "Shovel"]], Rows(page));
		}

		[Fact]
		public async Task AOneRelation_ReadsLikeANavigation_AndIsNullWithNoMatch()
		{
			var page = await Table("""{ "dataSource": { "source": "Categories" }, "columns": ["Name", "ParentCategory.Name", "ParentCategory.Id"] }""");

			Assert.Equal([["Tools", null, null], ["Garden", "Tools", 1]], Rows(page));
		}

		[Fact]
		public async Task ARelation_FiltersAndOrders()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products" },
				  "filters": [{ "field": "ReviewRows|Count()", "condition": "GreaterThan", "value": 1 }],
				  "columns": ["Name", "ReviewRows|Average(Stars)"],
				  "order": [{ "column": 1 }] }
				""");

			Assert.Equal([["Rake", 10.0 / 3], ["Hammer", 4.5]], Rows(page));
		}

		[Fact]
		public async Task ARelation_WorksInAnAggregate_AndInHaving()
		{
			var page = await Table("""
				{ "dataSource": { "source": "Products" },
				  "groupBy": ["Category.Name"],
				  "having": [{ "field": "Sum(ReviewRows|Count())", "condition": "GreaterThan", "value": 2 }],
				  "columns": ["Sum(ReviewRows|Count())", "Max(ReviewRows|Max(Stars))"] }
				""");

			Assert.Equal([["Garden", 4, 4]], Rows(page));
		}

		[Fact]
		public async Task ARelation_WorksInLet()
		{
			var page = await Table("""{ "dataSource": { "source": "Products" }, "let": { "total": "Sum(ReviewRows|Count())" }, "columns": ["Name", "ReviewRows|Count() * 100 / :total"] }""");

			Assert.Equal([["Hammer", 33], ["Shovel", 16], ["Rake", 50]], Rows(page));
		}

		[Fact]
		public async Task ARelation_WorksInUnionBranches()
		{
			var page = await Table("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Categories" }, "columns": { "N": "ActiveProducts|Count()" } },
				    { "dataSource": { "source": "Products" }, "columns": { "N": "ReviewRows|Count()" },
				      "filters": [{ "field": "ReviewRows|Count()", "condition": "GreaterThan", "value": 1 }] } ] },
				  "groupBy": ["N"], "columns": ["Count()"] }
				""");

			Assert.Equal([[1L, 1], [2L, 2], [3L, 1]], Rows(page));
		}

		[Fact]
		public async Task AOneRelation_GroupsRows()
		{
			var page = await Table("""{ "dataSource": { "source": "Reviews" }, "groupBy": ["Product.Name"], "columns": ["Count()", "Sum(Stars)"], "order": [{ "column": 0 }] }""");

			Assert.Equal([["Hammer", 2, 9], ["Rake", 3, 10], ["Shovel", 1, 3]], Rows(page));
		}

		[Fact]
		public async Task Relations_Chain_AcrossSources()
		{
			var page = await Table("""{ "dataSource": { "source": "Reviews" }, "columns": ["Id", "Product.ReviewRows|Count()"] }""");

			Assert.Equal([[1, 2], [2, 2], [3, 1], [4, 3], [5, 3], [6, 3]], Rows(page));
		}

		[Fact]
		public async Task ARelation_IsBuiltAsACorrelatedSubquery()
		{
			using var context = Database.CreateContext();
			var query = await Shaper().WithContext(context).QueryTableAsync(Bind("""{ "dataSource": { "source": "Categories" }, "columns": ["ActiveProducts|Count()"] }"""));

			var sql = query.Rows.ToQueryString();

			Assert.Contains("\"IsActive\"", sql);
			Assert.Contains("\"CategoryId\" = \"c\".\"Id\"", sql);
		}

		[Fact]
		public async Task ARelationPastTheDepth_IsA400AtTheField()
		{
			var shaper = Provider(o => o.MaxRelationDepth = 1).GetRequiredService<IQueryShaper>();

			var ex = await Rejected("""{ "dataSource": { "source": "Reviews" }, "columns": ["Id", "Product.ReviewRows|Count()"] }""", shaper);

			Assert.Equal("columns[1]", ex.Path);
			Assert.Contains("'ReviewRows' is nested 2 members deep; at most 1 can be nested in one selector.", ex.Detail);
		}

		[Fact]
		public void AnUnboundShaper_HasNoRelations()
		{
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => Shaper().InStore<TestDbContext>().Filter(context.Categories, [new ConditionNode { Field = "ActiveProducts|Count()", Condition = FilterCondition.GreaterThan, Value = 0 }]));

			Assert.Contains("'ActiveProducts' was not found", ex.Detail);
		}

		[Fact]
		public async Task ADirectRead_GetsTheRelations_OfTheStoreOnTheBoundContext()
		{
			using var context = Database.CreateContext();
			var request = new TableRequest { Columns = ["Name", "ActiveProducts|Count()"] };

			Assert.Equal([["Tools", 1], ["Garden", 2]], Rows(await Shaper().WithContext(context).TableAsync(context.Categories, request)));
			Assert.Equal([["Tools", 1], ["Garden", 2]], Rows(await Shaper().InStore<TestDbContext>().WithContext(context).TableAsync(context.Categories, request)));
			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().InStore<TestDbContext>().TableAsync(context.Categories, request));
			Assert.Contains("'ActiveProducts' was not found", ex.Detail);
		}

		public sealed class PrivateTargetsConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
				.Store((TestDbContext db) => db, new QueryPreset(), s => s
					.AddSource("Products", db => db.Products.Where(p => p.IsActive))
					.AddRelationMany("GoodReviews", db => db.Reviews.Where(r => r.Stars >= 4), (Product p) => p.Id, r => r.ProductId)
					.AddRelationOne("Shelf", db => db.Categories, (Product p) => p.CategoryId, c => c.Id)
					.AddRelationMany("Stock", db => db.Products, (Category c) => c.Id, p => p.CategoryId));
		}

		[Fact]
		public async Task ALambdaTarget_IsReadWithItsOwnRestrictions_AndIsntASource()
		{
			var shaper = new ServiceCollection().AddQueryShaper<PrivateTargetsConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

			Assert.Equal([["Hammer", 2, "Tools"], ["Shovel", 0, "Garden"], ["Rake", 2, "Garden"]],
				Rows(await Table("""{ "dataSource": { "source": "Products" }, "columns": ["Name", "GoodReviews|Count()", "Shelf.Name"] }""", shaper)));
			Assert.Equal([["Hammer", 2], ["Shovel", 2], ["Rake", 2]],
				Rows(await Table("""{ "dataSource": { "source": "Products" }, "columns": ["Name", "Shelf.Stock|Count()"] }""", shaper)));
			Assert.Equal(["Products"], shaper.DescribeSources(depth: 1).Select(s => s.Name));
		}

		[Fact]
		public async Task ALambdaTarget_Joins()
		{
			var shaper = new ServiceCollection().AddQueryShaper<PrivateTargetsConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

			var page = await Table("""{ "dataSource": { "source": "Products", "join": [{ "relation": "Shelf", "as": "c" }] }, "columns": ["Name", "c.Name"] }""", shaper);

			Assert.Equal([["Hammer", "Tools"], ["Shovel", "Garden"], ["Rake", "Garden"]], Rows(page));
		}

		public sealed class NullTargetConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.Store((TestDbContext db) => db, new QueryPreset(), s => s
					.AddSource("Products", db => db.Products)
					.AddRelationMany("Nothing", IQueryable<Review> (db) => null!, (Product p) => p.Id, r => r.ProductId));
		}

		[Fact]
		public async Task ALambdaTargetThatReturnsNull_SaysWhichRelation()
		{
			var shaper = new ServiceCollection().AddQueryShaper<NullTargetConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

			var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Table("""{ "dataSource": { "source": "Products" }, "columns": ["Nothing|Count()"] }""", shaper));

			Assert.Equal("The target of the relation 'Nothing' on Product returned null.", ex.Message);
		}

		public sealed class OtherStoresHandleConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
			{
				SourceHandle<TestDbContext, Review> reviews = null!;
				builder
					.Store("Main", (TestDbContext db) => db, new QueryPreset(), s => s.AddSource("Reviews", db => db.Reviews, out reviews))
					.Store("Replica", (TestDbContext db) => db, new QueryPreset(), s => s.AddRelationMany("ReviewRows", reviews, (Product p) => p.Id, r => r.ProductId));
			}
		}

		[Fact]
		public void AHandleOfAnotherStore_FailsAtRegistration()
		{
			var ex = Assert.Throws<ArgumentException>(() => new ServiceCollection().AddQueryShaper<OtherStoresHandleConfiguration>());

			Assert.StartsWith("The relation 'ReviewRows' on Product is in the store 'Replica' and targets the source 'Reviews' of the store 'Main'.", ex.Message);
		}

		public sealed class SameNameInTwoStoresConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
				.Store("All", (TestDbContext db) => db, new QueryPreset(), s => s
					.AddSource("Products", db => db.Products)
					.AddRelationMany("Ratings", db => db.Reviews, (Product p) => p.Id, r => r.ProductId))
				.Store("Top", (TestDbContext db) => db, new QueryPreset(), s => s
					.AddSource("TopProducts", db => db.Products)
					.AddRelationMany("Ratings", db => db.Reviews.Where(r => r.Stars == 5), (Product p) => p.Id, r => r.ProductId));
		}

		[Fact]
		public async Task ARelation_BelongsToItsStore_SoNamesCanRepeatAcrossStores()
		{
			var shaper = new ServiceCollection().AddQueryShaper<SameNameInTwoStoresConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

			Assert.Equal([[2], [1], [0], [3]], Rows(await Table("""{ "dataSource": { "source": "Products" }, "columns": ["Ratings|Count()"] }""", shaper)));
			Assert.Equal([[1], [0], [0], [0]], Rows(await Table("""{ "dataSource": { "source": "TopProducts" }, "columns": ["Ratings|Count()"] }""", shaper)));
		}

		[Fact]
		public async Task TheMemberFilter_HidesARelation_ByName()
		{
			var shaper = Provider().GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Except(c => c.Property.Name == "ActiveProducts"));

			var ex = await Rejected("""{ "dataSource": { "source": "Categories" }, "columns": ["ActiveProducts|Count()"] }""", shaper);

			Assert.Contains("'ActiveProducts' was not found", ex.Detail);
			Assert.Equal([["Tools"]], Rows(await Table("""{ "dataSource": { "source": "Categories" }, "filters": [{ "field": "Id", "condition": "Equals", "value": 2 }], "columns": ["ParentCategory.Name"] }""", shaper)));
		}

		[Fact]
		public void Descriptions_MarkRelations_OnABoundShaperOnly()
		{
			using var context = Database.CreateContext();

			var bound = Shaper().WithContext(context).DescribeSource("Categories");
			var unbound = Shaper().InStore<TestDbContext>().DescribeFields<Category>();

			Assert.Equal(RelationKind.Many, Assert.Single(bound.Fields, f => f.Name == "ActiveProducts").Relation);
			Assert.Equal(RelationKind.One, Assert.Single(bound.Fields, f => f.Name == "ParentCategory").Relation);
			var product = Assert.Single(Shaper().WithContext(context).DescribeSource("Reviews").Fields, f => f.Name == "Product");
			Assert.Equal(RelationKind.One, product.Relation);
			Assert.Contains(product.Fields, f => f.Name == "Name" && f.Relation is null);
			Assert.Contains(product.Fields, f => f.Name == "ReviewRows" && f.Relation == RelationKind.Many && f.Selector == "Product.ReviewRows");
			Assert.Null(Assert.Single(bound.Fields, f => f.Name == "Name").Relation);
			Assert.DoesNotContain(unbound.Fields, f => f.Name == "ActiveProducts");
			Assert.Equal(3, bound.Limits.MaxRelationDepth);
		}

		[Fact]
		public void Complete_OffersRelations_OnABoundShaperOnly()
		{
			using var context = Database.CreateContext();

			Assert.Contains(Shaper().WithContext(context).Complete<Category>("").Members, m => m.Name == "ActiveProducts");
			Assert.DoesNotContain(Shaper().InStore<TestDbContext>().Complete<Category>("").Members, m => m.Name == "ActiveProducts");
		}

		[Fact]
		public async Task BindingTwice_Works()
		{
			using var context = Database.CreateContext();

			var shaper = Shaper().WithContext(context).WithContext(context);

			Assert.Equal([[1], [2]], Rows(await shaper.TableAsync(Bind("""{ "dataSource": { "source": "Categories" }, "columns": ["ActiveProducts|Count()"] }"""))));
		}

		[Fact]
		public void ANameThatIsAProperty_FailsAtRegistration()
		{
			var ex = Assert.Throws<ArgumentException>(() => new ServiceCollection().AddQueryShaper<ClashingRelationConfiguration>());

			Assert.StartsWith("'Product' already has a property 'Reviews'.", ex.Message);
		}

		[Fact]
		public void ADuplicateName_FailsAtRegistration()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddQueryShaper<DuplicateRelationConfiguration>());

			Assert.Equal("A relation named 'ReviewRows' is already declared on Product; names are compared ignoring case.", ex.Message);
		}

		[Fact]
		public void KeysOfDifferentTypes_FailAtRegistration()
		{
			var ex = Assert.Throws<ArgumentException>(() => new ServiceCollection().AddQueryShaper<MismatchedKeysConfiguration>());

			Assert.StartsWith("The relation 'ReviewRows' on Product has keys of different types: Guid and int.", ex.Message);
		}

		[Fact]
		public void MaxRelationDepth_MustBeAtLeastOne()
		{
			Assert.Throws<InvalidOperationException>(() => Provider(o => o.MaxRelationDepth = 0).GetRequiredService<IQueryShaper>());
		}
	}
}
