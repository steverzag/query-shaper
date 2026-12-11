using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Registration;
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
		/// The shaper folds accents as its preset's <see cref="QueryPreset.FoldAccents"/> says, and fails to start with a preset
		/// that can't. See <see cref="BaseSearchConfiguration.Configure{T}(IEnumerable{string}, bool, bool)"/>.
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
		/// <see cref="QueryShaperOptions.SelectorPolicy"/> and <see cref="QueryShaperOptions.MaxOrders"/> don't apply to it. An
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
		/// search, default order and selector policy as when an endpoint passes it. List the catalog for a UI with
		/// <see cref="IQueryShaper.DescribeSources(int)"/>. See "Named sources" in <c>docs/query-shaper/guides/report-builder.md</c>.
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
		/// Registers a named source as <see cref="AddSource{TContext, T}(string, Func{TContext, IQueryable{T}})"/> does, with a
		/// factory that can await before it builds the query, such as to read the ids that scope it from another database.
		/// </summary>
		/// <remarks>
		/// The factory runs once per read, before the request is planned, so it's read only through the async entry points
		/// (<c>TableAsync</c>, <see cref="IQueryShaper.QueryTableAsync"/>, <c>CursorTableAsync</c>,
		/// <see cref="IQueryShaper.QueryCursorTableAsync"/>, <c>ValidateAsync</c>), as every read of what a request names is.
		/// A request may name it as its source, a union branch's or a blend side's. A relation can't target it: a
		/// relation reads its target inside the query. Describing and completing need only its type, so they work as for
		/// any source; with a data source, use <see cref="IQueryShaper.DescribeSourceAsync"/> and <see cref="IQueryShaper.CompleteAsync"/>.
		/// </remarks>
		/// <typeparam name="TContext">The type the shaper is bound to, such as the app's <c>DbContext</c>.</typeparam>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="name">The name a request uses, unique ignoring case.</param>
		/// <param name="factory">Builds the source from the bound context, once per read that names it.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A source with the same name, ignoring case, is already registered.</exception>
		/// <example>
		/// <code>
		/// b.AddSource("WebEvents", async (ReportContext ctx, CancellationToken ct) =>
		/// {
		///     var ids = await ctx.Sales.Customers.Where(c => c.Region == ctx.Region).Select(c => c.Id).ToListAsync(ct);
		///     return ctx.Events.WebEvents.Where(e => ids.Contains(e.CustomerId));
		/// });
		/// </code>
		/// </example>
		public QueryShaperConfigurationBuilder AddSource<TContext, T>(string name, Func<TContext, CancellationToken, ValueTask<IQueryable<T>>> factory)
		{
			Sources.Add(name, factory);
			return this;
		}

		/// <summary>
		/// Registers a store: the sources one query engine reads together, such as one database, under the preset that says
		/// what it can run.
		/// </summary>
		/// <remarks>
		/// A request on a store's source is checked against the store's preset instead of
		/// <see cref="QueryShaperOptions.QueryPreset"/>, with the app's <see cref="QueryShaperOptions.SelectorPolicy"/> on top.
		/// A union reads the sources of one store, and a relation read from a store's source must target a source of the
		/// same store; read sources of different stores side by side in a blend. Sources registered outside a store use
		/// <see cref="QueryShaperOptions.QueryPreset"/>, so an app on one database needs no store.
		/// </remarks>
		/// <param name="name">The store's name, unique ignoring case, shown in source descriptions.</param>
		/// <param name="preset">What the store's engine can run, such as <c>SqlServerPresets.Default</c>; <see langword="null"/>
		/// for none, such as for an in-memory list.</param>
		/// <param name="configure">Registers the store's sources.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A store with the same name, ignoring case, is already registered.</exception>
		/// <example>
		/// <code>
		/// b.Store("Sales", SqlServerPresets.Default.MappedOnly&lt;SalesDb&gt;(), s => s
		///         .AddSource("Leads", (ReportContext c) => c.Sales.Leads))
		///  .Store("Events", PostgreSqlPresets.Default, s => s
		///         .AddSource("WebEvents", (ReportContext c) => c.Events.WebEvents));
		/// </code>
		/// </example>
		public QueryShaperConfigurationBuilder Store(string name, QueryPreset? preset, Action<StoreBuilder> configure)
		{
			ArgumentNullException.ThrowIfNull(configure);
			configure(new StoreBuilder(Sources, Sources.AddStore(name, preset)));
			return this;
		}

		/// <summary>
		/// Registers the resolver of row sets: rows the app hands over as text, such as a sheet a user uploaded, that a table
		/// request reads with <c>"dataSource": { "rowSet": "&lt;key&gt;" }</c>.
		/// </summary>
		/// <remarks>
		/// The key comes from the client as it is; the app gives it its meaning (<c>upload:spends-2026</c>) and decides
		/// whether the caller may read it. Return <see langword="null"/> when the row set doesn't exist or isn't allowed:
		/// either is a 400 at <c>dataSource.rowSet</c> with the same message. Row sets are read only through the async entry
		/// points (<c>TableAsync</c>, <see cref="IQueryShaper.QueryTableAsync"/>, <see cref="IQueryShaper.CompleteAsync"/>,
		/// <see cref="IQueryShaper.DescribeSourceAsync"/>); the sync ones throw for one. See "Row sets" in
		/// <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </remarks>
		/// <typeparam name="TContext">The type the shaper is bound to with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>.</typeparam>
		/// <param name="resolver">Finds the row set for a key, from the bound context.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="resolver"/> is <see langword="null"/>.</exception>
		/// <exception cref="InvalidOperationException">A resolver is already registered.</exception>
		/// <example>
		/// <code>
		/// b.AddRowSets(async (ReportContext ctx, string key, CancellationToken ct) =>
		///     key.StartsWith("upload:") ? await ctx.Uploads.ReadAsync(ctx.UserId, key[7..], ct) : null);
		/// </code>
		/// </example>
		public QueryShaperConfigurationBuilder AddRowSets<TContext>(Func<TContext, string, CancellationToken, ValueTask<RowSet?>> resolver)
		{
			Sources.AddRowSets(resolver);
			return this;
		}

		/// <summary>
		/// Declares a one-to-many relation: each <typeparamref name="TFrom"/> row gets a member, written like a navigation, that
		/// holds the rows of the source <paramref name="to"/> whose key matches its own, such as a contact's web visits.
		/// </summary>
		/// <remarks>
		/// Only a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/> offers relations, and the
		/// related rows keep their source's row restrictions. A selector uses one as a collection: <c>Visits|Count()</c>,
		/// <c>Visits|Max(CreatedAt)</c>; a row with no match has an empty collection. The relation applies to types derived
		/// from <typeparamref name="TFrom"/>, and the selector policy hides it as any member, by name. Keys may differ only in
		/// nullability (<c>int</c> and <c>int?</c>); a <see langword="null"/> key matches nothing. How many relations one
		/// selector may nest is capped by <see cref="QueryShaperOptions.MaxRelationDepth"/>. See "Relations" in
		/// <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </remarks>
		/// <typeparam name="TFrom">The row type that gets the relation.</typeparam>
		/// <typeparam name="TTo">The related row type: the source's.</typeparam>
		/// <typeparam name="TFromKey">The key's type on <typeparamref name="TFrom"/>.</typeparam>
		/// <typeparam name="TToKey">The key's type on <typeparamref name="TTo"/>.</typeparam>
		/// <param name="name">The member's name, an identifier that isn't a property of <typeparamref name="TFrom"/>.</param>
		/// <param name="to">The registered source the related rows come from. It may be registered later.</param>
		/// <param name="fromKey">The key on the row, such as <c>(Contact c) => c.Id</c>.</param>
		/// <param name="toKey">The matching key on the related row, such as <c>(WebVisit v) => v.ContactId</c>.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">
		/// The name isn't an identifier or is a property of <typeparamref name="TFrom"/> (ignoring case), or the keys' types
		/// differ other than by nullability.
		/// </exception>
		/// <exception cref="InvalidOperationException">
		/// <typeparamref name="TFrom"/> already has a relation with that name, ignoring case. When the shaper is first
		/// resolved: the source isn't registered, or its rows aren't <typeparamref name="TTo"/>.
		/// </exception>
		/// <example><code>b.AddRelationMany("Visits", to: "WebVisits", (Contact c) => c.Id, (WebVisit v) => v.ContactId);</code></example>
		public QueryShaperConfigurationBuilder AddRelationMany<TFrom, TTo, TFromKey, TToKey>(string name, string to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
		{
			Sources.AddRelation(RelationKind.Many, name, to, fromKey, toKey);
			return this;
		}

		/// <summary>
		/// Declares a one-to-one relation: each <typeparamref name="TFrom"/> row gets a member, written like a navigation, that
		/// holds the first row of the source <paramref name="to"/> whose key matches its own, or <see langword="null"/>, such
		/// as a web visit's contact.
		/// </summary>
		/// <remarks>
		/// As <see cref="AddRelationMany"/>, but a selector reads the related row's members: <c>Contact.Email</c> is
		/// <see langword="null"/> when there's no match. Key the related side on a unique value, such as its primary key.
		/// </remarks>
		/// <typeparam name="TFrom">The row type that gets the relation.</typeparam>
		/// <typeparam name="TTo">The related row type: the source's.</typeparam>
		/// <typeparam name="TFromKey">The key's type on <typeparamref name="TFrom"/>.</typeparam>
		/// <typeparam name="TToKey">The key's type on <typeparamref name="TTo"/>.</typeparam>
		/// <param name="name">The member's name, an identifier that isn't a property of <typeparamref name="TFrom"/>.</param>
		/// <param name="to">The registered source the related row comes from. It may be registered later.</param>
		/// <param name="fromKey">The key on the row, such as <c>(WebVisit v) => v.ContactId</c>.</param>
		/// <param name="toKey">The matching key on the related row, such as <c>(Contact c) => c.Id</c>.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">
		/// The name isn't an identifier or is a property of <typeparamref name="TFrom"/> (ignoring case), or the keys' types
		/// differ other than by nullability.
		/// </exception>
		/// <exception cref="InvalidOperationException">
		/// <typeparamref name="TFrom"/> already has a relation with that name, ignoring case. When the shaper is first
		/// resolved: the source isn't registered, or its rows aren't <typeparamref name="TTo"/>.
		/// </exception>
		/// <example><code>b.AddRelationOne("Contact", to: "Contacts", (WebVisit v) => v.ContactId, (Contact c) => c.Id);</code></example>
		public QueryShaperConfigurationBuilder AddRelationOne<TFrom, TTo, TFromKey, TToKey>(string name, string to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
		{
			Sources.AddRelation(RelationKind.One, name, to, fromKey, toKey);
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
		/// <c>docs/query-shaper/guides/report-builder.md</c>.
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
