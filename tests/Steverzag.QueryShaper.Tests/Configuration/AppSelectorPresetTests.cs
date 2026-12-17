using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Configuration
{
	public sealed class RoundedPrice
	{
		public int Id { get; set; }

		public decimal Rounded { get; set; }
	}

	internal static class NegatedRound
	{
		// Round gives its value negated, so a map shows it and an order on it runs backwards.
		public static readonly QueryPreset Preset = new()
		{
			Policy = SelectorPolicy.All.RewriteBuiltIn("Round", type => type == typeof(decimal), Expression.Negate),
		};

		public static readonly QueryPreset HidesPrice = new() { Policy = SelectorPolicy.All.Hide<Product>(p => p.Price) };
	}

	public sealed class RoundedPriceConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddMap<Product, RoundedPrice>(m => m.ForMember(r => r.Rounded, "Price|Round()"))
			.ConfigureDefaultOrder<Product>([new("Price|Round()")]);
	}

	public abstract class RoundedPriceInStoreConfiguration(QueryPreset preset) : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddMap<Product, RoundedPrice>(m => m.ForMember(r => r.Rounded, "Price|Round()"))
			.ConfigureDefaultOrder<Product>([new("Price|Round()")])
			.Store("Shop", (TestDbContext db) => db, preset, s => s.AddSource("Products", db => db.Products));
	}

	public sealed class RoundedPriceInNegatingStoreConfiguration() : RoundedPriceInStoreConfiguration(NegatedRound.Preset);

	public sealed class RoundedPriceInPlainStoreConfiguration() : RoundedPriceInStoreConfiguration(new QueryPreset());

	public sealed class RoundedPriceInHidingStoreConfiguration() : RoundedPriceInStoreConfiguration(NegatedRound.HidesPrice);

	/// <summary>
	/// Decision 134: selectors the app writes in code (maps, default orders, fallback orders, unique keys) are parsed
	/// under the preset of the query they're in, not the caller's rules, and checked when the shaper is created.
	/// </summary>
	public class AppSelectorPresetTests
	{
		private static readonly IQueryable<Product> Products = new[]
		{
			new Product { Id = 1, Name = "Low", Price = 1.4m },
			new Product { Id = 2, Name = "High", Price = 3.4m },
			new Product { Id = 3, Name = "Mid", Price = 2.4m },
		}.AsDatabase();

		private static ServiceProvider Services<TConfiguration>(QueryPreset? preset) where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider();

		[Fact]
		public void AMap_UsesThePresetsVersionOfABuiltIn()
		{
			using var services = Services<RoundedPriceConfiguration>(NegatedRound.Preset);

			var rows = services.GetRequiredService<IQueryShaper>().Map<Product, RoundedPrice>(Products).ToList();

			Assert.Equal([-1m, -3m, -2m], rows.Select(r => r.Rounded));
		}

		[Fact]
		public void TheInjectedMapper_UsesThePresetToo()
		{
			using var services = Services<RoundedPriceConfiguration>(NegatedRound.Preset);

			var rows = services.GetRequiredService<IMapper>().Map<Product, RoundedPrice>(Products).ToList();

			Assert.Equal([-1m, -3m, -2m], rows.Select(r => r.Rounded));
		}

		[Fact]
		public void AnInMemorySource_GetsNoPreset()
		{
			using var services = Services<RoundedPriceConfiguration>(NegatedRound.Preset);
			var shaper = services.GetRequiredService<IQueryShaper>();
			var inMemory = Products.ToList().AsQueryable();

			Assert.Equal([1m, 3m, 2m], shaper.Map<Product, RoundedPrice>(inMemory).Select(r => r.Rounded));
			Assert.Equal(["Low", "Mid", "High"], shaper.Query(inMemory, new QueryRequest()).Select(p => p.Name));
		}

		[Fact]
		public void WithoutAPreset_AMapUsesTheBuiltIn()
		{
			using var services = Services<RoundedPriceConfiguration>(null);

			var rows = services.GetRequiredService<IQueryShaper>().Map<Product, RoundedPrice>(Products).ToList();

			Assert.Equal([1m, 3m, 2m], rows.Select(r => r.Rounded));
		}

		[Fact]
		public void ACallersRules_DontApplyToAMap()
		{
			using var services = Services<RoundedPriceConfiguration>(NegatedRound.Preset);
			var shaper = services.GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Hide<Product>(p => p.Price));

			var rows = shaper.Map<Product, RoundedPrice>(Products).ToList();

			Assert.Equal([-1m, -3m, -2m], rows.Select(r => r.Rounded));
			Assert.Throws<QueryRequestException>(() => shaper.Order(Products, [new("Price")]).ToList());
		}

		[Fact]
		public void ADefaultOrder_UsesThePresetsVersionOfABuiltIn()
		{
			using var services = Services<RoundedPriceConfiguration>(NegatedRound.Preset);

			var names = services.GetRequiredService<IQueryShaper>().Query(Products, new QueryRequest()).Select(p => p.Name).ToList();

			Assert.Equal(["High", "Mid", "Low"], names);
		}

		[Fact]
		public void AFallbackOrder_UsesThePresetsVersionOfABuiltIn()
		{
			using var services = Services<ProductSearchAndMapConfiguration>(NegatedRound.Preset);

			var names = services.GetRequiredService<IQueryShaper>().Pipeline()
				.ForPaging(Products, new QueryRequest(), [new OrderParameters("Price|Round()")]).Select(p => p.Name).ToList();

			Assert.Equal(["High", "Mid", "Low"], names);
		}

		[Fact]
		public void AUniqueKey_UsesThePresetsVersionOfABuiltIn()
		{
			using var services = Services<ProductSearchAndMapConfiguration>(NegatedRound.Preset);

			var page = services.GetRequiredService<IQueryShaper>().Pipeline()
				.ForCursor(Products, new QueryRequest(), [new OrderParameters("Price|Round()")]);

			Assert.Equal(["High", "Mid", "Low"], page.Rows.Select(r => r.Item.Name).ToList());
		}

		[Fact]
		public void AMapReadingAMemberThePresetHides_StopsTheShaper_NamingTheMapAndMember()
		{
			using var services = Services<RoundedPriceConfiguration>(NegatedRound.HidesPrice);

			var ex = Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IQueryShaper>());

			Assert.Equal("Can't map 'RoundedPrice.Rounded' in the map Product -> RoundedPrice from its ForMember selector 'Price|Round()' under the preset: "
				+ "Property 'Price' on 'Product' is not allowed. The preset hides it.", ex.Message);
		}

		[Fact]
		public void AMapUsingAFunctionThePresetHides_SaysTheFunctionIsntAvailable()
		{
			using var services = Services<RoundedPriceConfiguration>(new QueryPreset { Policy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "Round") });

			var ex = Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IQueryShaper>());

			Assert.Contains("under the preset: 'Round' isn't available", ex.Message);
			Assert.DoesNotContain("The preset hides it.", ex.Message);
		}

		[Fact]
		public void AFallbackOrderReadingAMemberThePresetHides_SaysSo()
		{
			using var services = Services<ProductSearchAndMapConfiguration>(NegatedRound.HidesPrice);
			var pipeline = services.GetRequiredService<IQueryShaper>().Pipeline();

			var ex = Assert.Throws<InvalidOperationException>(() => pipeline.ForPaging(Products, new QueryRequest(), [new OrderParameters("Price")]));

			Assert.EndsWith("Property 'Price' on 'Product' is not allowed. The preset hides it.", ex.Message);
		}

		[Fact]
		public void AClientReadingAMemberThePresetHides_StillReadsNotFound()
		{
			using var services = Services<ProductSearchAndMapConfiguration>(NegatedRound.HidesPrice);

			var ex = Assert.Throws<QueryRequestException>(() => services.GetRequiredService<IQueryShaper>().Order(Products, [new("Price")]));

			Assert.Equal("Property 'Price' was not found on type 'Product'. Position 0 in 'Price'.", ex.Detail);
		}

		[Fact]
		public void ADefaultOrderReadingAMemberThePresetHides_StopsTheShaper()
		{
			using var services = Services<DefaultOrderOnlyConfiguration>(NegatedRound.HidesPrice);

			var ex = Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IQueryShaper>());

			Assert.Contains("default order of Product", ex.Message);
			Assert.Contains("'Price|Round()'", ex.Message);
			Assert.EndsWith("Property 'Price' on 'Product' is not allowed. The preset hides it.", ex.Message);
		}

		[Fact]
		public void AStoresPreset_IsUsedOnlyWhenTheStoreIsPicked()
		{
			using var services = Services<RoundedPriceInNegatingStoreConfiguration>(null);
			var shaper = services.GetRequiredService<IQueryShaper>();

			Assert.Equal([1m, 3m, 2m], shaper.Map<Product, RoundedPrice>(Products).Select(r => r.Rounded).ToList());
			Assert.Equal([1m, 3m, 2m], services.GetRequiredService<IMapper>().Map<Product, RoundedPrice>(Products).Select(r => r.Rounded).ToList());
			Assert.Equal(["Low", "Mid", "High"], shaper.Query(Products, new QueryRequest()).Select(p => p.Name).ToList());

			var picked = shaper.InStore("Shop");
			Assert.Equal([-1m, -3m, -2m], picked.Map<Product, RoundedPrice>(Products).Select(r => r.Rounded).ToList());
			Assert.Equal(["High", "Mid", "Low"], picked.Query(Products, new QueryRequest()).Select(p => p.Name).ToList());
		}

		/// <summary>Decision 150: in no store, the app's selectors use the preset the client's do.</summary>
		[Fact]
		public void InNoStore_TheAppsPresetIsUsed_WhateverTheStoreOfTheType()
		{
			using var services = new ServiceCollection()
				.AddQueryShaper<RoundedPriceInPlainStoreConfiguration>(o => o.QueryPreset = NegatedRound.Preset)
				.BuildServiceProvider();
			var shaper = services.GetRequiredService<IQueryShaper>();

			Assert.Equal([-1m, -3m, -2m], shaper.Map<Product, RoundedPrice>(Products).Select(r => r.Rounded).ToList());
			Assert.Equal([-1m, -3m, -2m], services.GetRequiredService<IMapper>().Map<Product, RoundedPrice>(Products).Select(r => r.Rounded).ToList());
			Assert.Equal(["High", "Mid", "Low"], shaper.Query(Products, new QueryRequest()).Select(p => p.Name).ToList());
			Assert.Equal(["Low", "Mid", "High"], shaper.InStore("Shop").Query(Products, new QueryRequest()).Select(p => p.Name).ToList());
		}

		[Fact]
		public void AMapThePresetOfItsStoreRejects_StopsTheShaper_NamingTheStore()
		{
			using var services = Services<RoundedPriceInHidingStoreConfiguration>(null);

			var ex = Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IQueryShaper>());

			Assert.StartsWith("In the store 'Shop': ", ex.Message);
			Assert.Contains("'RoundedPrice.Rounded'", ex.Message);
		}

		public sealed class DefaultOrderOnlyConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<Product>([new("Price|Round()")]);
		}
	}
}
