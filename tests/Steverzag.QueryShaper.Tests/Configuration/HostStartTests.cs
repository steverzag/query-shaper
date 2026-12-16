using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Configuration
{
	/// <summary>Decision 145: the checks that need the final options or the app's services run when the host starts.</summary>
	public class HostStartTests
	{
		private sealed class Server : IHostedService
		{
			public bool Started { get; private set; }

			public Task StartAsync(CancellationToken cancellationToken)
			{
				Started = true;
				return Task.CompletedTask;
			}

			public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
		}

		public sealed class AccentSearchConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureSearch<Product>(["Name"], caseSensitive: false, ignoreAccents: true);
		}

		public sealed class UnmappedDefaultOrderConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<ShopOrder>([new(nameof(ShopOrder.Note))]);
		}

		private static IHost Build(Action<IServiceCollection> configure)
		{
			var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
			builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));
			builder.Services.AddSingleton<Server>().AddHostedService(sp => sp.GetRequiredService<Server>());
			configure(builder.Services);
			return builder.Build();
		}

		private static async Task<string> FailsToStart(Action<IServiceCollection> configure)
		{
			using var host = Build(configure);

			var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());

			Assert.False(host.Services.GetRequiredService<Server>().Started);
			return ex.Message;
		}

		[Fact]
		public async Task InvalidOptions_StopTheHost()
		{
			var message = await FailsToStart(s => s.AddQueryShaper<ShopNoConfiguration>(o => o.MaxFilters = 0));

			Assert.Contains(nameof(QueryShaperOptions.MaxFilters), message);
		}

		[Fact]
		public async Task AMapTheStoresPresetRejects_StopsTheHost_NamingTheStore()
		{
			var message = await FailsToStart(s => s.AddQueryShaper<RoundedPriceInHidingStoreConfiguration>());

			Assert.StartsWith("In the store 'Shop': ", message);
		}

		[Fact]
		public async Task AccentSearch_OnAPresetThatCantFold_StopsTheHost()
		{
			var message = await FailsToStart(s => s.AddQueryShaper<AccentSearchConfiguration>(o => o.QueryPreset = new QueryPreset { FoldAccents = null }));

			Assert.Contains("ignoreAccents", message);
		}

		[Fact]
		public async Task MappedOnly_WithoutTheContext_StopsTheHost()
		{
			var message = await FailsToStart(s => s.AddQueryShaper<ShopNoConfiguration>(o => o.QueryPreset = new QueryPreset().MappedOnly<ShopContext>()));

			Assert.Contains("MappedOnly<ShopContext>() needs ShopContext", message);
		}

		[Fact]
		public async Task ADefaultOrderTheModelDoesntMap_StopsTheHost()
		{
			var message = await FailsToStart(s => s
				.AddDbContext<ShopContext>(o => o.UseSqlite("Data Source=:memory:"))
				.AddQueryShaper<UnmappedDefaultOrderConfiguration>(o => o.QueryPreset = new QueryPreset().MappedOnly<ShopContext>()));

			Assert.Contains("default order of ShopOrder", message);
		}

		[Fact]
		public async Task AScopedShaper_IsCheckedToo()
		{
			var message = await FailsToStart(s => s
				.AddQueryShaper<ShopNoConfiguration>(o => o.MaxFilters = 0)
				.AddScopedQueryShaper(_ => SelectorPolicy.All));

			Assert.Contains(nameof(QueryShaperOptions.MaxFilters), message);
		}

		[Fact]
		public async Task AValidConfiguration_Starts_AndRunsAStartupStepOnce()
		{
			var runs = 0;
			using var host = Build(s => s
				.AddQueryShaper<ShopNoConfiguration>(o => o.QueryPreset = new QueryPreset().AtStartup((_, preset) =>
				{
					runs++;
					return preset;
				}))
				.AddQueryShaper<ProductSearchAndMapConfiguration>()
				.AddScopedQueryShaper(_ => SelectorPolicy.All));

			await host.StartAsync();
			Assert.Equal(1, runs);

			using var scope = host.Services.CreateScope();
			_ = scope.ServiceProvider.GetRequiredService<IQueryShaper>();
			Assert.Equal(1, runs);
			Assert.True(host.Services.GetRequiredService<Server>().Started);
			await host.StopAsync();
		}
	}
}
