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
			.Store((TestDbContext db) => db, new QueryPreset(), s => s
				.AddSource("Products", db => db.Products))
			.Store("Strict", (TestDbContext db) => db, StorePresets.Strict, s => s
				.AddSource("StrictProducts", db => db.Products, out var strictProducts)
				.AddSource("StrictReviews", db => db.Reviews, out var strictReviews)
				.AddRelationOne("ReviewedProduct", strictProducts, (Review r) => r.ProductId, p => p.Id)
				.AddRelationMany("StrictReviews", strictReviews, (Product p) => p.Id, r => r.ProductId))
			.Store("Shifted", (TestDbContext db) => db, StorePresets.Shifted, s => s
				.AddSource("ShiftedProducts", db => db.Products))
			.Store("Plain", (TestDbContext db) => db, new QueryPreset(), s => s
				.AddSource("PlainProducts", db => db.Products));
	}

	public sealed class AccentStoreConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureSearch<Product>([nameof(Product.Name)], caseSensitive: false, ignoreAccents: true)
			.Store("NoFold", (TestDbContext db) => db, new QueryPreset { FoldAccents = null }, s => s
				.AddSource("Reviews", db => db.Reviews));
	}

	public sealed class AccentStoreWithProductsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureSearch<Product>([nameof(Product.Name)], caseSensitive: false, ignoreAccents: true)
			.Store("NoFold", (TestDbContext db) => db, new QueryPreset { FoldAccents = null }, s => s
				.AddSource("Products", db => db.Products));
	}

	public sealed class StartedStoreConfiguration : QueryShaperConfiguration
	{
		public static readonly QueryPreset Preset = new QueryPreset().AtStartup((services, preset) =>
			preset with { UnsortableTypes = new HashSet<Type> { services.GetRequiredService<UnsortableMarker>().Type } });

		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.Store("Started", (TestDbContext db) => db, Preset, s => s.AddSource("Products", db => db.Products));
	}

	public sealed record UnsortableMarker(Type Type);

	public sealed class TwoStoresNamedAlikeConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.Store("Sales", (TestDbContext db) => db, new QueryPreset(), _ => { })
			.Store("sales", (TestDbContext db) => db, new QueryPreset(), _ => { });
	}

	/// <summary>Decision 099.3–5: stores group the sources one engine reads, each under its own preset.</summary>
	public class StoreTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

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
		public async Task TheAppsPreset_LeavesNamedSourcesAlone()
		{
			var shaper = Shaper(o => o.QueryPreset = StorePresets.Strict);

			Assert.NotEmpty((await Table(Columns("Products", "Score|Sqrt()"), shaper)).Rows);
			Assert.NotEmpty((await Table(Columns("PlainProducts", "Score|Sqrt()"), shaper)).Rows);
		}

		// ---- direct reads

		private async Task<TablePage> Direct(IQueryShaper shaper, string selector)
		{
			using var context = Database.CreateContext();
			return await shaper.TableAsync(context.Products, new TableRequest { Columns = [selector] });
		}

		[Fact]
		public async Task ADirectRead_UsesTheAppsPreset_UnlessItPicksAStore()
		{
			var shaper = Shaper(o => o.QueryPreset = StorePresets.Strict);

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper, "Score|Sqrt()"));
			Assert.Equal("columns[0]", ex.Path);
			Assert.NotEmpty((await Direct(shaper.InStore("Plain"), "Score|Sqrt()")).Rows);
			Assert.NotEmpty((await Direct(shaper.InStore("Strict").InStore("plain"), "Score|Sqrt()")).Rows);
		}

		[Fact]
		public async Task InStore_AppliesTheStoresPreset_AndKeepsTheShapersPolicy()
		{
			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(Shaper().InStore("Strict"), "Score|Sqrt()"));

			var hides = new ServiceCollection().AddQueryShaper<StoresConfiguration>().BuildServiceProvider()
				.GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Hide<Product>(p => p.Score));
			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Direct(hides.InStore("Plain"), "Score"));
			Assert.Contains("'Score'", ex.Detail);
		}

		[Fact]
		public async Task InStore_DoesntChangeWhereANamedSourceIsRead()
		{
			var strict = Shaper().InStore("Strict");

			Assert.NotEmpty((await Table(Columns("PlainProducts", "Score|Sqrt()"), strict)).Rows);
			await Rejected(Columns("StrictProducts", "Score|Sqrt()"), Shaper().InStore("Plain"));
		}

		[Fact]
		public void InStore_ByType_NeedsExactlyOneStoreOnIt()
		{
			var several = Assert.Throws<InvalidOperationException>(() => Shaper().InStore<TestDbContext>());
			Assert.Contains("4 stores are on TestDbContext ('TestDbContext', 'Strict', 'Shifted', 'Plain')", several.Message);

			var none = Assert.Throws<InvalidOperationException>(() => Shaper().InStore<OtherContext>());
			Assert.Contains("There's no store on OtherContext", none.Message);

			Assert.Contains("There's no store named 'Nope'", Assert.Throws<InvalidOperationException>(() => Shaper().InStore("Nope")).Message);
		}

		[Fact]
		public async Task InStore_ByType_PicksTheOnlyOne()
		{
			var shaper = Shaper<TwoDatabasesConfiguration>(_ => { });

			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper.InStore<TestDbContext>(), "Score|Sqrt()"));
			Assert.NotNull(shaper.InStore<OtherContext>());
		}

		public sealed class OneStoreConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
				.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
				.Store((TestDbContext db) => db, StorePresets.Strict, s => s.AddSource("Products", db => db.Products))
				.Store((TwoDatabases c) => c.Other, new QueryPreset(), s => s.AddSource("Tenants", db => new[] { db }.AsQueryable()));
		}

		[Fact]
		public async Task BindingAStoresDatabase_PicksTheStore()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<OneStoreConfiguration>(_ => { });

			Assert.NotEmpty((await Direct(shaper, "Score|Sqrt()")).Rows);
			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper.WithContext(context), "Score|Sqrt()"));
		}

		[Fact]
		public async Task BindingAContextThatHoldsDatabases_PicksNoStore_ButInStoreDoes()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<TwoDatabasesConfiguration>(_ => { }).WithContext(new TwoDatabases(context, new OtherContext("acme")));

			Assert.NotEmpty((await Direct(shaper, "Score|Sqrt()")).Rows);
			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper.InStore<TestDbContext>(), "Score|Sqrt()"));
		}

		[Fact]
		public async Task BindingADatabaseOfSeveralStores_PicksNone()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper(o => o.QueryPreset = StorePresets.Strict).WithContext(context);

			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper, "Score|Sqrt()"));
			Assert.NotEmpty((await Direct(shaper.InStore("Plain"), "Score|Sqrt()")).Rows);
		}

		[Fact]
		public async Task BindingAgain_PicksAgain_UnlessInStoreDid()
		{
			using var context = Database.CreateContext();
			var both = new TwoDatabases(context, new OtherContext("acme"));
			var shaper = Shaper<OneStoreConfiguration>(_ => { });

			Assert.NotEmpty((await Direct(shaper.WithContext(context).WithContext(both), "Score|Sqrt()")).Rows);
			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper.InStore<TestDbContext>().WithContext(both), "Score|Sqrt()"));
			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper.WithContext(context).InStore<TestDbContext>().WithContext(both), "Score|Sqrt()"));
			Assert.NotEmpty((await Direct(shaper.InStore<OtherContext>().WithContext(context), "Score|Sqrt()")).Rows);
		}

		[Fact]
		public async Task BindingAStoresDatabase_KeepsTheCallersPolicy()
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<OneStoreConfiguration>().BuildServiceProvider()
				.GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Hide<Product>(p => p.Price)).WithContext(context);

			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper, "Price"));
			await Assert.ThrowsAsync<QueryRequestException>(() => Direct(shaper, "Score|Sqrt()"));
			Assert.NotEmpty((await Direct(shaper, "Score")).Rows);
		}

		// ---- a forgotten preset (finding N28, decision 149)

		private const string Untranslatable = "Price|Ceiling()";

		private static async Task<Exception> Failure(Func<Task> read)
		{
			var ex = await Record.ExceptionAsync(read);
			Assert.IsType<InvalidOperationException>(ex);
			Assert.Contains("could not be translated", ex.Message);
			return ex;
		}

		[Fact]
		public async Task AnUntranslatableQuery_ThatRanWithNoPreset_NamesTheStoreToPick()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<TwoDatabasesConfiguration>(_ => { });
			var table = new TableRequest { GroupBy = [Untranslatable], Columns = ["Count()"] };
			var query = new QueryRequest { Filters = [new ConditionNode { Field = Untranslatable, Condition = FilterCondition.GreaterThan, Value = 0 }] };

			foreach (var read in new Func<Task>[]
			{
				() => shaper.TableAsync(context.Products, table),
				() => shaper.CursorTableAsync(context.Products, table),
				() => shaper.PageAsync(context.Products, query),
				() => shaper.CursorPageAsync(context.Products, query),
			})
			{
				var ex = await Failure(read);
				Assert.EndsWith("This query of Product ran with no preset, so nothing checked what the database can run. The store 'TestDbContext' has a source of Product: "
					+ "to use its preset, call InStore(\"TestDbContext\"). For every query in no store, set QueryShaperOptions.QueryPreset.", ex.Message);
				Assert.Contains("could not be translated", ex.InnerException!.Message);
			}
		}

		public sealed class WholeContextConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
				.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
				.Store("Shop", (TwoDatabases c) => c, StorePresets.Strict, s => s.AddSource("Products", c => c.Sales.Products));
		}

		/// <summary>Finding N31: it names the type to bind, and only when binding it picks the store.</summary>
		[Fact]
		public async Task TheHint_OffersWithContext_WithTheTypeThatPicksTheStore()
		{
			using var context = Database.CreateContext();
			var table = new TableRequest { GroupBy = [Untranslatable], Columns = ["Count()"] };
			var shaper = Shaper<WholeContextConfiguration>(_ => { });

			var ex = await Failure(() => shaper.WithContext(context).TableAsync(context.Products, table));
			Assert.Contains("call InStore(\"Shop\"), or WithContext with its TwoDatabases. For", ex.Message);

			foreach (var fixedShaper in new[] { shaper.InStore("Shop"), shaper.WithContext(new TwoDatabases(context, new OtherContext("acme"))) })
			{
				Assert.DoesNotContain("no preset", (await Failure(() => fixedShaper.TableAsync(context.Products, table))).Message);
			}
		}

		[Fact]
		public async Task TheHint_ListsSeveralStores_AndIsOnlyForAForgottenPreset()
		{
			using var context = Database.CreateContext();
			var table = new TableRequest { GroupBy = [Untranslatable], Columns = ["Count()"] };
			Task<Exception> Read(IQueryShaper shaper) => Failure(() => shaper.TableAsync(context.Products, table));

			Assert.Contains("The stores 'TestDbContext', 'Strict', 'Shifted', 'Plain' have sources of Product", (await Read(Shaper(o => o.QueryPreset = null))).Message);

			Assert.DoesNotContain("no preset", (await Read(Shaper())).Message);
			Assert.DoesNotContain("no preset", (await Read(Shaper(o => o.QueryPreset = null).InStore("Plain"))).Message);
			Assert.DoesNotContain("no preset", (await Read(Shaper<AccentStoreConfiguration>(_ => { }))).Message);
		}

		[Fact]
		public void ValidatingATable_OverAnInMemoryList_HasNoPreset()
		{
			var products = new[] { new Product { Id = 1, Score = 4 } }.AsQueryable();

			Shaper(o => o.QueryPreset = StorePresets.Strict).Validate(products, new TableRequest { Columns = ["Score|Sqrt()"] });
		}

		// ---- the store's database

		public sealed record TwoDatabases(TestDbContext Sales, OtherContext Other);

		public sealed class TwoDatabasesConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b
				.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
				.Store((TwoDatabases c) => c.Sales, StorePresets.Strict, s => s.AddSource("Products", db => db.Products))
				.Store((TwoDatabases c) => c.Other, new QueryPreset(), s => s.AddSource("Tenants", db => new[] { db }.AsQueryable()));
		}

		[Fact]
		public async Task AStore_ReadsItsDatabaseFromTheBoundContext()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<TwoDatabasesConfiguration>(_ => { }).WithContext(new TwoDatabases(context, new OtherContext("acme")));

			Assert.NotEmpty((await shaper.TableAsync(Bind(Columns("Products", "Name")))).Rows);
			Assert.Equal([["acme"]], (await shaper.TableAsync(Bind(Columns("Tenants", "Tenant")[..^2] + """, "order": [{ "column": 0 }] }"""))).Rows);
			Assert.Equal(["TestDbContext", "OtherContext"], shaper.DescribeSources(depth: 1).Select(s => s.Store));
		}

		[Fact]
		public async Task ANullDatabase_SaysWhichStore()
		{
			var shaper = Shaper<TwoDatabasesConfiguration>(_ => { }).WithContext(new TwoDatabases(null!, new OtherContext("acme")));

			var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => shaper.TableAsync(Bind(Columns("Products", "Name"))));

			Assert.Contains("The store 'TestDbContext' got null", ex.Message);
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
		[InlineData("Products", "PlainProducts", "'PlainProducts' is in the store 'Plain', and 'Products' in the store 'TestDbContext'")]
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
		public async Task ARelation_IsntOfferedInAnotherStore()
		{
			var column = await Rejected(Columns("ShiftedProducts", "StrictReviews|Count()"));
			Assert.Equal("columns[0]", column.Path);
			Assert.Contains("'StrictReviews' was not found", column.Detail);

			var join = await Rejected("""{ "dataSource": { "source": "ShiftedProducts", "join": [{ "relation": "StrictReviews", "as": "r" }] }, "columns": ["Name"] }""");
			Assert.Equal("dataSource.join[0].relation", join.Path);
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

			Assert.Equal("TestDbContext", sources["Products"].Store);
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

		public sealed class UnnamedStoreConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b.Store((TestDbContext db) => db, new QueryPreset(), _ => { });
		}

		public sealed class AnotherUnnamedStoreConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b.Store((TestDbContext db) => db, new QueryPreset(), _ => { });
		}

		[Fact]
		public void TwoUnnamedStoresOnOneType_Throw_AlsoAcrossConfigurations()
		{
			var services = new ServiceCollection().AddQueryShaper<UnnamedStoreConfiguration>();

			var ex = Assert.Throws<InvalidOperationException>(() => services.AddQueryShaper<AnotherUnnamedStoreConfiguration>());

			Assert.Contains("A store named 'TestDbContext' is already registered", ex.Message);
			Assert.Contains("name each store", ex.Message);
		}

		public sealed class NullPresetConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder b) => b.Store((TestDbContext db) => db, null!, _ => { });
		}

		[Fact]
		public void AStoresPreset_IsRequired()
			=> Assert.Equal("preset", Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddQueryShaper<NullPresetConfiguration>()).ParamName);
	}
}
