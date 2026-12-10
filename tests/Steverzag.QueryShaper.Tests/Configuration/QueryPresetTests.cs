using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Configuration
{
	/// <summary>
	/// <see cref="QueryPreset.AtStartup"/>: the hook through which an add-on reads what only the container has, such as
	/// an EF Core model (decision 110.4). <c>AddQueryShaper</c> runs the steps once; the app writes no call.
	/// </summary>
	public class QueryPresetTests
	{
		private sealed class Marker;

		[Fact]
		public void TheSteps_RunOnce_InOrder_WithTheAppsServices()
		{
			var calls = new List<string>();
			var marker = new Marker();
			var provider = new ServiceCollection()
				.AddSingleton(marker)
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.QueryPreset = new QueryPreset()
					.AtStartup((sp, p) => { calls.Add("first"); Assert.Same(marker, sp.GetRequiredService<Marker>()); return p; })
					.AtStartup((_, p) => { calls.Add("second"); return p with { Policy = SelectorPolicy.All.Hide<Product>(x => x.Name) }; }))
				.BuildServiceProvider();

			var shaper = provider.GetRequiredService<IQueryShaper>();
			provider.GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All);

			Assert.Equal(["first", "second"], calls);
			Assert.DoesNotContain(shaper.DescribeFields<Product>(depth: 1).Fields, f => f.Name == nameof(Product.Name));
		}

		[Fact]
		public void AStep_AddingAStep_HasItRunToo()
		{
			var ran = false;
			var provider = new ServiceCollection()
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.QueryPreset = new QueryPreset()
					.AtStartup((_, p) => p.AtStartup((_, q) => { ran = true; return q; })))
				.BuildServiceProvider();

			provider.GetRequiredService<IQueryShaper>();

			Assert.True(ran);
		}

		[Fact]
		public void AStep_ReturningNull_FailsWhenTheShaperIsResolved()
		{
			var provider = new ServiceCollection()
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.QueryPreset = new QueryPreset().AtStartup((_, _) => null!))
				.BuildServiceProvider();

			Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IQueryShaper>());
		}

		[Fact]
		public void AtStartup_LeavesThePresetUnchanged_AndRejectsNull()
		{
			var preset = new QueryPreset();

			var withStep = preset.AtStartup((_, p) => p);

			Assert.NotSame(preset, withStep);
			Assert.Throws<ArgumentNullException>(() => preset.AtStartup(null!));
		}
	}
}
