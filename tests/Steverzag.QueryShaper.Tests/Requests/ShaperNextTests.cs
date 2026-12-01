using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.MetaData;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// <see cref="IQueryShaper.Next{T}(string)"/>: completion under the shaper's own member filter, so a factory-created
	/// shaper suggests exactly what its requests accept (Shapely Shop finding N2).
	/// </summary>
	public class ShaperNextTests
	{
		// The global filter hides Description; a vendor also may not see stock quantities.
		private static readonly MemberFilter Global = MemberFilter.All.Hide<Product>(p => p.Description);
		private static readonly MemberFilter Vendor = MemberFilter.All.Hide<Product>(p => p.Quantity);

		private static IQueryShaperFactory Factory() => new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.MemberFilter = Global)
			.BuildServiceProvider().GetRequiredService<IQueryShaperFactory>();

		private static IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.MemberFilter = Global)
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static string[] Names(SelectorContinuations next) => [.. next.Members.Select(m => m.Name)];

		[Fact]
		public void TheShaper_AnswersUnderTheGlobalFilter()
		{
			var names = Names(Shaper().Next<Product>(""));

			Assert.Contains(nameof(Product.Quantity), names);
			Assert.DoesNotContain(nameof(Product.Description), names);
		}

		[Fact]
		public void AFactoryShaper_AnswersUnderBothFilters()
		{
			var names = Names(Factory().Create(Vendor).Next<Product>(""));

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
			foreach (var prefix in new[] { "", "Category.", "Reviews|$FN_ELM_FIRST|", "Name|" })
			{
				Assert.Equal(Names(combined.Next<Product>(prefix)), Names(shaper.Next<Product>(prefix)));
				Assert.Equal(combined.Next<Product>(prefix).Functions.Count, shaper.Next<Product>(prefix).Functions.Count);
			}
		}

		[Fact]
		public void TheNonGenericForm_GivesTheSameAnswer()
		{
			var shaper = Factory().Create(Vendor);

			Assert.Equal(Names(shaper.Next<Product>("Category.")), Names(shaper.Next(typeof(Product), "Category.")));
			Assert.DoesNotContain(nameof(Product.Quantity), Names(shaper.Next(typeof(Product), "")));
		}

		[Theory]
		[InlineData("Quantity|")]
		[InlineData("Nope.")]
		public void APrefixThatDoesntParse_IsARequestErrorAtPrefix(string prefix)
		{
			var shaper = Factory().Create(Vendor);

			var ex = Assert.Throws<QueryRequestException>(() => shaper.Next<Product>(prefix));
			Assert.Equal("prefix", ex.Path);
			Assert.IsType<SelectorParseException>(ex.InnerException);

			var nonGeneric = Assert.Throws<QueryRequestException>(() => shaper.Next(typeof(Product), prefix));
			Assert.Equal("prefix", nonGeneric.Path);
		}

		[Fact]
		public void AHiddenMember_InThePrefix_FailsLikeAMissingOne()
		{
			var ex = Assert.Throws<QueryRequestException>(() => Factory().Create(Vendor).Next<Product>("Quantity|"));
			Assert.Equal("Property 'Quantity' was not found on type 'Product'. Position 0 in 'Quantity'.", ex.Detail);
		}
	}
}
