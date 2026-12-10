using Steverzag.QueryShaper.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;
using Steverzag.QueryShaper.Tests.Mapping;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary><see cref="IQueryShaperFactory"/>: a member filter chosen per request, on top of the global one (Shapely Shop finding 9).</summary>
	public class QueryShaperFactoryTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		// A role that may not see stock quantities.
		private static readonly SelectorPolicy Vendor = SelectorPolicy.All.Hide<Product>(p => p.Quantity);

		private static ServiceProvider Provider(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<ProductSearchAndMapConfiguration>(configure).BuildServiceProvider();

		private static IQueryShaperFactory Factory(Action<QueryShaperOptions>? configure = null)
			=> Provider(configure).GetRequiredService<IQueryShaperFactory>();

		private static QueryRequest Bind(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		private const string OrderByQuantity = """{ "order": [ { "field": "Quantity" } ] }""";
		private const string FilterOnTicks = """{ "filters": [ { "field": "CreatedAt.Ticks", "condition": "GreaterThan", "value": 0 } ] }""";

		private int[] Ids(IQueryShaper shaper, string json)
		{
			using var context = Database.CreateContext();
			return [.. shaper.Query(context.Products, Bind(json)).Select(p => p.Id)];
		}

		private QueryRequestException Rejected(IQueryShaper shaper, string json)
		{
			using var context = Database.CreateContext();
			return Assert.Throws<QueryRequestException>(() => shaper.Query(context.Products, Bind(json)).ToList());
		}

		[Fact]
		public void AddQueryShaper_RegistersOneFactory()
		{
			using var provider = Provider();

			Assert.Same(provider.GetRequiredService<IQueryShaperFactory>(), provider.GetRequiredService<IQueryShaperFactory>());
		}

		[Fact]
		public void TheFilter_HidesAMember_LikeAMissingOne()
		{
			var ex = Rejected(Factory().Create(Vendor), OrderByQuantity);

			Assert.Equal("order[0].field", ex.Path);
			Assert.Equal("Property 'Quantity' was not found on type 'Product'. Position 0 in 'Quantity'.", ex.Detail);
			var inner = Assert.IsType<SelectorParseException>(ex.InnerException);
			Assert.EndsWith("is not allowed.", Assert.IsType<SelectorParseException>(inner.InnerException).Detail);
		}

		[Fact]
		public void TheFilter_AppliesToFiltersAndOrders_InEveryEntryPoint()
		{
			var shaper = Factory().Create(Vendor);
			using var context = Database.CreateContext();

			Assert.Equal("filters[0].field", Rejected(shaper, """{ "filters": [ { "field": "Quantity", "condition": "GreaterThan", "value": 1 } ] }""").Path);
			Assert.Equal("[0].field", Assert.Throws<QueryRequestException>(() => shaper.Order(context.Products, [new("Quantity")])).Path);
			Assert.Throws<QueryRequestException>(() => shaper.Page(context.Products.OrderBy(p => p.Id), Bind(OrderByQuantity)));
		}

		[Fact]
		public void TheFilter_AddsToTheGlobalOne()
		{
			// Global: the SQLite preset's date rules (no CreatedAt.Ticks). Per request: no Quantity. Both apply.
			var shaper = Factory(o => o.SelectorPolicy = SqlitePresets.Default.Policy).Create(Vendor);

			Assert.Equal("order[0].field", Rejected(shaper, OrderByQuantity).Path);
			Assert.Equal("filters[0].field", Rejected(shaper, FilterOnTicks).Path);
		}

		[Fact]
		public void All_KeepsTheGlobalFilter()
		{
			var factory = Factory(o => o.SelectorPolicy = SqlitePresets.Default.Policy);

			Assert.Equal("filters[0].field", Rejected(factory.Create(SelectorPolicy.All), FilterOnTicks).Path);
			Assert.Equal([1, 2, 3, 4], Ids(factory.Create(SelectorPolicy.All), """{ "order": [ { "field": "Id" } ] }"""));
		}

		[Fact]
		public void ShapersForTwoRoles_DontAffectEachOther_OrTheInjectedShaper()
		{
			using var provider = Provider();
			var factory = provider.GetRequiredService<IQueryShaperFactory>();
			var admin = factory.Create(SelectorPolicy.All);
			var vendor = factory.Create(Vendor);

			Rejected(vendor, OrderByQuantity);
			Assert.Equal(4, Ids(admin, OrderByQuantity).Length);
			Assert.Equal(4, Ids(provider.GetRequiredService<IQueryShaper>(), OrderByQuantity).Length);
			Rejected(vendor, OrderByQuantity);
		}

		[Fact]
		public void ACreatedShaper_UsesTheSameOptionsMapsAndSearches()
		{
			var shaper = Factory(o => { o.MaxPageSize = 5; o.DefaultPageSize = 5; }).Create(Vendor);
			using var context = Database.CreateContext();

			Assert.Throws<QueryRequestException>(() => shaper.Pipeline().ResolvePage(new PageRequest(1, 6)));
			Assert.Equal(["Hammer"], shaper.Query(context.Products, Bind("""{ "search": "hamm" }""")).Select(p => p.Name));
			Assert.Equal(["Tools"], shaper.Query<Product, ProductLabel>(context.Products.Where(p => p.Id == 1), Bind("{}")).Select(l => l.Name));
		}

		[Fact]
		public void ANullFilter_Throws()
		{
			Assert.Throws<ArgumentNullException>(() => Factory().Create(null!));
		}

		[Fact]
		public void InvalidOptions_FailWhenTheFactoryIsResolved()
		{
			using var provider = Provider(o => o.SelectorPolicy = null!);

			var ex = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IQueryShaperFactory>());
			Assert.Contains(nameof(QueryShaperOptions.SelectorPolicy), ex.Message);
		}

		[Fact]
		public void ConcurrentRequestsWithDifferentRoles_EachGetTheirOwnFilter()
		{
			var factory = Factory();
			var outcomes = new bool[200];

			Parallel.For(0, outcomes.Length, i =>
			{
				var shaper = factory.Create(i % 2 == 0 ? Vendor : SelectorPolicy.All);
				try
				{
					shaper.Order(Enumerable.Empty<Product>().AsQueryable(), [new("Quantity")]);
					outcomes[i] = true;
				}
				catch (QueryRequestException)
				{
					outcomes[i] = false;
				}
			});

			Assert.All(Enumerable.Range(0, outcomes.Length), i => Assert.Equal(i % 2 != 0, outcomes[i]));
		}
	}
}
