using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Configuration.Filtering;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Pagination;
using Steverzag.QueryShaper.Tests.Infrastructure;
using Steverzag.QueryShaper.Tests.Mapping;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>A configured search looks only in the lookups the shaper's member filter allows (decision 060, Shapely Shop finding 7).</summary>
	public class SearchMemberFilterTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly MemberFilter NoDescription = MemberFilter.All.Hide<Product>(p => p.Description);
		private static readonly MemberFilter NoCategoryName = MemberFilter.All.Hide<Category>(c => c.Name);
		private static readonly MemberFilter NothingSearchable = NoDescription.Hide<Product>(p => p.Name).Hide<Category>(c => c.Name);

		private static ServiceProvider Provider(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<ProductThreeLookupsConfiguration>(configure).BuildServiceProvider();

		private static IQueryShaper Shaper(MemberFilter filter, Action<QueryShaperOptions>? configure = null)
			=> Provider(configure).GetRequiredService<IQueryShaperFactory>().Create(filter);

		private static QueryRequest Search(string text) => JsonSerializer.Deserialize<QueryRequest>($$"""{ "search": "{{text}}" }""", Web)!;

		private int[] Ids(IQueryShaper shaper, string search)
		{
			using var context = Database.CreateContext();
			return [.. shaper.Apply(context.Products, Search(search)).OrderBy(p => p.Id).Select(p => p.Id)];
		}

		[Fact]
		public void AHiddenLookup_IsSkipped_TheOthersStillSearch()
		{
			var admin = Shaper(MemberFilter.All);
			var vendor = Shaper(NoDescription);

			Assert.Equal([1], Ids(admin, "steel"));
			Assert.Empty(Ids(vendor, "steel"));
			Assert.Equal([1], Ids(vendor, "hamm"));
			Assert.Equal([2, 4], Ids(vendor, "garden"));
		}

		[Fact]
		public void ALookupThroughANavigation_IsCheckedOnTheRelatedType()
		{
			Assert.Equal([1, 3], Ids(Shaper(MemberFilter.All), "tools"));
			Assert.Empty(Ids(Shaper(NoCategoryName), "tools"));
		}

		[Fact]
		public void TheGlobalFilter_AppliesToTheInjectedShaper()
		{
			using var provider = Provider(o => o.MemberFilter = NoDescription);
			using var context = Database.CreateContext();

			Assert.Empty(provider.GetRequiredService<IQueryShaper>().Apply(context.Products, Search("steel")));
		}

		[Fact]
		public void EveryLookupHidden_IsA400AtSearch()
		{
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => Shaper(NothingSearchable).Apply(context.Products, Search("hamm")).ToList());

			Assert.Equal("search", ex.Path);
			Assert.Equal("Searching Product isn't allowed.", ex.Detail);
		}

		[Fact]
		public void EveryLookupHidden_ABlankSearchStillPasses()
		{
			using var context = Database.CreateContext();

			Assert.Equal(4, Shaper(NothingSearchable).Apply(context.Products, Search(" ")).Count());
		}

		[Fact]
		public void EveryLookupHidden_ApplySearchAndPagingThrowToo()
		{
			var shaper = Shaper(NothingSearchable);
			using var context = Database.CreateContext();

			Assert.Equal("", Assert.Throws<QueryRequestException>(() => shaper.ApplySearch(context.Products, "hamm")).Path);
			Assert.Equal("search", Assert.Throws<QueryRequestException>(() => shaper.ApplyPaged(context.Products.OrderBy(p => p.Id), Search("hamm"))).Path);
		}

		[Fact]
		public void Searchable_IsFalse_WhenEveryLookupIsHidden()
		{
			Assert.True(Shaper(NoDescription).DescribeFields<Product>(depth: 1).Searchable);
			Assert.True(Shaper(NoDescription).DescribeColumns<Product, ProductLabel>().Searchable);
			Assert.False(Shaper(NothingSearchable).DescribeFields<Product>(depth: 1).Searchable);
			Assert.False(Shaper(NothingSearchable).DescribeColumns<Product, ProductLabel>().Searchable);
		}

		[Fact]
		public void AnExpressionSearch_IsNotChecked()
		{
			var shaper = new ServiceCollection().AddQueryShaper<ProductExpressionSearchConfiguration>().BuildServiceProvider()
				.GetRequiredService<IQueryShaperFactory>().Create(NoDescription);

			Assert.Equal([1], Ids(shaper, "Steel"));
			Assert.True(shaper.DescribeFields<Product>(depth: 1).Searchable);
		}

		[Fact]
		public void TwoFiltersOnOneConfiguration_EachGetTheirOwnSearch()
		{
			var factory = Provider().GetRequiredService<IQueryShaperFactory>();
			using var context = Database.CreateContext();
			var rows = context.Products.Include(p => p.Category).ToList().AsQueryable();

			Parallel.For(0, 100, i =>
			{
				var shaper = factory.Create(i % 2 == 0 ? NoDescription : NoCategoryName);
				var ids = shaper.Apply(rows, Search("steel")).Select(p => p.Id).ToArray();
				Assert.Equal(i % 2 == 0 ? [] : [1], ids);
			});
		}

		[Fact]
		public void Reconfiguring_DropsTheSearchesBuiltForAFilter()
		{
			using var provider = Provider();
			var shaper = provider.GetRequiredService<IQueryShaperFactory>().Create(NoCategoryName);
			Assert.Empty(Ids(shaper, "Tools"));

			provider.GetRequiredService<BaseSearchConfiguration>().Configure<Product>((p, s) => p.Category.Name.Contains(s));

			Assert.Equal([1, 3], Ids(shaper, "Tools"));
		}

		[Fact]
		public void TheTrustedExtension_StillSearchesEveryLookup()
		{
			var configuration = new BaseSearchConfiguration().Configure<Product>(["Description|$FN_COALESCE(\"\")"]);
			using var context = Database.CreateContext();

			Assert.Equal([1], context.Products.ApplyBaseFilter("steel", configuration).Select(p => p.Id));
		}
	}

	public class ProductThreeLookupsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddMap<Product, ProductLabel>(m => m.ForMember(d => d.Name, "Category.Name"))
			.ConfigureSearch<Product>([nameof(Product.Name), "Description|$FN_COALESCE(\"\")", "Category.Name"]);
	}

	public class ProductExpressionSearchConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureSearch<Product>((p, s) => p.Description != null && p.Description.Contains(s));
	}
}
