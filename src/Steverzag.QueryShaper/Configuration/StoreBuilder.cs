namespace Steverzag.QueryShaper.Configuration
{
	/// <summary>Registers the sources of one store, in <see cref="QueryShaperConfigurationBuilder.Store"/>.</summary>
	public sealed class StoreBuilder
	{
		private readonly SourceCatalog _sources;
		private readonly Store _store;

		internal StoreBuilder(SourceCatalog sources, Store store)
		{
			_sources = sources;
			_store = store;
		}

		/// <summary>
		/// Registers a named source in this store, as <see cref="QueryShaperConfigurationBuilder.AddSource{TContext, T}(string, Func{TContext, IQueryable{T}})"/>
		/// does. A request that names it is checked against the store's preset.
		/// </summary>
		/// <typeparam name="TContext">The type the shaper is bound to, such as the app's <c>DbContext</c>.</typeparam>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="name">The name a request uses, unique ignoring case among all sources.</param>
		/// <param name="factory">Builds the source from the bound context, once per request that names it.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A source with the same name, ignoring case, is already registered.</exception>
		public StoreBuilder AddSource<TContext, T>(string name, Func<TContext, IQueryable<T>> factory)
		{
			_sources.Add(name, factory, _store);
			return this;
		}

		/// <summary>
		/// Registers a named source in this store with a factory that can await, as
		/// <see cref="QueryShaperConfigurationBuilder.AddSource{TContext, T}(string, Func{TContext, CancellationToken, ValueTask{IQueryable{T}}})"/> does.
		/// </summary>
		/// <typeparam name="TContext">The type the shaper is bound to, such as the app's <c>DbContext</c>.</typeparam>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="name">The name a request uses, unique ignoring case among all sources.</param>
		/// <param name="factory">Builds the source from the bound context, once per read that names it.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A source with the same name, ignoring case, is already registered.</exception>
		public StoreBuilder AddSource<TContext, T>(string name, Func<TContext, CancellationToken, ValueTask<IQueryable<T>>> factory)
		{
			_sources.Add(name, factory, _store);
			return this;
		}
	}
}
