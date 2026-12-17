using Steverzag.PropertySelectors;


namespace Steverzag.QueryShaper
{
	/// <summary>
	/// Applies client requests to a query. It validates its input, applies the <see cref="QueryShaperOptions"/> and their
	/// guard rails, and reports every error in the request as a <see cref="QueryRequestException"/>.
	/// </summary>
	/// <remarks>
	/// Register it with <c>AddQueryShaper</c> and inject it. <c>Query</c> and <c>QueryTable</c> build a query that hasn't
	/// run; the extensions <c>Page</c>, <c>CursorPage</c> and <c>Table</c> (and the EF add-on's <c>…Async</c> forms) run
	/// it and return what an endpoint sends. For queries built in code from trusted input, the extension
	/// methods in <c>Steverzag.QueryShaper.Linq</c> do the same work without the checks; don't pass client input to them.
	/// </remarks>
	/// <example>
	/// <code>
	/// app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaper shaper) =>
	///     shaper.Page&lt;Product, ProductDto&gt;(db.Products, request));   // { items, pageIndex, pageSize, totalCount, … }
	/// </code>
	/// </example>
	public interface IQueryShaper
	{
		/// <summary>Applies the search configured for <typeparamref name="T"/>. A blank search leaves the query unchanged.</summary>
		/// <remarks>A search configured from lookups looks only in the lookups the selector policy allows.</remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="search">The text to search for.</param>
		/// <returns>The filtered query.</returns>
		/// <exception cref="QueryRequestException">The search is longer than <see cref="QueryShaperOptions.MaxSearchLength"/>, or the selector policy hides every lookup.</exception>
		/// <exception cref="InvalidOperationException">The search isn't blank and no search is configured for <typeparamref name="T"/>, which is a server error.</exception>
		IQueryable<T> Search<T>(IQueryable<T> source, string? search);

		/// <summary>Applies filters, combined left to right.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="filters">The filters.</param>
		/// <returns>The filtered query.</returns>
		/// <exception cref="QueryRequestException">A filter is invalid or over a cap. Its path is relative to <paramref name="filters"/>, such as <c>[1].filters[0].field</c>.</exception>
		IQueryable<T> Filter<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters);

		/// <summary>
		/// Applies orders, the first as the primary sort, then the default order configured for <typeparamref name="T"/>
		/// as a tie-breaker. With no orders, the default alone, unless <paramref name="source"/> is already ordered.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="order">The orders.</param>
		/// <returns>The ordered query, or <paramref name="source"/> if there's nothing to order by.</returns>
		/// <exception cref="QueryRequestException">An order is invalid, on an unsortable type, or over <see cref="QueryShaperOptions.MaxOrders"/>.</exception>
		IQueryable<T> Order<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order);

		/// <summary>Projects the query with the map registered from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="source">The query.</param>
		/// <returns>The projected query.</returns>
		IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source);

		/// <summary>
		/// Applies a request's search, then its filters, then its order, and returns the query without running it. The page
		/// isn't applied; use <c>Page</c> (or the EF add-on's <c>PageAsync</c>) to read one.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The query, searched, filtered and ordered.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. The path points at the part, such as <c>filters[1].filters[0].field</c>.</exception>
		IQueryable<T> Query<T>(IQueryable<T> source, QueryRequest request);

		/// <summary>Applies a request as <see cref="Query{T}"/> does, then the registered map. Selectors name the source type's properties.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The projected query.</returns>
		/// <exception cref="QueryRequestException">The request is invalid.</exception>
		IQueryable<TOut> Query<TIn, TOut>(IQueryable<TIn> source, QueryRequest request);

		/// <summary>
		/// Describes what a client may send for <typeparamref name="T"/>: the fields below <paramref name="from"/> that this
		/// shaper's selector policy allows, with the conditions, order and functions each accepts, and the request caps.
		/// </summary>
		/// <remarks>
		/// A shaper from <see cref="IQueryShaperFactory.Create"/> describes under its own policy, the one its requests are
		/// checked against. A field cut off by <paramref name="depth"/>, or whose type is already on the way down, has
		/// <see cref="FieldDescription.HasMore"/> set: call again with its selector as <paramref name="from"/>.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="from">
		/// The selector to start from, such as <c>Reviews</c> or <c>Reviews|First()</c>, or <see langword="null"/> for
		/// <typeparamref name="T"/> itself.
		/// </param>
		/// <param name="depth">How many levels of members to list below <paramref name="from"/>, up to <see cref="QueryShaperOptions.MaxDescribeDepth"/>; 0 for the field at <paramref name="from"/> alone, with an empty <see cref="QueryDescription.Fields"/>.</param>
		/// <returns>The description. Each call builds a new one.</returns>
		/// <exception cref="QueryRequestException"><paramref name="from"/> doesn't parse under the policy. The path is <c>from</c>.</exception>
		/// <exception cref="QueryRequestException"><paramref name="depth"/> is negative, past <see cref="QueryShaperOptions.MaxDescribeDepth"/>, or 0 with no <paramref name="from"/>. The path is <c>depth</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		/// <example>
		/// <code>
		/// var shaper = shapers.Create(VendorPolicy);
		/// var fields = shaper.DescribeFields&lt;Product&gt;().Fields;    // Name, Price, Category (with its fields), …
		/// var more = shaper.DescribeFields&lt;Product&gt;("Reviews");     // what a review offers, one call later
		/// </code>
		/// </example>
		QueryDescription DescribeFields<T>(string? from = null, int depth = 2) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(DescribeFields)}.");

		/// <summary>
		/// Describes the columns the map from <typeparamref name="TIn"/> to <typeparamref name="TOut"/> fills, and for each
		/// whether this shaper's selector policy accepts its selector, with the conditions and order it accepts then.
		/// </summary>
		/// <remarks>
		/// Every column the map fills is listed, since maps aren't member-filtered and the output carries it. A column whose
		/// selector reaches a hidden member has <see cref="ColumnDescription.Queryable"/> unset. To list a column's
		/// own fields or functions, call <see cref="DescribeFields{T}(string?, int)"/> with its selector as <c>from</c>.
		/// </remarks>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <returns>The description. Each call builds a new one.</returns>
		/// <exception cref="InvalidOperationException">No map is registered from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		/// <example>
		/// <code>
		/// var columns = shapers.Create(VendorPolicy).DescribeColumns&lt;Product, ProductRow&gt;().Columns;
		/// // ReviewCount: Selector "Reviews|Count()", Queryable, Sortable; CostPrice: not Queryable
		/// </code>
		/// </example>
		ColumnsDescription DescribeColumns<TIn, TOut>() =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(DescribeColumns)}.");

		/// <summary>
		/// What can be written next in a selector being typed, under this shaper's selector policy: the members, and after a
		/// <c>|</c> the functions, as <see cref="PropertySelectors.SelectorPolicy.Complete{T}(string)"/> lists them: what a UI
		/// offers to autocomplete.
		/// </summary>
		/// <remarks>
		/// A shaper from <see cref="IQueryShaperFactory.Create"/> answers under its own policy, the one its requests are
		/// checked against, so a selector built from the suggestions passes the same checks. An app doesn't recombine the
		/// filters itself.
		/// </remarks>
		/// <typeparam name="T">The type the selector starts from.</typeparam>
		/// <param name="prefix">The text typed so far, such as <c>Reviews|First()|</c>.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">The text before the part being typed doesn't parse under the policy. The path is <c>prefix</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		/// <example>
		/// <code>
		/// var next = shapers.Create(VendorPolicy).Complete&lt;Product&gt;("Category.");
		/// // the members of Category that a vendor's requests may use
		/// </code>
		/// </example>
		PropertySelectors.Metadata.SelectorContinuations Complete<T>(string prefix) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(Complete)}.");

		/// <summary>The non-generic form of <see cref="Complete{T}(string)"/>, for a root type known only at run time.</summary>
		/// <param name="root">The type the selector starts from.</param>
		/// <param name="prefix">The text typed so far.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">The text before the part being typed doesn't parse under the policy. The path is <c>prefix</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		PropertySelectors.Metadata.SelectorContinuations Complete(Type root, string prefix) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(Complete)}.");

		/// <summary>
		/// What can be written next in a table column being typed: as <see cref="Complete{T}(string)"/>, with the in-memory
		/// functions too (<c>Previous</c>, <c>Next</c> and the app's own), which only a table request's columns accept.
		/// </summary>
		/// <remarks>
		/// The prefix may already use an in-memory function, as in <c>Sum(Amount)|Previous()|</c>, and the functions listed
		/// are every one valid there. A suggestion runs in memory when its <c>Set</c> is QueryShaper's in-memory set:
		/// <c>match.Set == SelectorRegistry.Set&lt;IInMemoryFunctionSelector&gt;()</c>. Use <see cref="Complete{T}(string)"/>
		/// for filters, orders and <c>having</c>, which don't accept them.
		/// </remarks>
		/// <typeparam name="T">The type the selector starts from: the row, or <c>IGrouping&lt;GroupByKeys, T&gt;</c> for a grouped table's columns.</typeparam>
		/// <param name="prefix">The text typed so far.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">The text before the part being typed doesn't parse under the policy. The path is <c>prefix</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		PropertySelectors.Metadata.SelectorContinuations CompleteWithInMemory<T>(string prefix) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(CompleteWithInMemory)}.");

		/// <summary>The non-generic form of <see cref="CompleteWithInMemory{T}(string)"/>, for a root type known only at run time.</summary>
		/// <param name="root">The type the selector starts from.</param>
		/// <param name="prefix">The text typed so far.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">The text before the part being typed doesn't parse under the policy. The path is <c>prefix</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		PropertySelectors.Metadata.SelectorContinuations CompleteWithInMemory(Type root, string prefix) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(CompleteWithInMemory)}.");

		/// <summary>
		/// What can be written next in a table request's selector being typed, for the rows of a data source: as
		/// <see cref="Complete(Type, string)"/> on the source's type, with each join's alias offered as a member of the joined
		/// side's type, and the side's fields after it (<c>v.</c>). For a row set, its columns are read from the app's resolver.
		/// </summary>
		/// <remarks>
		/// Only <see cref="TableDataSource.Source"/> and <see cref="TableDataSource.Join"/>, a <see cref="TableDataSource.Union"/>,
		/// a <see cref="TableDataSource.RowSet"/> or a <see cref="TableDataSource.Blend"/> are read. Every type, member and
		/// prefix is in the client's terms: the source's fields unprefixed, a side's after its alias. A grouped table's
		/// columns and <c>having</c> are read on a group of rows, so complete them with <paramref name="grouped"/>: the text
		/// then starts on the group, where the functions that give a value of the group are offered (<c>Count()</c>, <c>Sum(</c>),
		/// and an aggregate's arguments on its rows (<c>Average(v.</c> offers the side's fields).
		/// A union is completed as its columns (the branches' <c>columns</c>, with their settled types) and what follows them.
		/// A row set's columns are its own names, all text, and every row function (the Parse family, the app's in-memory
		/// functions) is offered, since everything on a row set runs in memory. A source with an asynchronous factory is
		/// awaited first. A data source with joins, a union, a row set or a blend needs a shaper bound with
		/// <see cref="WithContext{TContext}(TContext)"/>.
		/// </remarks>
		/// <param name="dataSource">The data source, as the request sends it.</param>
		/// <param name="prefix">The text typed so far, such as <c>v.</c> or <c>Coalesce(v.</c>.</param>
		/// <param name="grouped">
		/// Whether the text is a grouped table's column or <c>having</c> field, read on a group of rows; <see langword="false"/>
		/// (the default) for one read on a row: a column without <c>groupBy</c>, a filter, an order or a <c>groupBy</c> key.
		/// </param>
		/// <param name="let">
		/// The request's variables (<see cref="TableRequest.Let"/>), so the text may use them as <c>:name</c>; <see langword="null"/>
		/// (the default) for none. A variable that isn't valid is ignored unless the text uses it: then it's a
		/// <see cref="QueryRequestException"/> at <c>let.name</c>. They are listed in
		/// <see cref="PropertySelectors.Metadata.SelectorContinuations.Names"/> with their types, wherever they can be written; a filter
		/// can't use one computed over the filtered rows, which only running or validating the request checks.
		/// </param>
		/// <param name="cancellationToken">Passed to the source's factory and the row set resolver.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">
		/// The data source is invalid, as a table request with it would be (paths such as <c>dataSource.join[0].relation</c>),
		/// the resolver doesn't return the row set (path <c>dataSource.rowSet</c>), or the text before the part being typed
		/// doesn't parse (path <c>prefix</c>).
		/// </exception>
		/// <exception cref="InvalidOperationException">The shaper isn't bound with <see cref="WithContext{TContext}(TContext)"/> and the data source joins or is a row set or a blend, or the row set breaks the rules of <see cref="RowSet"/>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support named sources.</exception>
		/// <example>
		/// <code>
		/// var dataSource = new TableDataSource { Source = "Contacts", Join = [new() { Relation = "Visits", As = "v" }] };
		/// var next = await shaper.WithContext(db).CompleteAsync(dataSource, "v.", cancellationToken: ct);                    // the members of WebVisit
		/// var column = await shaper.WithContext(db).CompleteAsync(dataSource, "Average(v.", grouped: true, cancellationToken: ct);  // the same, in a grouped column
		/// </code>
		/// </example>
		ValueTask<PropertySelectors.Metadata.SelectorContinuations> CompleteAsync(TableDataSource dataSource, string prefix, bool grouped = false, IReadOnlyDictionary<string, QueryVariable>? let = null, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(CompleteAsync)}.");

		/// <summary>
		/// What can be written next in a table column being typed, for the rows of a data source: as
		/// <see cref="CompleteAsync(TableDataSource, string, bool, IReadOnlyDictionary{string, QueryVariable}?, CancellationToken)"/>, with the in-memory functions too, as
		/// <see cref="CompleteWithInMemory(Type, string)"/> lists them.
		/// </summary>
		/// <param name="dataSource">The data source, as the request sends it.</param>
		/// <param name="prefix">The text typed so far.</param>
		/// <param name="grouped">Whether the column is a grouped table's, read on a group of rows; <see langword="false"/> by default.</param>
		/// <param name="let">
		/// The request's variables (<see cref="TableRequest.Let"/>), so the text may use them as <c>:name</c>; <see langword="null"/>
		/// (the default) for none. A variable that isn't valid is ignored unless the text uses it: then it's a
		/// <see cref="QueryRequestException"/> at <c>let.name</c>.
		/// </param>
		/// <param name="cancellationToken">Passed to the source's factory and the row set resolver.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">As for <see cref="CompleteAsync(TableDataSource, string, bool, IReadOnlyDictionary{string, QueryVariable}?, CancellationToken)"/>.</exception>
		/// <exception cref="InvalidOperationException">As for <see cref="CompleteAsync(TableDataSource, string, bool, IReadOnlyDictionary{string, QueryVariable}?, CancellationToken)"/>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support named sources.</exception>
		ValueTask<PropertySelectors.Metadata.SelectorContinuations> CompleteWithInMemoryAsync(TableDataSource dataSource, string prefix, bool grouped = false, IReadOnlyDictionary<string, QueryVariable>? let = null, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(CompleteWithInMemoryAsync)}.");

		/// <summary>
		/// Applies a table request, for reports built in a UI: the variables, its search and filters on the rows, then
		/// either one table row per source row (no <c>groupBy</c>) or one per group, with its filters on the groups, and its
		/// order. The page isn't applied; use <c>Table</c> or, on EF Core, <c>TableAsync</c> for that.
		/// </summary>
		/// <remarks>
		/// Every selector is checked against the selector policy, and the columns are capped by
		/// <see cref="QueryShaperOptions.MaxColumns"/>. Without <c>groupBy</c>, a column is one value per row, and the
		/// order is tie-broken by the default order, then <paramref name="fallbackOrder"/>, so pages are stable. With it, a
		/// key is one value per row, a column one value per group, and the keys break ties. The order, the filters on the
		/// groups and the page run in the database.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <param name="fallbackOrder">
		/// The tie-breaker for a table without <c>groupBy</c> when no default order is configured for <typeparamref name="T"/>,
		/// such as the primary key. Ignored with <c>groupBy</c>.
		/// </param>
		/// <returns>The columns and the ordered rows.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. The path points at the part, such as <c>let.total</c>, <c>columns[1]</c>, <c>groupBy[0]</c>, <c>having[0].field</c> or <c>order[0].column</c>.</exception>
		/// <exception cref="InvalidOperationException">A table without <c>groupBy</c> has nothing to order its rows by, which is a server error.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't apply table requests.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/reports/custom", async (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     await shaper.TableAsync(db.OrderLines, request, ct));   // { columns, rows, pageIndex, … }
		/// </code>
		/// </example>
		TableQuery QueryTable<T>(IQueryable<T> source, TableRequest request, IReadOnlyList<OrderParameters>? fallbackOrder = null) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(QueryTable)}.");

		/// <summary>
		/// Applies a table request whose rows come from its <see cref="TableRequest.DataSource"/>, as
		/// <see cref="QueryTable{T}"/> does on a query: a named source (with its joins) or a union, built from this shaper's
		/// context; a row set (<see cref="TableDataSource.RowSet"/>), resolved with the app's <c>AddRowSets</c> resolver; or a
		/// blend (<see cref="TableDataSource.Blend"/>), whose sides it reads one after another and joins in memory. The page
		/// isn't applied; on EF Core, the add-on's <c>TableAsync</c> without a source reads one.
		/// </summary>
		/// <remarks>
		/// The shaper must be bound with <see cref="WithContext{TContext}(TContext)"/>. A request with no <c>dataSource</c>, or
		/// one sent to an unbound shaper, is a 400 at <c>dataSource</c>; an unknown name is a 400 at
		/// <c>dataSource.source</c>, and the message lists no names. A source with an asynchronous factory is awaited first. A
		/// row set's rows, and a blend's sides, are read here, into memory, so the query it returns runs in memory; any other
		/// data source's query runs in its provider.
		/// </remarks>
		/// <param name="request">The request.</param>
		/// <param name="fallbackOrder">
		/// The tie-breaker of a table without <c>groupBy</c> when no default order is configured for the source's type, read
		/// from the source built for the request, such as its primary key. Ignored with <c>groupBy</c>. A row set keeps its own order.
		/// </param>
		/// <param name="cancellationToken">Passed to the source's factory and the row set resolver.</param>
		/// <returns>The columns and the ordered rows.</returns>
		/// <exception cref="QueryRequestException">
		/// The request is invalid. The path points at the part, such as <c>dataSource.source</c> or <c>columns[1]</c>. A row
		/// set that the resolver doesn't return, or that has more rows than <see cref="QueryShaperOptions.MaxRowSetRows"/>, is
		/// a 400 at <c>dataSource.rowSet</c>.
		/// </exception>
		/// <exception cref="InvalidOperationException">
		/// The source is registered for another context type than the bound one, a table without <c>groupBy</c> has nothing to
		/// order its rows by, or the row set breaks the rules of <see cref="RowSet"/>. All are server errors.
		/// </exception>
		/// <exception cref="NotSupportedException">The implementation doesn't apply table requests from named sources.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/reports", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     shaper.WithContext(db).TableAsync(request, ct));
		/// </code>
		/// </example>
		ValueTask<TableQuery> QueryTableAsync(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder = null, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(QueryTableAsync)}.");

		/// <summary>
		/// Applies a table request without <c>groupBy</c> for cursor paging: the columns as <see cref="QueryTable{T}"/>
		/// builds them, the rows after <c>page.after</c> (or the first ones without it), in an order that ends in a unique
		/// field. Read it with <c>CursorTable</c> or, on EF Core, <c>CursorTableAsync</c>.
		/// </summary>
		/// <remarks>
		/// The order is the request's, then the default order configured with <c>ConfigureDefaultOrder</c>, then
		/// <paramref name="uniqueKey"/>. A column that reads neighbor rows (<c>Previous</c>, <c>Next</c>) is a request error,
		/// since a page read by cursor doesn't have the rows before it.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request, with no <c>dataSource</c> and no <c>groupBy</c>.</param>
		/// <param name="uniqueKey">Fields that end the order, such as the primary key, when no default order is configured.</param>
		/// <returns>The columns and the query for one page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No default order is configured and no unique key is given, which is a server error.</exception>
		CursorTableQuery QueryCursorTable<T>(IQueryable<T> source, TableRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(QueryCursorTable)}.");

		/// <summary>
		/// Applies a table request for cursor paging as <see cref="QueryCursorTable{T}"/> does, on the named source it names.
		/// A union, row set, blend or join is a request error: page those by number.
		/// </summary>
		/// <remarks>Call it on a shaper bound with <see cref="WithContext{TContext}(TContext)"/>. A source with an asynchronous factory is awaited first.</remarks>
		/// <param name="request">The request, naming its <c>source</c>.</param>
		/// <param name="uniqueKey">Returns the fields that end the order for the source's query, such as its primary key.</param>
		/// <param name="cancellationToken">Passed to the source's factory.</param>
		/// <returns>The columns and the query for one page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, such as a missing or unknown source (path <c>dataSource.source</c>).</exception>
		/// <exception cref="InvalidOperationException">The source is registered for another context type, or there's no unique field to end the order with. Both are server errors.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support named sources.</exception>
		ValueTask<CursorTableQuery> QueryCursorTableAsync(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? uniqueKey = null, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(QueryCursorTableAsync)}.");

		/// <summary>
		/// Describes the rows of a data source as <see cref="DescribeSource(string, string?, int, bool, IReadOnlyDictionary{string, QueryVariable}?)"/> does its source, with
		/// one more field per join: the alias, marked with <see cref="FieldDescription.Join"/>, whose fields are the joined
		/// side's, written after it (<c>v.Page</c>). A row set is described as one text field per column, named as the app
		/// named it.
		/// </summary>
		/// <remarks>
		/// <see cref="QueryDescription.Root"/> stays the source's type. <paramref name="from"/> may start with an alias, such
		/// as <c>v</c> or <c>v.Campaign</c>, to describe a side. A union is described as its columns, with the types its
		/// branches settle; <paramref name="from"/> may be any selector on them (<c>At.Year</c>). On a row set or a blend,
		/// <paramref name="from"/> may be any selector a filter or column of its rows could read, such as
		/// <c>Spend|ParseDecimal()</c>. A source with an asynchronous factory is awaited first. The shaper must be bound with
		/// <see cref="WithContext{TContext}(TContext)"/>.
		/// </remarks>
		/// <param name="dataSource">The data source, as the request sends it.</param>
		/// <param name="from">The selector to start from, or <see langword="null"/> for the source and the aliases.</param>
		/// <param name="depth">How many levels of members to list below <paramref name="from"/>, an alias's fields counting as one, up to <see cref="QueryShaperOptions.MaxDescribeDepth"/>; 0 for the field at <paramref name="from"/> alone.</param>
		/// <param name="grouped">
		/// Whether <paramref name="from"/> is a grouped table's column or <c>having</c> field, read on a group of rows, such as
		/// <c>Count()</c> or <c>Sum(Price)</c>; <see langword="false"/> (the default) for one read on a row. It needs a
		/// <paramref name="from"/>: without one, it's a <see cref="QueryRequestException"/> at <c>from</c>.
		/// </param>
		/// <param name="let">
		/// The request's variables (<see cref="TableRequest.Let"/>), so the text may use them as <c>:name</c>; <see langword="null"/>
		/// (the default) for none. A variable that isn't valid is ignored unless the text uses it: then it's a
		/// <see cref="QueryRequestException"/> at <c>let.name</c>.
		/// </param>
		/// <param name="cancellationToken">Passed to the source's factory and the row set resolver.</param>
		/// <returns>The description. Each call builds a new one.</returns>
		/// <exception cref="QueryRequestException">
		/// The data source is invalid, as a table request with it would be (paths such as <c>dataSource.source</c> or
		/// <c>dataSource.join[0].relation</c>), the resolver doesn't return the row set (path <c>dataSource.rowSet</c>), or
		/// <paramref name="from"/> doesn't parse under the policy (path <c>from</c>).
		/// </exception>
		/// <exception cref="QueryRequestException"><paramref name="depth"/> is negative, past <see cref="QueryShaperOptions.MaxDescribeDepth"/>, or 0 with no <paramref name="from"/>. The path is <c>depth</c>.</exception>
		/// <exception cref="InvalidOperationException">As for <see cref="CompleteAsync(TableDataSource, string, bool, IReadOnlyDictionary{string, QueryVariable}?, CancellationToken)"/>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support named sources.</exception>
		/// <example>
		/// <code>
		/// var dataSource = new TableDataSource { Source = "Contacts", Join = [new() { Relation = "Visits", As = "v", Kind = JoinKind.Left }] };
		/// var fields = (await shaper.WithContext(db).DescribeSourceAsync(dataSource, cancellationToken: ct)).Fields;
		/// // Contact's fields, then "v" (Join: Left) with "v.Page", "v.At", …
		/// var having = await shaper.WithContext(db).DescribeSourceAsync(dataSource, "Count()", depth: 0, grouped: true, cancellationToken: ct);  // int, and its conditions
		/// </code>
		/// </example>
		ValueTask<QueryDescription> DescribeSourceAsync(TableDataSource dataSource, string? from = null, int depth = 2, bool grouped = false, IReadOnlyDictionary<string, QueryVariable>? let = null, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(DescribeSourceAsync)}.");

		/// <summary>
		/// A shaper like this one, bound to the request's context, from which the named sources a table request names are
		/// built. It keeps this shaper's selector policy.
		/// </summary>
		/// <remarks>
		/// When the context is itself a store's database (<c>Store((AppDb db) => db, …)</c>), that store also applies to the
		/// queries an endpoint passes: its preset, instead of <see cref="QueryShaperOptions.QueryPreset"/>, and its relations.
		/// A context that holds several databases, or that two stores read, picks none: call <see cref="InStore{TDb}"/>.
		/// Bind per request and don't keep the result: it holds the context, such as a scoped <c>DbContext</c>. Creating it
		/// is cheap. The context is matched against the type each source was registered for when the source is used.
		/// </remarks>
		/// <typeparam name="TContext">The context's type, such as the app's <c>DbContext</c>, or a record holding it and the tenant.</typeparam>
		/// <param name="context">The context.</param>
		/// <returns>The bound shaper.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support named sources.</exception>
		IQueryShaper WithContext<TContext>(TContext context) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(WithContext)}.");

		/// <summary>
		/// A shaper like this one whose own queries (<see cref="Query{T}"/>, <see cref="QueryTable{T}"/>, <c>PageAsync</c>) are
		/// checked against the preset of the store on <typeparamref name="TDb"/>, instead of the app-wide
		/// <see cref="QueryShaperOptions.QueryPreset"/>, and, when the shaper is bound, offer the store's relations. It keeps
		/// this shaper's selector policy and context.
		/// </summary>
		/// <remarks>
		/// For an endpoint that passes a query of its own, when the bound context doesn't say which store it's from: it holds
		/// several databases, two stores read it, or nothing is bound. <see cref="WithContext{TContext}(TContext)"/> with a
		/// store's own database picks the store already, and a request that names a source uses that source's store on any
		/// shaper. The store stays picked if the shaper is bound again. Creating the shaper is cheap.
		/// </remarks>
		/// <typeparam name="TDb">The store's database type, as registered.</typeparam>
		/// <returns>The shaper in the store.</returns>
		/// <exception cref="InvalidOperationException">No store is on <typeparamref name="TDb"/>, or several are: pick one with <see cref="InStore(string)"/>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support stores.</exception>
		/// <example><code>await shaper.InStore&lt;SalesDb&gt;().PageAsync(ctx.Sales.Leads, request, ct);</code></example>
		IQueryShaper InStore<TDb>()
			where TDb : class =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(InStore)}.");

		/// <summary>As <see cref="InStore{TDb}"/>, with the store picked by its name.</summary>
		/// <param name="name">The store's name, ignoring case.</param>
		/// <returns>The shaper in the store.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
		/// <exception cref="InvalidOperationException">No store has that name.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support stores.</exception>
		IQueryShaper InStore(string name) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(InStore)}.");

		/// <summary>
		/// The request limits this shaper enforces, as every description carries them in <see cref="QueryDescription.Limits"/>,
		/// for a client that needs them before it describes anything, such as an upload form checking a row set's size.
		/// </summary>
		/// <remarks>It needs no context. Each read builds a new instance.</remarks>
		/// <exception cref="NotSupportedException">The implementation doesn't expose its limits.</exception>
		QueryLimits Limits =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(Limits)}.");

		/// <summary>
		/// The selector policy this shaper checks a request's fields against: the app's
		/// <see cref="QueryShaperOptions.SelectorPolicy"/> with its <see cref="QueryShaperOptions.QueryPreset"/>. After
		/// <see cref="InStore{TDb}"/>, or bound with <see cref="WithContext{TContext}(TContext)"/> to a store's database, it's
		/// the store's preset instead, with the store's relations as members when the shaper is bound.
		/// </summary>
		/// <remarks>
		/// It needs no context. For the functions a typed query accepts, pass it to <c>FunctionCatalog.After(type, policy)</c>.
		/// A named source is checked against its own store's preset, whatever this shaper's is, so for what a source accepts
		/// read its description (<see cref="DescribeSource"/>), whose fields list their <c>Functions</c>.
		/// </remarks>
		/// <exception cref="NotSupportedException">The implementation doesn't expose its policy.</exception>
		SelectorPolicy Policy =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(Policy)}.");

		/// <summary>
		/// Describes the named sources a table request may name, in the order they were registered: each one's name and
		/// fields, as <see cref="DescribeFields{T}(string?, int)"/> describes them under this shaper's selector policy.
		/// </summary>
		/// <remarks>It needs no context: the singleton shaper describes the catalog.</remarks>
		/// <param name="depth">How many levels of members to list for each source, from 1 to <see cref="QueryShaperOptions.MaxDescribeDepth"/>.</param>
		/// <returns>The sources. Each call builds a new list.</returns>
		/// <exception cref="QueryRequestException"><paramref name="depth"/> is below 1 or past <see cref="QueryShaperOptions.MaxDescribeDepth"/>. The path is <c>depth</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support named sources.</exception>
		IReadOnlyList<SourceDescription> DescribeSources(int depth = 2) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(DescribeSources)}.");

		/// <summary>
		/// Describes one named source as <see cref="DescribeFields{T}(string?, int)"/> does, for a source type known only by
		/// its name, such as to list the fields below one whose <see cref="FieldDescription.HasMore"/> is set.
		/// </summary>
		/// <param name="name">The source's name, ignoring case.</param>
		/// <param name="from">The selector to start from, or <see langword="null"/> for the source type itself.</param>
		/// <param name="depth">How many levels of members to list below <paramref name="from"/>, up to <see cref="QueryShaperOptions.MaxDescribeDepth"/>; 0 for the field at <paramref name="from"/> alone.</param>
		/// <param name="grouped">
		/// Whether <paramref name="from"/> is a grouped table's column or <c>having</c> field, read on a group of rows, such as
		/// <c>Count()</c> or <c>Sum(Price)</c>; <see langword="false"/> (the default) for one read on a row. It needs a
		/// <paramref name="from"/>: without one, it's a <see cref="QueryRequestException"/> at <c>from</c>.
		/// </param>
		/// <param name="let">
		/// The request's variables (<see cref="TableRequest.Let"/>), so the text may use them as <c>:name</c>; <see langword="null"/>
		/// (the default) for none. A variable that isn't valid is ignored unless the text uses it: then it's a
		/// <see cref="QueryRequestException"/> at <c>let.name</c>.
		/// </param>
		/// <returns>The description. Each call builds a new one.</returns>
		/// <exception cref="QueryRequestException">No source has that name (path <c>source</c>), or <paramref name="from"/> doesn't parse under the policy (path <c>from</c>).</exception>
		/// <exception cref="QueryRequestException"><paramref name="depth"/> is negative, past <see cref="QueryShaperOptions.MaxDescribeDepth"/>, or 0 with no <paramref name="from"/>. The path is <c>depth</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't support named sources.</exception>
		QueryDescription DescribeSource(string name, string? from = null, int depth = 2, bool grouped = false, IReadOnlyDictionary<string, QueryVariable>? let = null) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(DescribeSource)}.");
	}
}
