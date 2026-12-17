using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Registration;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Configuration
{
	public sealed record FunctionContextRows(TestDbContext Db, RowSet Sheet);

	public sealed class FunctionProduct
	{
		public int Id { get; set; }

		public int Big { get; set; }
	}

	public sealed class AppFunctionsConfiguration : QueryShaperConfiguration
	{
		public static readonly SelectorFunction Tripled = SelectorFunction.Define("Tripled", (int value) => value * 3).Overload((long value) => value * 3);

		// The first letter, so "Shovel" is found by "S" alone.
		public static readonly SelectorFunction RoundAway = SelectorFunction
			.Define("RoundAway", (decimal value, int digits) => decimal.Round(value, digits, MidpointRounding.AwayFromZero))
			.Overload((double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero));

		public static readonly SelectorFunction Initial = SelectorFunction.Define("Initial", (string text) => text.Substring(0, 1));

		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddFunction(Tripled)
			.AddFunction(Initial)
			.AddFunction(RoundAway)
			.AddMap<Product, FunctionProduct>(m => m.ForMember(p => p.Big, "Quantity|Tripled()"))
			.ConfigureDefaultOrder<Product>([new("Quantity|Tripled()", OrderDirection.Descending), new("Id")])
			.ConfigureSearch<Product>(["Name|Initial()"], caseSensitive: true)
			.Store((FunctionContextRows c) => c.Db, new QueryPreset(), s => s
				.AddSource("Products", db => db.Products, out var products)
				.AddSource("Reviews", db => db.Reviews, out var reviews)
				.AddRelationMany("ReviewRows", reviews, (Product p) => p.Id, r => r.ProductId))
			.AddRowSets((FunctionContextRows c, string _, CancellationToken _) => ValueTask.FromResult<RowSet?>(c.Sheet));
	}

	public sealed class CategoryOrder : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder.ConfigureDefaultOrder<Category>([new("Id|Tripled()")]);
	}

	/// <summary>Decision 148.4: a function added once is available in every part of a request, and in the app's own selectors.</summary>
	public class AppFunctionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static ServiceProvider Services(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<AppFunctionsConfiguration>(o => { o.MaxBlendSides = 4; configure?.Invoke(o); }).BuildServiceProvider();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null) => Services(configure).GetRequiredService<IQueryShaper>();

		private async Task<object?[][]> Rows(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			var bound = (shaper ?? Shaper()).WithContext(new FunctionContextRows(context, new RowSet(["N"], [["2"], ["5"]])));
			return [.. (await bound.TableAsync(JsonSerializer.Deserialize<TableRequest>(json, Web)!)).Rows];
		}

		// Quantity: Hammer 100, Shovel 0, Wrench 50, Rake 200.

		[Fact]
		public async Task Columns_Filters_Orders_AndLet()
		{
			Assert.Equal([["Hammer", 300, 1050], ["Wrench", 150, 1050]], await Rows("""
				{ "dataSource": { "source": "Products" }, "let": { "total": { "selector": "Sum(Quantity|Tripled())", "over": "all" } },
				  "columns": ["Name", "Quantity|Tripled()", ":total"],
				  "filters": [{ "field": "Tripled(Quantity)", "condition": "In", "value": [150, 300] }],
				  "order": [{ "field": "Quantity|Tripled()", "direction": "Descending" }] }
				"""));
		}

		[Fact]
		public async Task Groups_AndHaving()
		{
			Assert.Equal([["S", 0], ["H", 300]], (await Rows("""
				{ "dataSource": { "source": "Products" }, "groupBy": ["Name|Initial()"], "columns": ["Max(Quantity|Tripled())"],
				  "having": [{ "field": "Max(Quantity|Tripled())", "condition": "LessThan", "value": 600 }, { "field": "Min(Quantity|Tripled())", "condition": "NotEquals", "value": 150 }],
				  "order": [{ "column": 1 }] }
				""")));
		}

		[Fact]
		public async Task Joins_UseItOnBothSides()
		{
			Assert.Equal([["Hammer", 15], ["Hammer", 12], ["Shovel", 9], ["Rake", 12], ["Rake", 12], ["Rake", 6]], await Rows("""
				{ "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": ["Name", "r.Stars|Tripled()"] }
				"""));
		}

		// EF's TableAsync orders a join by the primary keys; without them, by the default orders. A union keeps no direction.
		[Theory]
		[InlineData("""{ "dataSource": { "source": "Products", "join": [{ "relation": "Category", "as": "c" }] }, "columns": ["Quantity"] }""", new[] { 200, 100, 50, 0 })]
		[InlineData("""{ "dataSource": { "union": [{ "dataSource": { "source": "Products", "join": [{ "relation": "Category", "as": "c" }] }, "columns": { "N": "Quantity" } }] }, "columns": ["N"] }""", new[] { 0, 50, 100, 200 })]
		public async Task ADefaultOrder_CanCallIt_InAJoin(string json, int[] expected)
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<AppFunctionsConfiguration>().AddQueryShaper<CategoryOrder>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			var bound = shaper.WithContext(new FunctionContextRows(context, new RowSet(["N"], [])));

			Assert.Equal(expected, (await bound.QueryTableAsync(JsonSerializer.Deserialize<TableRequest>(json, Web)!)).Rows.ToList().Select(r => Convert.ToInt32(r[0])));
		}

		[Fact]
		public async Task Unions_OfJoinedBranches()
		{
			var rows = await Rows("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": { "N": "r.Stars|Tripled()" } },
				    { "dataSource": { "source": "Products" }, "columns": { "N": "Quantity|Tripled()" } }] },
				  "columns": ["N", "N|Tripled()"], "filters": [{ "field": "N|Tripled()", "condition": "GreaterThan", "value": 800 }] }
				""");

			Assert.Equal([[300L, 900L], [600L, 1800L]], rows.OrderBy(r => (long)r[0]!));
		}

		[Fact]
		public async Task RowSets_AndBlends()
		{
			Assert.Equal([[6], [15]], await Rows("""{ "dataSource": { "rowSet": "sheet" }, "columns": ["N|ParseInt()|Tripled()"] }"""));
			Assert.Equal([[18L], [45L]], await Rows("""
				{ "dataSource": { "blend": [{ "as": "s", "dataSource": { "rowSet": "sheet" }, "columns": { "N": "N|ParseInt()|Tripled()" } }] }, "columns": ["s.N|Tripled()"] }
				"""));
		}

		[Theory]
		[InlineData("N|ParseDecimal()|RoundAway(99)", "28 for a decimal, not 99")]
		[InlineData("N|ParseDecimal()|RoundAway(-1)", "28 for a decimal, not -1")]
		[InlineData("N|ParseDecimal()|ToDouble()|RoundAway(N|ParseInt() + 20)", "15 for a double, not 22")]
		public async Task RoundingDigits_OutOfRange_AreARequestError_OnARowSetAndABlend(string column, string range)
		{
			var detail = $"The digits to round to must be from 0 to {range}.";

			var sheet = await Assert.ThrowsAsync<QueryRequestException>(() => Rows($$"""{ "dataSource": { "rowSet": "sheet" }, "columns": ["N", "{{column}}"] }"""));
			Assert.Equal(("columns[1]", detail), (sheet.Path, sheet.Detail));

			var blend = await Assert.ThrowsAsync<QueryRequestException>(() => Rows($$"""
				{ "dataSource": { "blend": [{ "as": "s", "dataSource": { "rowSet": "sheet" }, "columns": { "N": "N" } }] }, "columns": ["{{column.Replace("N|", "s.N|")}}"] }
				"""));
			Assert.Equal(("columns[0]", detail), (blend.Path, blend.Detail));
		}

		[Fact]
		public async Task RoundingAway_OnARowSet_KeepsItsMode()
		{
			Assert.Equal([[3m], [6m]], await Rows("""{ "dataSource": { "rowSet": "sheet" }, "columns": ["(N|ParseDecimal() + 0.5)|RoundAway(0)"] }"""));
		}

		[Fact]
		public void PlainRequests_OnADatabaseAndInMemory()
		{
			using var context = Database.CreateContext();
			var request = JsonSerializer.Deserialize<QueryRequest>("""{ "filters": [{ "field": "Quantity|Tripled()", "condition": "GreaterThan", "value": 200 }] }""", Web)!;

			Assert.Equal([4, 1], Shaper().Query(context.Products, request).Select(p => p.Id).ToList());
			Assert.Equal([4, 1], Shaper().Query(SeedData.Products().AsQueryable(), request).Select(p => p.Id).ToList());
		}

		[Fact]
		public void TheAppsOwnSelectors()
		{
			using var context = Database.CreateContext();
			using var services = Services(o => o.QueryPreset = new() { Policy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "Sqrt") });
			foreach (var shaper in new[] { Shaper(), services.GetRequiredService<IQueryShaper>() })
			{
				foreach (var source in new[] { context.Products, SeedData.Products().AsQueryable() })
				{
					Assert.Equal([0, 150, 300, 600], shaper.Map<Product, FunctionProduct>(source).Select(p => p.Big).ToList().Order());
					Assert.Equal([2], shaper.Query(source, new QueryRequest { Search = "S" }).Select(p => p.Id).ToList());
					Assert.Equal([4, 1, 3, 2], shaper.Query(source, new QueryRequest()).Select(p => p.Id).ToList());
				}
				Assert.Equal([5, 4], shaper.QueryTable(context.Reviews, new TableRequest { Columns = ["Stars"] }, [new("Stars|Tripled()", OrderDirection.Descending)]).Rows.ToList().Select(r => r[0]).Take(2));
			}
			Assert.Equal([0, 150, 300, 600], services.GetRequiredService<IMapper>().Map<Product, FunctionProduct>(context.Products).Select(p => p.Big).ToList().Order());
		}

		[Fact]
		public void Descriptions_Completion_AndThePolicy_HaveIt()
		{
			var shaper = Shaper();

			Assert.Contains(shaper.DescribeSource("Products").Fields.Single(f => f.Name == "Quantity").Functions, f => f.Function.Name == "Tripled");
			Assert.Contains(shaper.Complete<Product>("Quantity|").Functions, f => f.Function.Name == "Tripled");
			Assert.Equal(typeof(int), shaper.Policy.Parse<Product>("Quantity|Tripled()").Type);
		}

		[Fact]
		public async Task HiddenFromClients_ItStillServesTheApp()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper(o => o.SelectorPolicy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "Tripled"));

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Rows("""{ "dataSource": { "source": "Products" }, "columns": ["Quantity|Tripled()"] }""", shaper));
			Assert.Equal("'Tripled' isn't available for an int value.", ex.Detail[..ex.Detail.IndexOf(" Position", StringComparison.Ordinal)]);
			Assert.Equal([4, 1, 3, 2], shaper.Query(context.Products, new QueryRequest()).Select(p => p.Id).ToList());
			Assert.Equal(600, shaper.Map<Product, FunctionProduct>(context.Products).Max(p => p.Big));
		}

		[Fact]
		public void AScopedPolicy_KeepsIt()
		{
			using var context = Database.CreateContext();
			var scoped = Services().GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Hide<Product>(p => p.Price));

			Assert.Equal([600, 300, 150, 0], scoped.Table(context.Products, new TableRequest { Columns = ["Quantity|Tripled()"] }).Rows.Select(r => r[0]));
		}

		private sealed class WithoutFunctions : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) { }
		}

		[Fact]
		public void AnotherShaper_DoesntKnowIt()
		{
			_ = Shaper();
			var other = new ServiceCollection().AddQueryShaper<WithoutFunctions>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

			var ex = Assert.Throws<QueryRequestException>(() => other.Table(SeedData.Products().AsQueryable(), new TableRequest { Columns = ["Quantity|Tripled()"] }));
			Assert.Contains("Unknown function 'Tripled'", ex.Detail);
		}

		public sealed class OverriddenInOneStore : QueryShaperConfiguration
		{
			private static readonly QueryPreset Overridden = new QueryPreset()
				.OverrideFunction(AppFunctionsConfiguration.Tripled, (int value) => value + 1000)
				.OverrideFunction(AppFunctionsConfiguration.Initial, (string text) => text.Substring(1, 1));

			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.AddFunction(AppFunctionsConfiguration.Tripled)
				.AddFunction(AppFunctionsConfiguration.Initial)
				.AddMap<Product, FunctionProduct>(m => m.ForMember(p => p.Big, "Quantity|Tripled()"))
				.ConfigureSearch<Product>(["Name|Initial()"], caseSensitive: true)
				.ConfigureDefaultOrder<Product>([new("Id")])
				.Store("Plain", (TestDbContext db) => db, new QueryPreset(), s => s.AddSource("Products", db => db.Products))
				.Store("Other", (TestDbContext db) => db, Overridden, s => s.AddSource("OtherProducts", db => db.Products));
		}

		[Fact]
		public void AnOverride_AppliesInItsStoreOnly()
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<OverriddenInOneStore>().BuildServiceProvider().GetRequiredService<IQueryShaper>().WithContext(context);
			var (plain, other) = (shaper.InStore("Plain"), shaper.InStore("Other"));
			var request = new TableRequest { Columns = ["Quantity|Tripled()", "Tripled(2)"] };

			Assert.Equal([[300, 6], [0, 6], [150, 6], [600, 6]], plain.Table(context.Products, request).Rows);
			Assert.Equal([[1100, 6], [1000, 6], [1050, 6], [1200, 6]], other.Table(context.Products, request).Rows);
			Assert.Equal([[300, 6], [0, 6], [150, 6], [600, 6]], other.Table(SeedData.Products().AsQueryable(), request).Rows);

			Assert.Equal(600, plain.Map<Product, FunctionProduct>(context.Products).Max(p => p.Big));
			Assert.Equal(1200, other.Map<Product, FunctionProduct>(context.Products).Max(p => p.Big));

			Assert.Equal(["Shovel"], plain.Query(context.Products, new QueryRequest { Search = "S" }).Select(p => p.Name).ToList());
			Assert.Equal(["Shovel"], other.Query(context.Products, new QueryRequest { Search = "h" }).Select(p => p.Name).ToList());
			Assert.Equal(["Shovel"], other.Query(SeedData.Products().AsQueryable(), new QueryRequest { Search = "S" }).Select(p => p.Name).ToList());
			Assert.Equal(600, other.Map<Product, FunctionProduct>(SeedData.Products().AsQueryable()).Max(p => p.Big));
		}

		public sealed class OverriddenOrder : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.AddFunction(AppFunctionsConfiguration.Tripled)
				.ConfigureDefaultOrder<Product>([new("Quantity|Tripled()")])
				.ConfigureDefaultOrder<Category>([new("Id")])
				.Store((TestDbContext db) => db, new QueryPreset().OverrideFunction(AppFunctionsConfiguration.Tripled, (int value) => -value), s => s
					.AddSource("Products", db => db.Products));
		}

		[Theory]
		[InlineData("")]
		[InlineData(""", "join": [{ "relation": "Category", "as": "c" }]""")]
		public async Task AnOverride_AppliesToTheKeysThatOrderAUnion(string join)
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<OverriddenOrder>().BuildServiceProvider().GetRequiredService<IQueryShaper>().WithContext(context);
			var json = """{ "dataSource": { "union": [{ "dataSource": { "source": "Products" """ + join + """ }, "columns": { "N": "Quantity" } }] }, "columns": ["N"] }""";

			Assert.Equal([200, 100, 50, 0], (await shaper.QueryTableAsync(JsonSerializer.Deserialize<TableRequest>(json, Web)!)).Rows.ToList().Select(r => Convert.ToInt32(r[0])));
		}

		[Fact]
		public void AnOverrideOfAFunctionNotAdded_FailsAtStartup()
		{
			var notAdded = SelectorFunction.Define("NotAdded", (int value) => value);
			var sameName = SelectorFunction.Define("Tripled", (int value) => value);
			string Error(SelectorFunction function) => Assert.Throws<InvalidOperationException>(() =>
				Shaper(o => o.QueryPreset = new QueryPreset().OverrideFunction(function, (int value) => value))).Message;

			Assert.Equal("The QueryPreset overrides the function 'NotAdded', which wasn't added. Add it with AddFunction.", Error(notAdded));
			Assert.StartsWith("The QueryPreset overrides a function 'Tripled' that isn't the one added with AddFunction.", Error(sameName));
		}

		public sealed class MapInAStore : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.AddFunction(AppFunctionsConfiguration.Tripled)
				.AddMap<Product, FunctionProduct>(m => m.ForMember(p => p.Big, "Quantity|Tripled()"))
				.Store("Shop", (TestDbContext db) => db, new QueryPreset().OverrideFunction(AppFunctionsConfiguration.Tripled, (int value) => -value), s => s
					.AddSource("Products", db => db.Products));
		}

		public sealed class MapInAStoreOfALargerContext : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.AddFunction(AppFunctionsConfiguration.Tripled)
				.AddMap<Product, FunctionProduct>(m => m.ForMember(p => p.Big, "Quantity|Tripled()"))
				.Store("Shop", (FunctionContextRows c) => c.Db, new QueryPreset().OverrideFunction(AppFunctionsConfiguration.Tripled, (int value) => -value), s => s
					.AddSource("Products", db => db.Products));
		}

		/// <summary>The table in the configuration guide: which override of a function a map uses (decision 150).</summary>
		[Fact]
		public void AMap_UsesTheOverrideOfTheQuerysPreset()
		{
			using var context = Database.CreateContext();
			ServiceProvider Provider<T>() where T : QueryShaperConfiguration, new() => new ServiceCollection()
				.AddQueryShaper<T>(o => o.QueryPreset = new QueryPreset().OverrideFunction(AppFunctionsConfiguration.Tripled, (int value) => value + 1000))
				.BuildServiceProvider();
			int Hammer(IQueryable<FunctionProduct> rows) => Assert.Single(rows.ToList()).Big;

			var services = Provider<MapInAStore>();
			var shaper = services.GetRequiredService<IQueryShaper>();
			var hammer = context.Products.Where(p => p.Name == "Hammer");
			Assert.Equal(-100, Hammer(shaper.InStore("Shop").Map<Product, FunctionProduct>(hammer)));
			Assert.Equal(-100, Hammer(shaper.WithContext(context).Map<Product, FunctionProduct>(hammer)));
			Assert.Equal(1100, Hammer(shaper.Map<Product, FunctionProduct>(hammer)));
			Assert.Equal(1100, Hammer(services.GetRequiredService<IMapper>().Map<Product, FunctionProduct>(hammer)));
			Assert.Equal(300, Hammer(shaper.Map<Product, FunctionProduct>(hammer.ToList().AsQueryable())));

			var larger = Provider<MapInAStoreOfALargerContext>().GetRequiredService<IQueryShaper>()
				.WithContext(new FunctionContextRows(context, new RowSet(["N"], [])));
			Assert.Equal(1100, Hammer(larger.Map<Product, FunctionProduct>(hammer)));
			Assert.Equal(-100, Hammer(larger.InStore("Shop").Map<Product, FunctionProduct>(hammer)));
		}

		private sealed class Configured(Action<QueryShaperConfigurationBuilder> configure) : QueryShaperConfiguration
		{
			[ThreadStatic] private static Action<QueryShaperConfigurationBuilder>? _next;

			public Configured() : this(_next!) { }

			public static void Run(Action<QueryShaperConfigurationBuilder> configure)
			{
				_next = configure;
				new ServiceCollection().AddQueryShaper<Configured>();
			}

			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => configure(builder);
		}

		[Fact]
		public void ATakenName_FailsWhereItsAdded()
		{
			var other = SelectorFunction.Define("Tripled", (decimal value) => value);
			IReadOnlyList<FunctionSignature> table = [new([], (target, _) => target, _ => target => target!)];

			Configured.Run(b => b.AddFunction(AppFunctionsConfiguration.Tripled).AddFunction(AppFunctionsConfiguration.Tripled));
			Assert.Throws<ArgumentException>(() => Configured.Run(b => b.AddFunction(AppFunctionsConfiguration.Tripled).AddFunction(other)));
			Assert.Throws<InvalidOperationException>(() => Configured.Run(b => b.AddFunction(SelectorFunction.Define("Previous", (int value) => value))));
			Assert.Throws<InvalidOperationException>(() => Configured.Run(b => b.AddFunction(other).AddInMemoryFunction("Tripled", table)));
			Assert.Throws<InvalidOperationException>(() => Configured.Run(b => b.AddInMemoryFunction("AppFunctionTestsInMemory", table).AddFunction(SelectorFunction.Define("AppFunctionTestsInMemory", (int value) => value))));
		}

		[Fact]
		public void ASelectorBeforeItsFunction_IsAnUnknownFunction()
		{
			var ex = Assert.Throws<SelectorParseException>(() => Configured.Run(b => b
				.AddMap<Product, FunctionProduct>(m => m.ForMember(p => p.Big, "Quantity|Tripled()"))
				.AddFunction(AppFunctionsConfiguration.Tripled)));
			Assert.StartsWith("Unknown function 'Tripled'", ex.Detail);
		}
	}
}
