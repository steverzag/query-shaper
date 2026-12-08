using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class AsyncSourcesConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.AddRelationMany("ReviewRows", to: "Reviews", (Product p) => p.Id, (Review r) => r.ProductId)
			.AddSource("Garden", async (TestDbContext db, CancellationToken ct) =>
			{
				var ids = await db.Categories.Where(c => c.Name == "Garden").Select(c => c.Id).ToListAsync(ct);
				return db.Products.Where(p => ids.Contains(p.CategoryId));
			})
			.AddSource("Products", (TestDbContext db) => db.Products.Where(p => p.IsActive))
			.AddSource("Reviews", (TestDbContext db) => db.Reviews);
	}

	public sealed class SplitAsyncConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.AddRelationMany("ReviewRows", to: "Reviews", (Product p) => p.Id, (Review r) => r.ProductId)
			.AddSource("Products", async (SplitContext c, CancellationToken ct) =>
			{
				await Task.Yield();
				return c.Sales.Products.Where(p => p.IsActive);
			})
			.AddSource("Reviews", (SplitContext c) => c.Events.Reviews);
	}

	public sealed class AsyncRelationTargetConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddRelationOne("Product", to: "Garden", (Review r) => r.ProductId, (Product p) => p.Id)
			.AddSource("Garden", (TestDbContext db, CancellationToken _) => new ValueTask<IQueryable<Product>>(db.Products))
			.AddSource("Reviews", (TestDbContext db) => db.Reviews);
	}

	/// <summary>Shapely Lens finding R17: a source whose factory awaits, read through the async entry points.</summary>
	public class AsyncSourceTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Products: 1 Hammer (Tools), 2 Shovel (Garden), 3 Wrench (Tools, inactive), 4 Rake (Garden). Reviews: Hammer 2, Shovel 1, Rake 3.
		// "Garden" reads the Garden category's id first, then its products: Shovel and Rake.

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static IQueryShaper Shaper<TConfiguration>() where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private IQueryShaper Bound() => Shaper<AsyncSourcesConfiguration>().WithContext(Database.CreateContext());

		[Fact]
		public async Task TableAsync_AwaitsTheFactory_AndReadsTheSource()
		{
			var page = await Bound().TableAsync(Bind("""{ "dataSource": { "source": "Garden" }, "columns": ["Name", "ReviewRows|Count()"] }"""));

			Assert.Equal([["Shovel", 1], ["Rake", 3]], page.Rows);
		}

		[Fact]
		public async Task ValidateAsync_AndQueryTableAsync_AcceptIt()
		{
			var shaper = Bound();
			await shaper.ValidateAsync(Bind("""{ "dataSource": { "source": "Garden" }, "columns": ["Name"] }"""));
			var bad = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind("""{ "dataSource": { "source": "Garden" }, "columns": ["Nope"] }""")));
			Assert.Equal("columns[0]", bad.Path);

			var query = await shaper.QueryTableAsync(Bind("""{ "dataSource": { "source": "Garden" }, "columns": ["Name"] }"""));
			Assert.Equal(2, query.Rows.Cast<object>().Count());
		}

		[Fact]
		public async Task AUnionBranch_CanBeAnAsyncSource()
		{
			var page = await Bound().TableAsync(Bind("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Garden" }, "columns": { "Name": "Name" } },
				    { "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } } ] },
				  "groupBy": ["Name"], "columns": ["Count()"] }
				"""));

			Assert.Equal([["Hammer", 1], ["Rake", 2], ["Shovel", 2]], page.Rows);
		}

		[Fact]
		public async Task ABlendSide_CanBeAnAsyncSource()
		{
			var page = await Bound().TableAsync(Bind("""
				{ "dataSource": { "blend": [
				    { "as": "g", "dataSource": { "source": "Garden" }, "columns": { "Name": "Name" } },
				    { "as": "p", "on": [["g.Name", "p.Name"]], "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } } ] },
				  "columns": ["g.Name", "p.Name"] }
				"""));

			Assert.Equal([["Shovel", "Shovel"], ["Rake", "Rake"]], page.Rows);
		}

		[Fact]
		public async Task CursorTableAsync_ReadsIt()
		{
			var page = await Bound().CursorTableAsync(Bind("""{ "dataSource": { "source": "Garden" }, "columns": ["Name"], "page": { "size": 1 } }"""));

			Assert.Equal([["Shovel"]], page.Rows);
			Assert.True(page.HasMore);
		}

		[Fact]
		public async Task Describing_NeedsOnlyItsType_AndWithJoins_TheAsyncForm()
		{
			var shaper = Bound();
			Assert.Contains(shaper.DescribeSource("Garden").Fields, f => f.Name == nameof(Product.Name));

			var withJoin = new TableDataSource { Source = "Garden", Join = [new() { Relation = "ReviewRows", As = "r" }] };
			Assert.Contains((await shaper.DescribeSourceAsync(withJoin)).Fields, f => f.Name == "r");
			Assert.Contains((await shaper.CompleteAsync(withJoin, "r.")).Members, m => m.Name == nameof(Review.Stars));
			Assert.Throws<InvalidOperationException>(() => shaper.DescribeSource(withJoin));
		}

		[Fact]
		public void TheSyncForms_ThrowForIt()
		{
			var shaper = Bound();
			var request = Bind("""{ "dataSource": { "source": "Garden" }, "columns": ["Name"] }""");

			var table = Assert.Throws<InvalidOperationException>(() => shaper.Table(request));
			Assert.Contains("asynchronous factory", table.Message);
			Assert.Throws<InvalidOperationException>(() => shaper.QueryCursorTable(request));
			Assert.Throws<InvalidOperationException>(() => shaper.Validate(request));
		}

		[Fact]
		public async Task ARelationAcrossContexts_FromAnAsyncSource_IsStillA400()
		{
			var shaper = Shaper<SplitAsyncConfiguration>().WithContext(new SplitContext(Database.CreateContext(), Database.CreateContext()));

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.TableAsync(Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Name", "ReviewRows|Count()"] }""")));

			Assert.Equal("columns[1]", ex.Path);
			Assert.Contains("'ReviewRows' reads the source 'Reviews' from another context than 'Products'", ex.Message);
		}

		[Fact]
		public void ARelationCantTargetAnAsyncSource()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => Shaper<AsyncRelationTargetConfiguration>());

			Assert.Contains("targets the source 'Garden', whose factory is asynchronous", ex.Message);
		}
	}
}
