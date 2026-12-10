using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// <see cref="IQueryShaper.Complete{T}(string)"/>: completion under the shaper's own member filter, so a factory-created
	/// shaper suggests exactly what its requests accept (Shapely Shop finding N2).
	/// </summary>
	public class ShaperCompleteTests
	{
		// The global filter hides Description; a vendor also may not see stock quantities.
		private static readonly SelectorPolicy Global = SelectorPolicy.All.Hide<Product>(p => p.Description);
		private static readonly SelectorPolicy Vendor = SelectorPolicy.All.Hide<Product>(p => p.Quantity);

		private static IQueryShaperFactory Factory() => new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.SelectorPolicy = Global)
			.BuildServiceProvider().GetRequiredService<IQueryShaperFactory>();

		private static IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.SelectorPolicy = Global)
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static string[] Names(SelectorContinuations next) => [.. next.Members.Select(m => m.Name)];

		[Fact]
		public void TheShaper_AnswersUnderTheGlobalFilter()
		{
			var names = Names(Shaper().Complete<Product>(""));

			Assert.Contains(nameof(Product.Quantity), names);
			Assert.DoesNotContain(nameof(Product.Description), names);
		}

		[Fact]
		public void AFactoryShaper_AnswersUnderBothFilters()
		{
			var names = Names(Factory().Create(Vendor).Complete<Product>(""));

			Assert.Contains(nameof(Product.Name), names);
			Assert.DoesNotContain(nameof(Product.Quantity), names);
			Assert.DoesNotContain(nameof(Product.Description), names);
		}

		[Fact]
		public void AFactoryShaper_MatchesTheFilterItsRequestsAreCheckedAgainst()
		{
			// What an app had to rebuild by hand before (the demo's CompleteSelector).
			var combined = Global.Only(context => Vendor.Allows(context));

			var shaper = Factory().Create(Vendor);
			foreach (var prefix in new[] { "", "Category.", "Reviews|First()|", "Name|" })
			{
				Assert.Equal(Names(combined.Complete<Product>(prefix)), Names(shaper.Complete<Product>(prefix)));
				Assert.Equal(combined.Complete<Product>(prefix).Functions.Count, shaper.Complete<Product>(prefix).Functions.Count);
			}
		}

		[Fact]
		public void TheNonGenericForm_GivesTheSameAnswer()
		{
			var shaper = Factory().Create(Vendor);

			Assert.Equal(Names(shaper.Complete<Product>("Category.")), Names(shaper.Complete(typeof(Product), "Category.")));
			Assert.DoesNotContain(nameof(Product.Quantity), Names(shaper.Complete(typeof(Product), "")));
		}

		[Theory]
		[InlineData("Quantity|")]
		[InlineData("Nope.")]
		public void APrefixThatDoesntParse_IsARequestErrorAtPrefix(string prefix)
		{
			var shaper = Factory().Create(Vendor);

			var ex = Assert.Throws<QueryRequestException>(() => shaper.Complete<Product>(prefix));
			Assert.Equal("prefix", ex.Path);
			Assert.IsType<SelectorParseException>(ex.InnerException);

			var nonGeneric = Assert.Throws<QueryRequestException>(() => shaper.Complete(typeof(Product), prefix));
			Assert.Equal("prefix", nonGeneric.Path);
		}

		[Fact]
		public void AHiddenMember_InThePrefix_FailsLikeAMissingOne()
		{
			var ex = Assert.Throws<QueryRequestException>(() => Factory().Create(Vendor).Complete<Product>("Quantity|"));
			Assert.Equal("Property 'Quantity' was not found on type 'Product'. Position 0 in 'Quantity'.", ex.Detail);
		}
	}
}
