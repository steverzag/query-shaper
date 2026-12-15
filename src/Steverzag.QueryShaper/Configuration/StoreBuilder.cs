namespace Steverzag.QueryShaper.Configuration
{
	/// <summary>
	/// Registers the sources of one store, in <see cref="QueryShaperConfigurationBuilder.Store{TContext, TDb}(Func{TContext, TDb}, QueryPreset, Action{StoreBuilder{TDb}})"/>.
	/// </summary>
	/// <typeparam name="TDb">What the store's sources are read from, such as a <c>DbContext</c>.</typeparam>
	public sealed class StoreBuilder<TDb>
		where TDb : class
	{
		private readonly SourceCatalog _sources;
		private readonly Store _store;

		internal StoreBuilder(SourceCatalog sources, Store store)
		{
			_sources = sources;
			_store = store;
		}

		/// <summary>
		/// Registers a named source: a table a table request may name in <c>source</c>, built per request from the store's
		/// <typeparamref name="TDb"/>, with the row restrictions the server applies, such as the tenant or soft delete.
		/// </summary>
		/// <remarks>
		/// A request never names anything else, and an unknown name is a 400 that lists nothing. A request that names the
		/// source is checked against the store's preset, and the source's type gets its search, default order and selector
		/// policy as when an endpoint passes it. List the catalog for a UI with
		/// <see cref="IQueryShaper.DescribeSources(int)"/>. See "Named sources" in <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="name">The name a request uses, unique ignoring case among the sources of every store.</param>
		/// <param name="factory">Builds the source, once per request that names it.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A source with the same name, ignoring case, is already registered.</exception>
		/// <example><code>s.AddSource("Leads", db => db.Leads.Where(l => l.TenantId == db.TenantId));</code></example>
		public StoreBuilder<TDb> AddSource<T>(string name, Func<TDb, IQueryable<T>> factory)
		{
			_sources.Add(_store, name, factory);
			return this;
		}

		/// <summary>
		/// Registers a named source as <see cref="AddSource{T}(string, Func{TDb, IQueryable{T}})"/> does, with a factory that
		/// can await before it builds the query, such as to read the ids that scope it.
		/// </summary>
		/// <remarks>
		/// The factory runs once per read, before the request is planned, so it's read only through the async entry points
		/// (<c>TableAsync</c>, <see cref="IQueryShaper.QueryTableAsync"/>, <c>CursorTableAsync</c>,
		/// <see cref="IQueryShaper.QueryCursorTableAsync"/>, <c>ValidateAsync</c>), as every read of what a request names is.
		/// A request may name it as its source, a union branch's or a blend side's. A relation can't target it: a
		/// relation reads its target inside the query. Describing and completing need only its type, so they work as for
		/// any source; with a data source, use <see cref="IQueryShaper.DescribeSourceAsync"/> and <see cref="IQueryShaper.CompleteAsync"/>.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="name">The name a request uses, unique ignoring case among the sources of every store.</param>
		/// <param name="factory">Builds the source, once per read that names it.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A source with the same name, ignoring case, is already registered.</exception>
		/// <example>
		/// <code>
		/// s.AddSource("TeamLeads", async (db, ct) =>
		/// {
		///     var team = await db.Reps.Where(r => r.ManagerId == db.UserId).Select(r => r.Id).ToListAsync(ct);
		///     return db.Leads.Where(l => team.Contains(l.RepId));
		/// });
		/// </code>
		/// </example>
		public StoreBuilder<TDb> AddSource<T>(string name, Func<TDb, CancellationToken, ValueTask<IQueryable<T>>> factory)
		{
			_sources.Add(_store, name, factory);
			return this;
		}
	}
}
