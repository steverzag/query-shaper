using System.Linq.Expressions;

namespace Steverzag.QueryShaper.Configuration
{
	/// <summary>
	/// Registers the sources of one store and the relations between them, in <see cref="QueryShaperConfigurationBuilder.Store{TContext, TDb}(Func{TContext, TDb}, QueryPreset, Action{StoreBuilder{TDb}})"/>.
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
		/// Registers a named source as <see cref="AddSource{T}(string, Func{TDb, IQueryable{T}})"/> does, and gives a handle to
		/// it, for the relations that read it.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="name">The name a request uses, unique ignoring case among the sources of every store.</param>
		/// <param name="factory">Builds the source, once per request that names it.</param>
		/// <param name="source">The source, to pass to <c>AddRelationMany</c> or <c>AddRelationOne</c> in this store.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">The name is blank, or starts or ends with white space.</exception>
		/// <exception cref="InvalidOperationException">A source with the same name, ignoring case, is already registered.</exception>
		public StoreBuilder<TDb> AddSource<T>(string name, Func<TDb, IQueryable<T>> factory, out SourceHandle<TDb, T> source)
		{
			source = new SourceHandle<TDb, T>(_sources.Add(_store, name, factory));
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

		/// <summary>
		/// Declares a one-to-many relation: each <typeparamref name="TFrom"/> row of this store's sources gets a member,
		/// written like a navigation, that holds the rows of the source <paramref name="to"/> whose key matches its own, such
		/// as a contact's web visits.
		/// </summary>
		/// <remarks>
		/// Only a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/> offers relations: to a request
		/// that names a source, and to an endpoint's own query when the bound context is the store's database, or after
		/// <see cref="IQueryShaper.InStore{TDb}"/>. The related rows
		/// keep their source's row restrictions. A selector uses one as a collection: <c>Visits|Count()</c>,
		/// <c>Visits|Max(CreatedAt)</c>; a row with no match has an empty collection. The relation applies to types derived
		/// from <typeparamref name="TFrom"/>, and the selector policy hides it as any member, by name. Keys may differ only in
		/// nullability (<c>int</c> and <c>int?</c>); a <see langword="null"/> key matches nothing. How many relations one
		/// selector may nest is capped by <see cref="QueryShaperOptions.MaxRelationDepth"/>. See "Relations" in
		/// <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </remarks>
		/// <typeparam name="TFrom">The row type that gets the relation.</typeparam>
		/// <typeparam name="TTo">The related row type.</typeparam>
		/// <typeparam name="TFromKey">The key's type on <typeparamref name="TFrom"/>.</typeparam>
		/// <typeparam name="TToKey">The key's type on <typeparamref name="TTo"/>.</typeparam>
		/// <param name="name">The member's name, an identifier that isn't a property of <typeparamref name="TFrom"/>.</param>
		/// <param name="to">The source the related rows come from, from <see cref="AddSource{T}(string, Func{TDb, IQueryable{T}}, out SourceHandle{TDb, T})"/>.</param>
		/// <param name="fromKey">The key on the row, such as <c>(Contact c) => c.Id</c>.</param>
		/// <param name="toKey">The matching key on the related row, such as <c>v => v.ContactId</c>.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">
		/// The name isn't an identifier or is a property of <typeparamref name="TFrom"/> (ignoring case), the keys' types
		/// differ other than by nullability, or the source is another store's.
		/// </exception>
		/// <exception cref="InvalidOperationException"><typeparamref name="TFrom"/> already has a relation with that name in this store, ignoring case.</exception>
		/// <example>
		/// <code>
		/// s.AddSource("WebVisits", db => db.WebVisits, out var visits)
		///  .AddRelationMany("Visits", visits, (Contact c) => c.Id, v => v.ContactId);
		/// </code>
		/// </example>
		public StoreBuilder<TDb> AddRelationMany<TFrom, TTo, TFromKey, TToKey>(string name, SourceHandle<TDb, TTo> to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
			=> Relate(RelationKind.Many, name, to, fromKey, toKey);

		/// <summary>
		/// Declares a one-to-many relation as <see cref="AddRelationMany{TFrom, TTo, TFromKey, TToKey}(string, SourceHandle{TDb, TTo}, Expression{Func{TFrom, TFromKey}}, Expression{Func{TTo, TToKey}})"/>
		/// does, to rows that aren't a named source: a request reaches them only through the relation.
		/// </summary>
		/// <typeparam name="TFrom">The row type that gets the relation.</typeparam>
		/// <typeparam name="TTo">The related row type.</typeparam>
		/// <typeparam name="TFromKey">The key's type on <typeparamref name="TFrom"/>.</typeparam>
		/// <typeparam name="TToKey">The key's type on <typeparamref name="TTo"/>.</typeparam>
		/// <param name="name">The member's name, an identifier that isn't a property of <typeparamref name="TFrom"/>.</param>
		/// <param name="to">Builds the related rows from the store's database, with the row restrictions they need.</param>
		/// <param name="fromKey">The key on the row, such as <c>(Contact c) => c.Id</c>.</param>
		/// <param name="toKey">The matching key on the related row, such as <c>v => v.ContactId</c>.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">
		/// The name isn't an identifier or is a property of <typeparamref name="TFrom"/> (ignoring case), or the keys' types
		/// differ other than by nullability.
		/// </exception>
		/// <exception cref="InvalidOperationException"><typeparamref name="TFrom"/> already has a relation with that name in this store, ignoring case.</exception>
		/// <example><code>s.AddRelationMany("Notes", db => db.Notes.Where(n => !n.Deleted), (Contact c) => c.Id, n => n.ContactId);</code></example>
		public StoreBuilder<TDb> AddRelationMany<TFrom, TTo, TFromKey, TToKey>(string name, Func<TDb, IQueryable<TTo>> to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
			=> Relate(RelationKind.Many, name, to, fromKey, toKey);

		/// <summary>
		/// Declares a one-to-one relation: each <typeparamref name="TFrom"/> row of this store's sources gets a member,
		/// written like a navigation, that holds the first row of the source <paramref name="to"/> whose key matches its own,
		/// or <see langword="null"/>, such as a web visit's contact.
		/// </summary>
		/// <remarks>
		/// As <see cref="AddRelationMany{TFrom, TTo, TFromKey, TToKey}(string, SourceHandle{TDb, TTo}, Expression{Func{TFrom, TFromKey}}, Expression{Func{TTo, TToKey}})"/>,
		/// but a selector reads the related row's members: <c>Contact.Email</c> is <see langword="null"/> when there's no
		/// match. Key the related side on a unique value, such as its primary key.
		/// </remarks>
		/// <typeparam name="TFrom">The row type that gets the relation.</typeparam>
		/// <typeparam name="TTo">The related row type.</typeparam>
		/// <typeparam name="TFromKey">The key's type on <typeparamref name="TFrom"/>.</typeparam>
		/// <typeparam name="TToKey">The key's type on <typeparamref name="TTo"/>.</typeparam>
		/// <param name="name">The member's name, an identifier that isn't a property of <typeparamref name="TFrom"/>.</param>
		/// <param name="to">The source the related rows come from, from <see cref="AddSource{T}(string, Func{TDb, IQueryable{T}}, out SourceHandle{TDb, T})"/>.</param>
		/// <param name="fromKey">The key on the row, such as <c>(WebVisit v) => v.ContactId</c>.</param>
		/// <param name="toKey">The matching key on the related row, such as <c>c => c.Id</c>.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">
		/// The name isn't an identifier or is a property of <typeparamref name="TFrom"/> (ignoring case), the keys' types
		/// differ other than by nullability, or the source is another store's.
		/// </exception>
		/// <exception cref="InvalidOperationException"><typeparamref name="TFrom"/> already has a relation with that name in this store, ignoring case.</exception>
		/// <example><code>s.AddRelationOne("Contact", contacts, (WebVisit v) => v.ContactId, c => c.Id);</code></example>
		public StoreBuilder<TDb> AddRelationOne<TFrom, TTo, TFromKey, TToKey>(string name, SourceHandle<TDb, TTo> to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
			=> Relate(RelationKind.One, name, to, fromKey, toKey);

		/// <summary>
		/// Declares a one-to-one relation as <see cref="AddRelationOne{TFrom, TTo, TFromKey, TToKey}(string, SourceHandle{TDb, TTo}, Expression{Func{TFrom, TFromKey}}, Expression{Func{TTo, TToKey}})"/>
		/// does, to rows that aren't a named source: a request reaches them only through the relation.
		/// </summary>
		/// <typeparam name="TFrom">The row type that gets the relation.</typeparam>
		/// <typeparam name="TTo">The related row type.</typeparam>
		/// <typeparam name="TFromKey">The key's type on <typeparamref name="TFrom"/>.</typeparam>
		/// <typeparam name="TToKey">The key's type on <typeparamref name="TTo"/>.</typeparam>
		/// <param name="name">The member's name, an identifier that isn't a property of <typeparamref name="TFrom"/>.</param>
		/// <param name="to">Builds the related rows from the store's database, with the row restrictions they need.</param>
		/// <param name="fromKey">The key on the row, such as <c>(WebVisit v) => v.ContactId</c>.</param>
		/// <param name="toKey">The matching key on the related row, such as <c>c => c.Id</c>.</param>
		/// <returns>This builder, to chain more calls.</returns>
		/// <exception cref="ArgumentException">
		/// The name isn't an identifier or is a property of <typeparamref name="TFrom"/> (ignoring case), or the keys' types
		/// differ other than by nullability.
		/// </exception>
		/// <exception cref="InvalidOperationException"><typeparamref name="TFrom"/> already has a relation with that name in this store, ignoring case.</exception>
		/// <example><code>s.AddRelationOne("Contact", db => db.Contacts, (WebVisit v) => v.ContactId, c => c.Id);</code></example>
		public StoreBuilder<TDb> AddRelationOne<TFrom, TTo, TFromKey, TToKey>(string name, Func<TDb, IQueryable<TTo>> to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
			=> Relate(RelationKind.One, name, to, fromKey, toKey);

		private StoreBuilder<TDb> Relate<TFrom, TTo, TFromKey, TToKey>(RelationKind kind, string name, SourceHandle<TDb, TTo> to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
		{
			ArgumentNullException.ThrowIfNull(to);
			_store.AddRelation(kind, name, to.Source, to.Source.Query, fromKey, toKey);
			return this;
		}

		private StoreBuilder<TDb> Relate<TFrom, TTo, TFromKey, TToKey>(RelationKind kind, string name, Func<TDb, IQueryable<TTo>> to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
		{
			ArgumentNullException.ThrowIfNull(to);
			var store = _store;
			store.AddRelation(kind, name, source: null, context => to((TDb)store.DatabaseOf(context)), fromKey, toKey);
			return this;
		}
	}
}
