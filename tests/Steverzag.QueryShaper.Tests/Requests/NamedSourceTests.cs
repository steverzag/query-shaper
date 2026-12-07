using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed record OtherContext(string Tenant);

	public sealed class NamedSourcesConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureSearch<Product>([nameof(Product.Name)])
			.AddSource("Products", (TestDbContext db) => db.Products.Where(p => p.IsActive))
			.AddSource("Categories", (TestDbContext db) => db.Categories)
			.AddSource("Elsewhere", (OtherContext other) => Array.Empty<Review>().AsQueryable());
	}

	public sealed class DuplicateSourceConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddSource("Products", (TestDbContext db) => db.Products)
			.AddSource("PRODUCTS", (TestDbContext db) => db.Products);
	}

	/// <summary>Named sources (decision 089.1, 089.13–14): a table request names a source the server registered, on a shaper bound with <c>WithContext</c>.</summary>
	public class NamedSourceTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Source "Products" keeps the active rows only:
		// | Id | Name   | Category | IsActive | Quantity |
		// | 1  | Hammer | Tools    | true     | 100      |
		// | 2  | Shovel | Garden   | true     | 0        |
		// | 4  | Rake   | Garden   | true     | 200      |

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly MemberFilter Vendor = MemberFilter.All.Hide<Product>(p => p.Quantity);

		private static ServiceProvider Provider() => new ServiceCollection().AddQueryShaper<NamedSourcesConfiguration>().BuildServiceProvider();

		private static IQueryShaper Shaper() => Provider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private TablePage Table(string json, IQueryShaper? shaper = null)
		{
			using var context = Database.CreateContext();
			return (shaper ?? Shaper()).WithContext(context).Table(Bind(json));
		}

		private QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.Throws<QueryRequestException>(() => Table(json, shaper));

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		[Fact]
		public void TheRequestNamesItsSource_AndGetsTheServersRowRestrictions()
		{
			var page = Table("""{ "dataSource": { "source": "Products" }, "columns": ["Id", "Name"] }""");

			Assert.Equal([[1, "Hammer"], [2, "Shovel"], [4, "Rake"]], Rows(page));
			Assert.Equal(3, page.TotalCount);
		}

		[Fact]
		public void TheName_IgnoresCase()
			=> Assert.Equal([[1], [2], [4]], Rows(Table("""{ "dataSource": { "source": "products" }, "columns": ["Id"] }""")));

		[Fact]
		public void TheSourcesType_KeepsItsSearch_AndGroupingWorks()
		{
			Assert.Equal([[1]], Rows(Table("""{ "dataSource": { "source": "Products" }, "search": "ham", "columns": ["Id"] }""")));
			Assert.Equal([["Garden", 2], ["Tools", 1]], Rows(Table("""{ "dataSource": { "source": "Products" }, "groupBy": ["Category.Name"], "columns": ["Count()"] }""")));
		}

		[Fact]
		public async Task TableAsync_FallsBackToTheSourcesPrimaryKey()
		{
			using var context = Database.CreateContext();

			var page = await Shaper().WithContext(context).TableAsync(Bind("""{ "dataSource": { "source": "Categories" }, "columns": ["Name"] }"""));

			Assert.Equal([["Tools"], ["Garden"]], Rows(page));
		}

		[Fact]
		public void Table_WithNoOrderForTheSource_IsAServerError()
		{
			using var context = Database.CreateContext();

			Assert.Throws<InvalidOperationException>(() => Shaper().WithContext(context).Table(Bind("""{ "dataSource": { "source": "Categories" }, "columns": ["Name"] }""")));
		}

		[Fact]
		public void AMissingDataSource_IsA400AtIt()
		{
			var ex = Rejected("""{ "columns": ["Id"] }""");

			Assert.Equal("dataSource", ex.Path);
			Assert.Equal("The request needs a 'dataSource', with a 'source', a 'union', a 'rowSet' or a 'blend'.", ex.Detail);

			var empty = Rejected("""{ "dataSource": { }, "columns": ["Id"] }""");
			Assert.Equal("dataSource.source", empty.Path);
			Assert.Equal("The data source needs a 'source', a 'union', a 'rowSet' or a 'blend'.", empty.Detail);
		}

		[Fact]
		public void TheOldFlatSource_IsIgnored()
			=> Assert.Equal("dataSource", Rejected("""{ "source": "Products", "columns": ["Id"] }""").Path);

		[Fact]
		public void AnUnknownSource_IsA400AtSource_ThatListsNothing()
		{
			var ex = Rejected("""{ "dataSource": { "source": "Secrets" }, "columns": ["Id"] }""");

			Assert.Equal("dataSource.source", ex.Path);
			Assert.Equal("There's no source named 'Secrets'.", ex.Detail);
		}

		[Fact]
		public void ASource_OnAnUnboundShaper_IsA400AtTheDataSource()
		{
			var ex = Assert.Throws<QueryRequestException>(() => Shaper().Table(Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Id"] }""")));

			Assert.Equal("dataSource", ex.Path);
		}

		[Fact]
		public void ASource_AtAnEndpointThatPassesItsOwn_IsA400AtTheDataSource()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper().WithContext(context);
			var request = Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Id"] }""");

			Assert.Equal("dataSource", Assert.Throws<QueryRequestException>(() => shaper.Table(context.Products, request)).Path);
			Assert.Equal("dataSource", Assert.Throws<QueryRequestException>(() => shaper.Validate(context.Products, request)).Path);
		}

		[Fact]
		public void ASourceForAnotherContextType_IsAServerError()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => Table("""{ "dataSource": { "source": "Elsewhere" }, "columns": ["Stars"] }"""));

			Assert.Contains("OtherContext", ex.Message);
		}

		[Fact]
		public void TheMemberFilter_AppliesInsideANamedSource_InEitherOrder()
		{
			using var context = Database.CreateContext();
			var shapers = Provider().GetRequiredService<IQueryShaperFactory>();
			var request = Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Quantity"] }""");

			var ex = Assert.Throws<QueryRequestException>(() => shapers.Create(Vendor).WithContext(context).Table(request));

			Assert.Equal("columns[0]", ex.Path);
		}

		[Fact]
		public void Validate_ChecksANamedSourceRequest()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper().WithContext(context);

			shaper.Validate(Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Id"] }"""));
			Assert.Equal("dataSource.source", Assert.Throws<QueryRequestException>(() => shaper.Validate(Bind("""{ "dataSource": { "source": "Nope" }, "columns": ["Id"] }"""))).Path);
			Assert.Equal("columns[0]", Assert.Throws<QueryRequestException>(() => shaper.Validate(Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Nope"] }"""))).Path);
		}

		[Fact]
		public void ADuplicateName_IgnoringCase_FailsAtStartup()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddQueryShaper<DuplicateSourceConfiguration>());

			Assert.Contains("'Products'", ex.Message);
		}

		[Fact]
		public void DescribeSources_ListsTheCatalog_InRegistrationOrder_UnderTheMemberFilter()
		{
			var all = Shaper().DescribeSources();
			var vendor = Provider().GetRequiredService<IQueryShaperFactory>().Create(Vendor).DescribeSources();

			Assert.Equal(["Products", "Categories", "Elsewhere"], all.Select(s => s.Name));
			Assert.Equal(typeof(Product), all[0].Fields.Root);
			Assert.True(all[0].Fields.Searchable);
			Assert.Contains(all[0].Fields.Fields, f => f.Name == nameof(Product.Quantity));
			Assert.DoesNotContain(vendor[0].Fields.Fields, f => f.Name == nameof(Product.Quantity));
		}

		[Fact]
		public void DescribeSource_DescribesOneByName()
		{
			var category = Shaper().DescribeSource("products", "Category");

			Assert.Equal(typeof(Category), category.ChainType);
			Assert.Contains(category.Fields, f => f.Name == nameof(Category.Name));
			Assert.Equal("source", Assert.Throws<QueryRequestException>(() => Shaper().DescribeSource("Nope")).Path);
		}
	}
}
