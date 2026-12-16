using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed record SplitContext(TestDbContext Sales, TestDbContext Events);

	public sealed class SplitConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Category>([new(nameof(Category.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.Store((SplitContext c) => c, new QueryPreset(), s => s
				.AddSource("Products", c => c.Sales.Products.Where(p => p.IsActive), out var products)
				.AddSource("Categories", c => c.Sales.Categories)
				.AddSource("Reviews", c => c.Events.Reviews, out var reviews)
				.AddRelationMany("Notes", c => c.Events.Reviews, (Product p) => p.Id, r => r.ProductId)
				.AddRelationMany("ActiveProducts", products, (Category c) => c.Id, p => p.CategoryId)
				.AddRelationMany("ReviewRows", reviews, (Product p) => p.Id, r => r.ProductId)
				.AddRelationOne("Product", products, (Review r) => r.ProductId, p => p.Id));
	}

	/// <summary>
	/// Finding R11: relations, joins and unions between sources read from different contexts (as two DbContexts on one
	/// composite context) are a 400 at the part that crosses, from validation as well as from a read.
	/// </summary>
	public class CrossContextTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private IQueryShaper Bound()
			=> new ServiceCollection().AddQueryShaper<SplitConfiguration>(o => o.MaxBlendSides = 4).BuildServiceProvider().GetRequiredService<IQueryShaper>()
				.WithContext(new SplitContext(Database.CreateContext(), Database.CreateContext()));

		private async Task<QueryRequestException> Rejected(string json)
		{
			var read = await Assert.ThrowsAsync<QueryRequestException>(() => Bound().TableAsync(Bind(json)));
			var validated = await Assert.ThrowsAsync<QueryRequestException>(() => Bound().ValidateAsync(Bind(json)));
			Assert.Equal(read.Path, validated.Path);
			Assert.Equal(read.Message, validated.Message);
			return read;
		}

		[Theory]
		[InlineData("""{ "dataSource": { "source": "Products" }, "columns": ["Name", "ReviewRows|Count()"] }""", "columns[1]", "ReviewRows", "Reviews", "Products")]
		[InlineData("""{ "dataSource": { "source": "Reviews" }, "columns": ["Id", "Product.Name"] }""", "columns[1]", "Product", "Products", "Reviews")]
		[InlineData("""{ "dataSource": { "source": "Products" }, "filters": [{ "field": "ReviewRows|Count()", "condition": "GreaterThan", "value": 1 }], "columns": ["Name"] }""", "filters[0].field", "ReviewRows", "Reviews", "Products")]
		public async Task ARelationToAnotherContext_IsA400AtTheField(string json, string path, string relation, string target, string from)
		{
			var ex = await Rejected(json);

			Assert.Equal(path, ex.Path);
			Assert.Contains($"'{relation}' reads the source '{target}' from another context than '{from}'", ex.Message);
			Assert.Contains("blend", ex.Message);
		}

		[Fact]
		public async Task ALambdaTargetInAnotherContext_IsA400_ThatNamesItsRows()
		{
			var ex = await Rejected("""{ "dataSource": { "source": "Products" }, "columns": ["Notes|Count()"] }""");

			Assert.Equal("columns[0]", ex.Path);
			Assert.Contains("'Notes' reads Review rows from another context than 'Products'", ex.Message);
		}

		[Fact]
		public async Task ARelationWithinOneContext_StillWorks()
		{
			var page = await Bound().TableAsync(Bind("""{ "dataSource": { "source": "Categories" }, "columns": ["Name", "ActiveProducts|Count()"] }"""));

			Assert.Equal([["Tools", 1], ["Garden", 2]], page.Rows);
		}

		[Fact]
		public async Task JoiningARelationToAnotherContext_IsA400AtTheJoin()
		{
			var ex = await Rejected("""{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Stars"] }""");

			Assert.Equal("dataSource.join[0].relation", ex.Path);
			Assert.Contains("'ReviewRows' reads the source 'Reviews' from another context than 'Products'", ex.Message);
		}

		[Fact]
		public async Task AUnionAcrossContexts_IsA400AtTheBranchsSource()
		{
			var ex = await Rejected("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" }, "columns": { "Id": "Id" } },
				    { "dataSource": { "source": "Reviews" }, "columns": { "Id": "Id" } } ] },
				  "columns": ["Id"] }
				""");

			Assert.Equal("dataSource.union[1].dataSource.source", ex.Path);
			Assert.Contains("'Reviews' is read from another context than 'Products'", ex.Message);
			Assert.Contains("blend", ex.Message);
		}

		[Fact]
		public async Task AUnionWithinOneContext_StillWorks()
		{
			var page = await Bound().TableAsync(Bind("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } },
				    { "dataSource": { "source": "Categories" }, "columns": { "Name": "Name" } } ] },
				  "groupBy": ["Name"], "columns": ["Count()"] }
				"""));

			Assert.Equal(5, page.Rows.Count);
		}

		[Fact]
		public async Task AUnionAcrossContexts_InABlendSide_IsA400InsideTheSide()
		{
			var ex = await Rejected("""
				{ "dataSource": { "blend": [
				    { "as": "u", "dataSource": { "union": [
				        { "dataSource": { "source": "Products" }, "columns": { "Id": "Id" } },
				        { "dataSource": { "source": "Reviews" }, "columns": { "Id": "Id" } } ] },
				      "columns": { "Id": "Id" } } ] },
				  "columns": ["u.Id"] }
				""");

			Assert.Equal("dataSource.blend[0].dataSource.union[1].dataSource.source", ex.Path);
		}

		[Fact]
		public async Task ABlend_ReadsTheContextsSideBySide()
		{
			var page = await Bound().TableAsync(Bind("""
				{ "dataSource": { "blend": [
				    { "as": "p", "dataSource": { "source": "Products" }, "columns": { "Id": "Id", "Name": "Name" } },
				    { "as": "r", "on": [["p.Id", "r.ProductId"]], "dataSource": { "source": "Reviews" }, "groupBy": ["ProductId"],
				      "columns": { "ProductId": "ProductId", "Reviews": "Count()" } } ] },
				  "columns": ["p.Name", "r.Reviews"], "order": [{ "column": 0 }] }
				"""));

			Assert.Equal([["Hammer", 2L], ["Rake", 3L], ["Shovel", 1L]], page.Rows);
		}

		[Fact]
		public async Task ARelationToAnotherContext_IsStillOffered()
		{
			var next = await Bound().CompleteAsync(new TableDataSource { Source = "Products" }, "Rev");

			Assert.Contains(next.Members, m => m.Name == "ReviewRows");
		}

		[Fact]
		public void ARelationToAnotherContext_IsStillDescribed()
		{
			var description = Bound().DescribeSource("Products");

			var field = Assert.Single(description.Fields, f => f.Name == "ReviewRows");
			Assert.Equal(RelationKind.Many, field.Relation);
		}
	}
}
