using System.Diagnostics.CodeAnalysis;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection
{
	/// <summary>Registers QueryShaper with dependency injection.</summary>
	[RequiresUnreferencedCode(TrimmingMessages.Unreferenced), RequiresDynamicCode(TrimmingMessages.Dynamic)]
	public static class QueryShaperServiceCollectionExtensions
	{
		/// <summary>
		/// Registers <see cref="IQueryShaper"/>, <see cref="IQueryShaperFactory"/>, <see cref="IMapper"/> and
		/// <see cref="IBaseSearchConfiguration"/> as singletons, filled with the maps and searches of
		/// <typeparamref name="TConfiguration"/>.
		/// </summary>
		/// <remarks>
		/// It can be called more than once: every configuration adds to the same maps and searches, and the options
		/// compose in the standard way. Invalid options, and a map, default order or search its preset can't run, stop a
		/// generic host (ASP.NET Core included) when it starts; with no host, they fail when <see cref="IQueryShaper"/> is
		/// first resolved.
		/// </remarks>
		/// <typeparam name="TConfiguration">The configuration whose maps and searches to register.</typeparam>
		/// <param name="services">The service collection.</param>
		/// <param name="configure">Sets the <see cref="QueryShaperOptions"/>, or <see langword="null"/> to keep the defaults.</param>
		/// <returns>The service collection, to chain more calls.</returns>
		/// <exception cref="InvalidOperationException">A map is invalid, or a source name is taken.</exception>
		/// <exception cref="ArgumentException">A search lookup, a default order or a source name is invalid.</exception>
		/// <example><code>services.AddQueryShaper&lt;AppQueryShaperConfig&gt;(o => o.MaxPageSize = 50);</code></example>
		public static IServiceCollection AddQueryShaper<TConfiguration>(this IServiceCollection services, Action<QueryShaperOptions>? configure = null)
			where TConfiguration : QueryShaperConfiguration, new()
		{
			var sources = GetOrCreateSingleton(services, () => new SourceCatalog(), _ => { });
			var mapper = GetOrCreateSingleton(services, () => new Mapper(), m => services.AddSingleton<IMapper>(sp =>
			{
				m.UseOptions(sp.GetRequiredService<IOptions<QueryShaperOptions>>(), sources);
				return m;
			}));
			var search = GetOrCreateSingleton(services, () => new BaseSearchConfiguration(), s => services.AddSingleton<IBaseSearchConfiguration>(s));
			var defaultOrders = GetOrCreateSingleton(services, () => new DefaultOrderConfiguration(), _ => { });

			_ = InMemoryFunctions.Set;
			var builder = new QueryShaperConfigurationBuilder(mapper, search, defaultOrders, sources);
			new TConfiguration().Apply(builder);

			services.AddOptions<QueryShaperOptions>();
			if (configure is not null)
			{
				services.Configure(configure);
			}
			services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<QueryShaperOptions>, PresetStartup>());
			services.TryAddSingleton<IQueryShaper, DefaultQueryShaper>();
			services.TryAddSingleton<IQueryShaperFactory, DefaultQueryShaperFactory>();
			services.AddOptions<HostStartCheck>()
				.Configure<IServiceProvider>((_, provider) => provider.GetRequiredService<IQueryShaperFactory>())
				.ValidateOnStart();

			return services;
		}

		/// <summary>
		/// Makes the injected <see cref="IQueryShaper"/> one per request, created by <see cref="IQueryShaperFactory"/> with
		/// the selector policy <paramref name="policy"/> returns, such as the caller's role policy.
		/// </summary>
		/// <remarks>
		/// Call it after <see cref="AddQueryShaper{TConfiguration}"/>. It replaces the singleton registration, so every
		/// endpoint that injects <see cref="IQueryShaper"/> gets the request's policy, and none can miss it. A singleton
		/// that injects <see cref="IQueryShaper"/> then can't be resolved (scope validation reports it).
		/// <see cref="IQueryShaperFactory"/> stays a singleton, for code that wants another filter.
		/// </remarks>
		/// <param name="services">The service collection.</param>
		/// <param name="policy">The request's policy, from the request's services; <see cref="SelectorPolicy.All"/> adds nothing.</param>
		/// <returns>The service collection, to chain more calls.</returns>
		/// <exception cref="InvalidOperationException"><see cref="AddQueryShaper{TConfiguration}"/> hasn't been called.</exception>
		/// <example><code>services.AddScopedQueryShaper(sp => RoleFilters.For(sp.GetRequiredService&lt;CurrentUser&gt;()));</code></example>
		public static IServiceCollection AddScopedQueryShaper(this IServiceCollection services, Func<IServiceProvider, SelectorPolicy> policy)
		{
			ArgumentNullException.ThrowIfNull(policy);
			return ReplaceShaper(services, sp => sp.GetRequiredService<IQueryShaperFactory>().Create(policy(sp)));
		}

		/// <summary>
		/// Makes the injected <see cref="IQueryShaper"/> one per request as
		/// <see cref="AddScopedQueryShaper(IServiceCollection, Func{IServiceProvider, SelectorPolicy})"/> does, also bound with
		/// <see cref="IQueryShaper.WithContext{TContext}(TContext)"/> to the request's <typeparamref name="TContext"/>, so
		/// endpoints read named sources, relations, row sets and blends without binding.
		/// </summary>
		/// <remarks>
		/// Bound to a store's database, a shaper also applies the store's preset and relations to a query an endpoint passes it
		/// (<c>Table(db.Products, request)</c>); bound to a context that holds several, call
		/// <see cref="IQueryShaper.InStore{TDb}"/> for that. Binding costs a few microseconds a request.
		/// </remarks>
		/// <typeparam name="TContext">The context the sources are registered for, resolved from the request's services.</typeparam>
		/// <param name="services">The service collection.</param>
		/// <param name="policy">The request's policy, from the request's services; <see cref="SelectorPolicy.All"/> adds nothing.</param>
		/// <returns>The service collection, to chain more calls.</returns>
		/// <exception cref="InvalidOperationException"><see cref="AddQueryShaper{TConfiguration}"/> hasn't been called.</exception>
		/// <example><code>services.AddScopedQueryShaper&lt;ReportContext&gt;(sp => RoleFilters.For(sp.GetRequiredService&lt;CurrentUser&gt;()));</code></example>
		public static IServiceCollection AddScopedQueryShaper<TContext>(this IServiceCollection services, Func<IServiceProvider, SelectorPolicy> policy)
			where TContext : notnull
		{
			ArgumentNullException.ThrowIfNull(policy);
			return ReplaceShaper(services, sp => sp.GetRequiredService<IQueryShaperFactory>().Create(policy(sp)).WithContext(sp.GetRequiredService<TContext>()));
		}

		private static IServiceCollection ReplaceShaper(IServiceCollection services, Func<IServiceProvider, IQueryShaper> create)
		{
			ArgumentNullException.ThrowIfNull(services);
			if (!services.Any(d => d.ServiceType == typeof(IQueryShaperFactory)))
			{
				throw new InvalidOperationException("Call AddQueryShaper before AddScopedQueryShaper.");
			}
			services.RemoveAll<IQueryShaper>();
			services.AddScoped(create);
			return services;
		}

		private static TInstance GetOrCreateSingleton<TInstance>(
			IServiceCollection services,
			Func<TInstance> factory,
			Action<TInstance> registerContract)
			where TInstance : class
		{
			var existing = services
				.FirstOrDefault(descriptor => descriptor.ServiceType == typeof(TInstance))?
				.ImplementationInstance as TInstance;

			if (existing is not null)
				return existing;

			var instance = factory();
			services.AddSingleton(instance);
			registerContract(instance);
			return instance;
		}
	}
}
