#pragma warning disable CS0618 // GroupRequest and ApplyGrouped are obsolete (decision 083) and still tested until removed.
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// <see cref="QueryShaperOptions.MaxGroupPageSize"/> and <see cref="QueryShaperOptions.DefaultGroupPageSize"/>: a
	/// grouped request's page has its own caps, so a report can get every group without raising the grids' (Shapely
	/// Shop finding N3). Seed: 4 products in 2 categories, NullableQuantity gives 4 groups.
	/// </summary>
	public class GroupPageSizeTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<ProductSearchAndMapConfiguration>(configure)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static GroupRequest Group(string page = "")
			=> JsonSerializer.Deserialize<GroupRequest>($$"""{ "groupBy": ["NullableQuantity"] {{page}} }""", Web)!;

		private static QueryRequest Grid(string page = "")
			=> JsonSerializer.Deserialize<QueryRequest>($$"""{ {{page}} }""", Web)!;

		[Fact]
		public void Unset_AGroupedPageUsesTheGridCaps()
		{
			using var context = Database.CreateContext();
			var ex = Assert.Throws<QueryRequestException>(() => Shaper().ApplyGroupedPaged(context.Products, Group(""", "page": { "size": 500 }""")));

			Assert.Equal("page.size", ex.Path);
			Assert.Equal("The page size can't be more than 100, not 500.", ex.Detail);
			Assert.Equal(10, Shaper().ApplyGroupedPaged(context.Products, Group()).PageSize);
		}

		[Fact]
		public void MaxGroupPageSize_AllowsALargerGroupedPage_AndLeavesTheGridsAlone()
		{
			var shaper = Shaper(o => o.MaxGroupPageSize = 500);
			using var context = Database.CreateContext();

			var page = shaper.ApplyGroupedPaged(context.Products, Group(""", "page": { "size": 500 }"""));
			Assert.Equal((500, 4), (page.PageSize, page.Rows.Count()));

			var ex = Assert.Throws<QueryRequestException>(() => shaper.ApplyPaged(context.Products, Grid(""" "page": { "size": 500 }""")));
			Assert.Equal("The page size can't be more than 100, not 500.", ex.Detail);
		}

		[Fact]
		public void MaxGroupPageSize_IsAlsoACap()
		{
			using var context = Database.CreateContext();
			var ex = Assert.Throws<QueryRequestException>(
				() => Shaper(o => o.MaxGroupPageSize = 500).ApplyGroupedPaged(context.Products, Group(""", "page": { "size": 501 }""")));
			Assert.Equal(("page.size", "The page size can't be more than 500, not 501."), (ex.Path, ex.Detail));
		}

		[Fact]
		public void DefaultGroupPageSize_IsUsedWithoutAPage_AndLeavesTheGridsAlone()
		{
			var shaper = Shaper(o => { o.MaxGroupPageSize = 500; o.DefaultGroupPageSize = 300; });
			using var context = Database.CreateContext();

			Assert.Equal(300, shaper.ApplyGroupedPaged(context.Products, Group()).PageSize);
			Assert.Equal(10, shaper.ApplyPaged(context.Products.OrderBy(p => p.Id), Grid()).PageSize);
		}

		[Fact]
		public void ASmallerMax_WithoutADefault_CapsTheGridDefault()
		{
			using var context = Database.CreateContext();
			Assert.Equal(3, Shaper(o => o.MaxGroupPageSize = 3).ApplyGroupedPaged(context.Products, Group()).PageSize);
		}

		[Fact]
		public async Task TheEfAddOn_UsesTheGroupedCaps()
		{
			var shaper = Shaper(o => o.MaxGroupPageSize = 500);
			using var context = Database.CreateContext();

			var page = await shaper.ApplyGroupedPagedAsync(context.Products, Group(""", "page": { "size": 500 }"""));
			Assert.Equal(500, page.PageSize);

			var ex = await Assert.ThrowsAsync<QueryRequestException>(
				() => shaper.ApplyGroupedPagedAsync(context.Products, Group(""", "page": { "size": 501 }""")));
			Assert.Equal("page.size", ex.Path);
		}

		[Theory]
		[InlineData(0, null, "DefaultGroupPageSize and MaxGroupPageSize must be at least 1 when set.")]
		[InlineData(null, 0, "DefaultGroupPageSize and MaxGroupPageSize must be at least 1 when set.")]
		[InlineData(50, 60, "DefaultGroupPageSize (60) can't be more than MaxGroupPageSize (50).")]
		[InlineData(null, 200, "DefaultGroupPageSize (200) can't be more than MaxGroupPageSize (100).")]
		public void InvalidOptions_FailAtStartup(int? max, int? @default, string message)
		{
			var ex = Assert.Throws<InvalidOperationException>(() => Shaper(o => { o.MaxGroupPageSize = max; o.DefaultGroupPageSize = @default; }));
			Assert.Equal($"QueryShaperOptions: {message}", ex.Message);
		}

		[Fact]
		public void TheDescription_ReportsTheGroupedCaps()
		{
			var limits = Shaper(o => { o.MaxGroupPageSize = 500; o.DefaultGroupPageSize = 300; }).DescribeFields<Product>().Limits;
			Assert.Equal((500, 300, 100, 10), (limits.MaxGroupPageSize, limits.DefaultGroupPageSize, limits.MaxPageSize, limits.DefaultPageSize));

			var unset = Shaper().DescribeFields<Product>().Limits;
			Assert.Equal((100, 10), (unset.MaxGroupPageSize, unset.DefaultGroupPageSize));
		}
	}
}
