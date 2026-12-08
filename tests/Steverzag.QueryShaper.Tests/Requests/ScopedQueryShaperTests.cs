using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>Shapely Lens finding R16: one registration gives every endpoint the request's filter, and its context.</summary>
	public class ScopedQueryShaperTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		public sealed class Caller
		{
			public bool Analyst { get; set; }
		}

		public sealed class SingletonReport(IQueryShaper shaper)
		{
			public IQueryShaper Shaper { get; } = shaper;
		}

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly MemberFilter AnalystFilter = MemberFilter.All.Hide<Product>(p => p.Quantity);

		private static MemberFilter FilterFor(IServiceProvider sp) => sp.GetRequiredService<Caller>().Analyst ? AnalystFilter : MemberFilter.All;

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private const string NamedQuantity = """{ "dataSource": { "source": "Products" }, "columns": ["Name", "Quantity"] }""";

		private ServiceProvider Provider(Action<IServiceCollection> scoped)
		{
			var services = new ServiceCollection()
				.AddScoped<Caller>()
				.AddScoped(_ => Database.CreateContext())
				.AddQueryShaper<JoinsConfiguration>();
			scoped(services);
			return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		}

		private static IQueryShaper ShaperFor(IServiceScope scope, bool analyst)
		{
			scope.ServiceProvider.GetRequiredService<Caller>().Analyst = analyst;
			return scope.ServiceProvider.GetRequiredService<IQueryShaper>();
		}

		[Fact]
		public void TheInjectedShaper_IsOnePerRequest()
		{
			using var provider = Provider(s => s.AddScopedQueryShaper<TestDbContext>(FilterFor));
			using var first = provider.CreateScope();
			using var second = provider.CreateScope();

			var shaper = ShaperFor(first, analyst: false);
			Assert.Same(shaper, first.ServiceProvider.GetRequiredService<IQueryShaper>());
			Assert.NotSame(shaper, ShaperFor(second, analyst: false));
			Assert.Same(provider.GetRequiredService<IQueryShaperFactory>(), second.ServiceProvider.GetRequiredService<IQueryShaperFactory>());
		}

		[Fact]
		public void TheInjectedShaper_HasTheRequestsFilter_AndContext()
		{
			using var provider = Provider(s => s.AddScopedQueryShaper<TestDbContext>(FilterFor));

			using (var admin = provider.CreateScope())
			{
				var page = ShaperFor(admin, analyst: false).Table(Bind(NamedQuantity));
				Assert.Equal(3, page.Rows.Count);
			}
			using (var analyst = provider.CreateScope())
			{
				var shaper = ShaperFor(analyst, analyst: true);
				Assert.Equal("columns[1]", Assert.Throws<QueryRequestException>(() => shaper.Table(Bind(NamedQuantity))).Path);
				Assert.Equal(3, shaper.Table(Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Name", "ReviewRows|Count()"] }""")).Rows.Count);
			}
		}

		[Fact]
		public void Unbound_HasTheFilter_AndNoContext()
		{
			using var provider = Provider(s => s.AddScopedQueryShaper(FilterFor));
			using var analyst = provider.CreateScope();
			var shaper = ShaperFor(analyst, analyst: true);
			var db = analyst.ServiceProvider.GetRequiredService<TestDbContext>();

			Assert.Equal("columns[0]", Assert.Throws<QueryRequestException>(() => shaper.Table(db.Products, Bind("""{ "columns": ["Quantity"] }"""))).Path);
			Assert.Equal("columns[1]", Assert.Throws<QueryRequestException>(() => shaper.Table(db.Products, Bind("""{ "columns": ["Name", "ReviewRows|Count()"] }"""))).Path);
			var unbound = Assert.Throws<QueryRequestException>(() => shaper.Table(Bind(NamedQuantity)));
			Assert.Equal("dataSource", unbound.Path);
			Assert.StartsWith("This endpoint doesn't read from named sources.", unbound.Detail);
		}

		[Fact]
		public void ASingletonThatInjectsTheShaper_FailsAtStartup()
		{
			var exception = Assert.Throws<AggregateException>(() => Provider(s => s.AddScopedQueryShaper(FilterFor).AddSingleton<SingletonReport>()));
			Assert.Contains("Cannot consume scoped service 'Steverzag.QueryShaper.IQueryShaper'", exception.Message);
		}

		[Fact]
		public void ItReplacesTheSingleton_EvenIfAddQueryShaperRunsAgain()
		{
			var services = new ServiceCollection().AddQueryShaper<JoinsConfiguration>().AddScopedQueryShaper(_ => MemberFilter.All).AddQueryShaper<ParseFunctionsConfiguration>();
			var shaper = Assert.Single(services, d => d.ServiceType == typeof(IQueryShaper));
			Assert.Equal(ServiceLifetime.Scoped, shaper.Lifetime);
		}

		[Fact]
		public void BeforeAddQueryShaper_Throws()
			=> Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddScopedQueryShaper(_ => MemberFilter.All));
	}
}
