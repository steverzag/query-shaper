using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	internal static class StorePresets
	{
		// Hides Sqrt and can't sort decimals.
		public static readonly QueryPreset Strict = new()
		{
			Policy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "Sqrt"),
			UnsortableTypes = new HashSet<Type> { typeof(decimal) },
		};

		// Round gives its value plus 1000.
		public static readonly QueryPreset Shifted = new()
		{
			Policy = SelectorPolicy.All.RewriteBuiltIn("Round", type => type == typeof(decimal), e => Expression.Add(e, Expression.Constant(1000m))),
		};
	}

	public sealed class StoresConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.AddRelationOne("ReviewedProduct", to: "StrictProducts", (Review r) => r.ProductId, (Product p) => p.Id)
			.AddRelationMany("StrictReviews", to: "StrictReviews", (Product p) => p.Id, (Review r) => r.ProductId)
			.AddSource("Products", (TestDbContext db) => db.Products)
			.Store("Strict", StorePresets.Strict, s => s
				.AddSource("StrictProducts", (TestDbContext db) => db.Products)
				.AddSource("StrictReviews", (TestDbContext db) => db.Reviews))
			.Store("Shifted", StorePresets.Shifted, s => s
				.AddSource("ShiftedProducts", (TestDbContext db) => db.Products))
			.Store("Plain", null, s => s
				.AddSource("PlainProducts", (TestDbContext db) => db.Products));
	}

	public sealed class AccentStoreConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureSearch<Product>([nameof(Product.Name)], caseSensitive: false, ignoreAccents: true)
			.Store("NoFold", new QueryPreset { FoldAccents = null }, s => s
				.AddSource("Reviews", (TestDbContext db) => db.Reviews));
	}

	public sealed class AccentStoreWithProductsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureSearch<Product>([nameof(Product.Name)], caseSensitive: false, ignoreAccents: true)
			.Store("NoFold", new QueryPreset { FoldAccents = null }, s => s
				.AddSource("Products", (TestDbContext db) => db.Products));
	}

	public sealed class StartedStoreConfiguration : QueryShaperConfiguration
	{
		public static readonly QueryPreset Preset = new QueryPreset().AtStartup((services, preset) =>
			preset with { UnsortableTypes = new HashSet<Type> { services.GetRequiredService<UnsortableMarker>().Type } });

		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.Store("Started", Preset, s => s.AddSource("Products", (TestDbContext db) => db.Products));
	}

	public sealed record UnsortableMarker(Type Type);

	public sealed class TwoStoresNamedAlikeConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.Store("Sales", null, _ => { })
			.Store("sales", null, _ => { });
	}

	/// <summary>Decision 099.3–5: stores group the sources one engine reads, each under its own preset.</summary>
	public class StoreTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		[Fact]
		public void ASourceInNoStore_WithNoAppPreset_StopsTheShaper()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => Shaper<OutsideConfiguration>(o => o.QueryPreset = null));

			Assert.Contains("The source 'Refunds' is in no store", ex.Message);
		}

		[Fact]
		public void AStoreWithNoPreset_WithNoAppPreset_StopsTheShaper()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => Shaper(o => o.QueryPreset = null));

			Assert.Contains("The store 'Plain' has no preset", ex.Message);
		}

		[Fact]
		public void ASourceInNoStore_RunsUnderTheAppPreset()
		{
			Assert.NotNull(Shaper<OutsideConfiguration>(o => o.QueryPreset = StorePresets.Strict));
		}

		public sealed class OutsideConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
				.Store("Sales", StorePresets.Strict, s => s.AddSource("Products", (TestDbContext db) => db.Products))
				.AddSource("Refunds", (TestDbContext db) => db.Products);
		}

		private static IQueryShaper Shaper<TConfiguration>(Action<QueryShaperOptions> configure) where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<StoresConfiguration>(o => { o.MaxBlendSides = 4; o.QueryPreset = new QueryPreset(); configure?.Invoke(o); }).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private async Task<TablePage> Table(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return await (shaper ?? Shaper()).WithContext(context).TableAsync(Bind(json));
		}

		private Task<QueryRequestException> Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Table(json, shaper));

		private static string Columns(string source, params string[] columns)
			=> $$"""{ "dataSource": { "source": "{{source}}" }, "columns": [{{string.Join(", ", columns.Select(c => JsonSerializer.Serialize(c)))}}] }""";

		// ---- the store's preset

		[Fact]
		public async Task AStoresPreset_ChecksItsSources()
		{
			var ex = await Rejected(Columns("StrictProducts", "Score|Sqrt()"));

			Assert.Equal("columns[0]", ex.Path);
			Assert.Contains("'Sqrt' isn't available", ex.Detail);
		}

		[Fact]
		public async Task AStoresPreset_LeavesOtherSourcesAlone()
		{
			Assert.NotEmpty((await Table(Columns("Products", "Score|Sqrt()"))).Rows);
			Assert.NotEmpty((await Table(Columns("PlainProducts", "Score|Sqrt()"))).Rows);
		}

		[Fact]
		public async Task AStoresUnsortableTypes_ApplyToItsSources()
		{
			const string order = """, "order": [{ "column": 0 }] }""";
			var ex = await Rejected(Columns("StrictProducts", "Price")[..^2] + order);

			Assert.Equal("order[0].column", ex.Path);
			Assert.NotEmpty((await Table(Columns("Products", "Price")[..^2] + order)).Rows);
		}

		[Fact]
		public async Task AStoresVersions_ApplyToItsSources_Only()
		{
			var shifted = await Table(Columns("ShiftedProducts", "Price|Round()"));
			var plain = await Table(Columns("Products", "Price|Round()"));

			Assert.Equal(plain.Rows.Select(r => (decimal)r[0]! + 1000m), shifted.Rows.Select(r => (decimal)r[0]!));
		}

		[Fact]
		public async Task TheShapersPreset_AppliesOutsideStores_Only()
		{
			var shaper = Shaper(o => o.QueryPreset = StorePresets.Strict);

			await Rejected(Columns("Products", "Score|Sqrt()"), shaper);
			Assert.NotEmpty((await Table(Columns("PlainProducts", "Score|Sqrt()"), shaper)).Rows);
		}

		[Fact]
		public async Task TheAppsRules_ApplyInEveryStore()
		{
			var shaper = Shaper(o => o.SelectorPolicy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "Exp"));

			foreach (var source in new[] { "Products", "StrictProducts", "ShiftedProducts", "PlainProducts" })
				await Rejected(Columns(source, "Score|Exp()"), shaper);
		}

		[Fact]
		public async Task AFactorysPolicy_AppliesInAStore_WithItsPreset()
		{
			var shaper = new ServiceCollection().AddQueryShaper<StoresConfiguration>(o => o.QueryPreset = new QueryPreset()).BuildServiceProvider()
				.GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Hide<Product>(p => p.Score));

			Assert.Contains("'Score'", (await Rejected(Columns("ShiftedProducts", "Score"), shaper)).Detail);
			Assert.All((await Table(Columns("ShiftedProducts", "Price|Round()"), shaper)).Rows, row => Assert.True((decimal)row[0]! >= 1000m));
		}

		// ---- one store per query

		[Fact]
		public async Task AUnion_InOneStore_UsesItsPreset()
		{
			var ex = await Rejected("""
				{ "dataSource": { "union": [{ "dataSource": { "source": "StrictProducts" }, "columns": { "S": "Score|Sqrt()" } },
				                            { "dataSource": { "source": "StrictProducts" }, "columns": { "S": "Score" } }] },
				  "columns": ["S"] }
				""");

			Assert.StartsWith("dataSource.union[0]", ex.Path);
			Assert.Contains("'Sqrt' isn't available", ex.Detail);
		}

		[Theory]
		[InlineData("StrictProducts", "ShiftedProducts", "'ShiftedProducts' is in the store 'Shifted', and 'StrictProducts' in the store 'Strict'")]
		[InlineData("Products", "PlainProducts", "'PlainProducts' is in the store 'Plain', and 'Products' in no store")]
		public async Task AUnion_AcrossStores_IsA400(string first, string second, string detail)
		{
			var ex = await Rejected($$"""
				{ "dataSource": { "union": [{ "dataSource": { "source": "{{first}}" }, "columns": { "N": "Name" } },
				                            { "dataSource": { "source": "{{second}}" }, "columns": { "N": "Name" } }] },
				  "columns": ["N"] }
				""");

			Assert.Equal("dataSource.union[1].dataSource.source", ex.Path);
			Assert.StartsWith(detail, ex.Detail);
			Assert.Contains("a union reads one store", ex.Detail);
		}

		[Fact]
		public async Task ARelation_InTheStore_Joins()
		{
			var page = await Table("""{ "dataSource": { "source": "StrictProducts", "join": [{ "relation": "StrictReviews", "as": "r" }] }, "columns": ["r.Id"] }""");

			Assert.NotEmpty(page.Rows);
		}

		[Fact]
		public async Task ARelation_ToAnotherStore_IsA400()
		{
			var ex = await Rejected("""{ "dataSource": { "source": "ShiftedProducts", "join": [{ "relation": "StrictReviews", "as": "r" }] }, "columns": ["Name"] }""");

			Assert.Equal("dataSource.join[0].relation", ex.Path);
			Assert.Contains("in the store 'Strict', and a query reads one store ('Shifted')", ex.Detail);
		}

		[Fact]
		public async Task ARelation_ToAnotherStore_IsA400_InAColumnToo()
		{
			var ex = await Rejected(Columns("ShiftedProducts", "StrictReviews|Count()"));

			Assert.Equal("columns[0]", ex.Path);
			Assert.Contains("a query reads one store", ex.Detail);
		}

		[Fact]
		public async Task ABlend_ReadsEachSideUnderItsOwnStore()
		{
			var ok = await Table("""
				{ "dataSource": { "blend": [
					{ "as": "a", "dataSource": { "source": "ShiftedProducts" }, "columns": { "Id": "Id", "R": "Price|Round()" } },
					{ "as": "b", "kind": "inner", "on": [["a.Id", "b.Id"]], "dataSource": { "source": "PlainProducts" }, "columns": { "Id": "Id", "S": "Score|Sqrt()" } }] },
				  "columns": ["a.R", "b.S"] }
				""");
			Assert.All(ok.Rows, row => Assert.True((decimal)row[0]! >= 1000m));

			var ex = await Rejected("""
				{ "dataSource": { "blend": [
					{ "as": "a", "dataSource": { "source": "PlainProducts" }, "columns": { "Id": "Id" } },
					{ "as": "b", "kind": "inner", "on": [["a.Id", "b.Id"]], "dataSource": { "source": "StrictProducts" }, "columns": { "Id": "Id", "S": "Score|Sqrt()" } }] },
				  "columns": ["b.S"] }
				""");
			Assert.StartsWith("dataSource.blend[1]", ex.Path);
		}

		// ---- describing and completing

		[Fact]
		public void TheDescriptions_NameTheStore_AndFollowItsPreset()
		{
			var sources = Shaper().DescribeSources(depth: 1).ToDictionary(s => s.Name);

			Assert.Null(sources["Products"].Store);
			Assert.Equal("Strict", sources["StrictProducts"].Store);
			Assert.Equal("Plain", sources["PlainProducts"].Store);

			static IEnumerable<string> FunctionsOfScore(SourceDescription source)
				=> source.Fields.Fields.Single(f => f.Name == nameof(Product.Score)).Functions.Select(f => f.Function.Name);
			Assert.DoesNotContain("Sqrt", FunctionsOfScore(sources["StrictProducts"]));
			Assert.Contains("Sqrt", FunctionsOfScore(sources["Products"]));
		}

		[Fact]
		public async Task Completing_FollowsTheStoresPreset()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper().WithContext(context);

			var strict = await shaper.CompleteAsync(new TableDataSource { Source = "StrictProducts" }, "Score|S", grouped: false);
			var plain = await shaper.CompleteAsync(new TableDataSource { Source = "Products" }, "Score|S", grouped: false);

			Assert.DoesNotContain(strict.Functions, f => f.Function.Name == "Sqrt");
			Assert.Contains(plain.Functions, f => f.Function.Name == "Sqrt");
		}

		// ---- startup

		[Fact]
		public void AStoresStartupSteps_Run()
		{
			var services = new ServiceCollection().AddSingleton(new UnsortableMarker(typeof(decimal)));
			var shaper = services.AddQueryShaper<StartedStoreConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => shaper.WithContext(context).QueryTableAsync(Bind("""
				{ "dataSource": { "source": "Products" }, "columns": ["Price"], "order": [{ "column": 0 }] }
				""")).AsTask().GetAwaiter().GetResult());
			Assert.Equal("order[0].column", ex.Path);
		}

		[Fact]
		public void AStoreThatCantFold_RefusesASearchThatIgnoresAccents_OnItsSources()
		{
			var ex = Assert.Throws<InvalidOperationException>(() =>
				new ServiceCollection().AddQueryShaper<AccentStoreWithProductsConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>());

			Assert.Contains("'Products'", ex.Message);
			Assert.Contains("'NoFold'", ex.Message);
		}

		[Fact]
		public void AStoreThatCantFold_AllowsSuchASearch_OnOtherTypes()
		{
			Assert.NotNull(new ServiceCollection().AddQueryShaper<AccentStoreConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>());
		}

		[Fact]
		public void StoreNames_AreUniqueIgnoringCase()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddQueryShaper<TwoStoresNamedAlikeConfiguration>());

			Assert.Contains("'Sales'", ex.Message);
		}
	}
}
