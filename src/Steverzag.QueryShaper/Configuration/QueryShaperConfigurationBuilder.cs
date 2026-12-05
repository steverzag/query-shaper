using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Registration;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.Configuration
{
	/// <summary>
	/// Registers maps and searches inside <see cref="QueryShaperConfiguration.OnConfiguring"/>. Every configuration
	/// passed to <c>AddQueryShaper</c> adds to the same shared registry.
	/// </summary>
	public sealed class QueryShaperConfigurationBuilder
	{
		internal Mapper Mapper { get; }
		internal BaseSearchConfiguration SearchConfiguration { get; }
		internal DefaultOrderConfiguration DefaultOrders { get; }
		internal SourceCatalog Sources { get; }

		internal QueryShaperConfigurationBuilder(Mapper mapper, BaseSearchConfiguration searchConfiguration, DefaultOrderConfiguration defaultOrders, SourceCatalog sources)
		{
			Mapper = mapper;
			SearchConfiguration = searchConfiguration;
			DefaultOrders = defaultOrders;
			Sources = sources;
		}

		/// <summary>Registers a map from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>. The map is checked now, so a bad one fails at startup.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="configure">Sets the destination properties that don't come from a source property of the same name.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="InvalidOperationException">A value can't be converted to its destination property, or can be null where the destination can't.</exception>
		public QueryShaperConfigurationBuilder AddMap<TIn, TOut>(Action<MappingConfiguration<TIn, TOut>> configure)
		{
			ArgumentNullException.ThrowIfNull(configure);

			var configuration = new MappingConfiguration<TIn, TOut>();
			configure(configuration);
			Mapper.Register(configuration);
			return this;
		}

		/// <summary>Configures the search for <typeparamref name="T"/> as an expression of the row and the search text.</summary>
		/// <typeparam name="T">The type to search.</typeparam>
		/// <param name="searchExpression">The search, such as <c>(p, s) => p.Name.Contains(s)</c>. It isn't checked.</param>
		/// <returns>This builder, to chain more calls.</returns>
		public QueryShaperConfigurationBuilder ConfigureSearch<T>(Expression<Func<T, string, bool>> searchExpression)
		{
			SearchConfiguration.Configure(searchExpression);
			return this;
		}

		/// <summary>
		/// Configures the search for <typeparamref name="T"/>: a row matches when any lookup contains the search text,
		/// ignoring case unless <paramref name="caseSensitive"/> is set. The lookups are checked now, so a bad one fails at startup.
		/// </summary>
		/// <remarks>See <see cref="BaseSearchConfiguration.Configure{T}(IEnumerable{string}, bool)"/> for how case is ignored.</remarks>
		/// <typeparam name="T">The type to search.</typeparam>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>, such as <c>Name</c> or <c>Address.City</c>.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text as written.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		public QueryShaperConfigurationBuilder ConfigureSearch<T>(IEnumerable<string> searchLookups, bool caseSensitive = false)
		{
			SearchConfiguration.Configure<T>(searchLookups, caseSensitive);
			return this;
		}

		/// <summary>
		/// Configures the search for <typeparamref name="T"/>, as <see cref="ConfigureSearch{T}(IEnumerable{string}, bool)"/>
		/// does, optionally ignoring accents, so <c>jose</c> finds <c>José</c>.
		/// </summary>
		/// <remarks>
		/// On EF Core, register the EF add-on's <c>UseAccentInsensitiveSearch()</c>, which translates it on PostgreSQL and SQL
		/// Server. See <see cref="BaseSearchConfiguration.Configure{T}(IEnumerable{string}, bool, bool)"/>.
		/// </remarks>
		/// <typeparam name="T">The type to search.</typeparam>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text's case as written.</param>
		/// <param name="ignoreAccents"><see langword="true"/> to match letters whatever their accents.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		/// <example><code>b.ConfigureSearch&lt;Customer&gt;(["Name", "City"], caseSensitive: false, ignoreAccents: true);</code></example>
		public QueryShaperConfigurationBuilder ConfigureSearch<T>(IEnumerable<string> searchLookups, bool caseSensitive, bool ignoreAccents)
		{
			SearchConfiguration.Configure<T>(searchLookups, caseSensitive, ignoreAccents);
			return this;
		}

		/// <summary>
		/// Configures the order <see cref="IQueryShaper"/> gives <typeparamref name="T"/>: used on its own when a request has
		/// no order, and added after a request's order as a tie-breaker, so pages are stable. The fields are checked now,
		/// so a bad one fails at startup. It replaces any default order configured for <typeparamref name="T"/>.
		/// </summary>
		/// <remarks>
		/// End it with a unique key, such as <c>Id</c>, so no two rows tie. It's server configuration: the
		/// <see cref="QueryShaperOptions.MemberFilter"/> and <see cref="QueryShaperOptions.MaxOrders"/> don't apply to it. An
		/// entry the request already orders by isn't repeated.
		/// </remarks>
		/// <typeparam name="T">The type to order.</typeparam>
		/// <param name="order">The orders, the first as the primary sort.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The order is empty, contains <see langword="null"/>, or a field isn't a valid selector for <typeparamref name="T"/>.</exception>
		/// <example><code>b.ConfigureDefaultOrder&lt;Product&gt;([new("CreatedAt", OrderDirection.Descending), new("Id")]);</code></example>
		public QueryShaperConfigurationBuilder ConfigureDefaultOrder<T>(IEnumerable<OrderParameters> order)
		{
			DefaultOrders.Configure<T>(order);
			return this;
		}

		/// <summary>
		/// Registers a named source: a table a table request may name in <c>source</c>, built per request from the context
		/// the endpoint binds with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>, with the row restrictions
		/// the server applies, such as the tenant or soft delete.
		/// </summary>
		/// <remarks>
		/// A request never names anything else, and an unknown name is a 400 that lists nothing. The source's type gets its
		/// search, default order and member filter as when an endpoint passes it. List the catalog for a UI with
		/// <see cref="IQueryShaper.DescribeSources(int)"/>. See "Named sources" in <c>docs/query-shaper.md</c>.
		/// </remarks>
		/// <typeparam name="TContext">The type the shaper is bound to, such as the app's <c>DbContext</c>.</typeparam>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="name">The name a request uses, unique ignoring case.</param>
		/// <param name="factory">Builds the source from the bound context, once per request that names it.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A source with the same name, ignoring case, is already registered.</exception>
		/// <example><code>b.AddSource("Leads", (AppDb db) => db.Leads.Where(l => l.TenantId == db.TenantId));</code></example>
		public QueryShaperConfigurationBuilder AddSource<TContext, T>(string name, Func<TContext, IQueryable<T>> factory)
		{
			Sources.Add(name, factory);
			return this;
		}

		/// <summary>
		/// Registers an in-memory function from its table of overloads: one that runs after the rows are read, on each row's
		/// own values, such as formatting a date in a way the database can't. Only a table request's columns accept it.
		/// </summary>
		/// <remarks>
		/// Each overload's <see cref="FunctionSignature.Bind"/> builds the function's expression as for any function; it's
		/// compiled and run in memory, with its arguments and piped value read from the database. Arguments that are
		/// literals are passed as written. A function across rows isn't possible: <c>Previous</c> and <c>Next</c> are
		/// QueryShaper's own. Registering the same table again does nothing. See "In-memory functions" in
		/// <c>docs/query-shaper.md</c>.
		/// </remarks>
		/// <param name="name">The function's name, an identifier that isn't a function's in PropertySelectors' main registry.</param>
		/// <param name="signatures">The function's overloads.</param>
		/// <param name="options">How the function behaves. Defaults when <see langword="null"/>.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name isn't an identifier, or there are no signatures.</exception>
		/// <exception cref="InvalidOperationException">The name is taken: by a function in the main registry, by <c>Previous</c> or <c>Next</c>, or by another in-memory function.</exception>
		public QueryShaperConfigurationBuilder AddInMemoryFunction(string name, IReadOnlyList<FunctionSignature> signatures, FunctionOptions? options = null)
		{
			InMemoryFunctions.Register(name, signatures, options);
			return this;
		}

		/// <summary>
		/// Registers the in-memory functions written as selector types in an assembly: every type marked with
		/// <see cref="SelectorTokenAttribute"/> that implements <see cref="IInMemoryFunctionSelector"/>, as
		/// <see cref="AddInMemoryFunction"/> does with the type's table and attribute.
		/// </summary>
		/// <remarks>It scans the assembly with reflection, so it isn't compatible with trimming or native AOT.</remarks>
		/// <param name="assembly">The assembly to scan.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">A marked type declares no signatures.</exception>
		/// <exception cref="InvalidOperationException">A name is taken.</exception>
		public QueryShaperConfigurationBuilder AddInMemoryFunctions(Assembly assembly)
		{
			InMemoryFunctions.RegisterAssembly(assembly);
			return this;
		}
	}
}
