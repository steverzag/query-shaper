
namespace Steverzag.QueryShaper
{
	/// <summary>
	/// Applies client requests to a query. It validates its input, applies the <see cref="QueryShaperOptions"/> and their
	/// guard rails, and reports every error in the request as a <see cref="QueryRequestException"/>.
	/// </summary>
	/// <remarks>
	/// Register it with <c>AddQueryShaper</c> and inject it. For queries built in code from trusted input, the extension
	/// methods (<c>ApplyLogicsFilter</c>, <c>ApplyOrder</c>, …) do the same work without the checks; don't pass client
	/// input to them.
	/// </remarks>
	/// <example>
	/// <code>
	/// app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaper shaper) =>
	/// {
	///     var page = shaper.ApplyPaged&lt;Product, ProductDto&gt;(db.Products.OrderBy(p => p.Id), request);
	///     return new { items = page, page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages };
	/// });
	/// </code>
	/// </example>
	public interface IQueryShaper
	{
		/// <summary>Applies the search configured for <typeparamref name="T"/>. A blank search leaves the query unchanged.</summary>
		/// <remarks>A search configured from lookups looks only in the lookups the member filter allows.</remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="search">The text to search for.</param>
		/// <returns>The filtered query.</returns>
		/// <exception cref="QueryRequestException">The search is longer than <see cref="QueryShaperOptions.MaxSearchLength"/>, or the member filter hides every lookup.</exception>
		/// <exception cref="InvalidOperationException">The search isn't blank and no search is configured for <typeparamref name="T"/>, which is a server error.</exception>
		IQueryable<T> ApplySearch<T>(IQueryable<T> source, string? search);

		/// <summary>Applies filters, combined left to right.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="filters">The filters.</param>
		/// <returns>The filtered query.</returns>
		/// <exception cref="QueryRequestException">A filter is invalid or over a cap. Its path is relative to <paramref name="filters"/>, such as <c>[1].filters[0].field</c>.</exception>
		IQueryable<T> ApplyFilters<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters);

		/// <summary>
		/// Applies orders, the first as the primary sort, then the default order configured for <typeparamref name="T"/>
		/// as a tie-breaker. With no orders, the default alone, unless <paramref name="source"/> is already ordered.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="order">The orders.</param>
		/// <returns>The ordered query, or <paramref name="source"/> if there's nothing to order by.</returns>
		/// <exception cref="QueryRequestException">An order is invalid, on an unsortable type, or over <see cref="QueryShaperOptions.MaxOrders"/>.</exception>
		IQueryable<T> ApplyOrder<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order);

		/// <summary>Projects the query with the map registered from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="source">The query.</param>
		/// <returns>The projected query.</returns>
		IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source);

		/// <summary>Fills in the default page size, and checks the page against the options.</summary>
		/// <param name="page">The requested page, or <see langword="null"/> for page 1 at the default size.</param>
		/// <returns>The page, with its size set.</returns>
		/// <exception cref="QueryRequestException">The index is below 1, or the size is below 1 or above <see cref="QueryShaperOptions.MaxPageSize"/>. The path is <c>index</c> or <c>size</c>.</exception>
		PageRequest ResolvePage(PageRequest? page);

		/// <summary>
		/// Fills in the default page size of a grouped request, and checks the page against the options: as
		/// <see cref="ResolvePage"/>, with <see cref="QueryShaperOptions.DefaultGroupPageSize"/> and
		/// <see cref="QueryShaperOptions.MaxGroupPageSize"/>.
		/// </summary>
		/// <param name="page">The requested page, or <see langword="null"/> for page 1 at the default size.</param>
		/// <returns>The page, with its size set.</returns>
		/// <exception cref="QueryRequestException">The index is below 1, or the size is below 1 or above the grouped maximum. The path is <c>index</c> or <c>size</c>.</exception>
		/// <remarks>A default interface member: a hand-written shaper that doesn't implement it uses <see cref="ResolvePage"/>.</remarks>
		PageRequest ResolveGroupPage(PageRequest? page) => ResolvePage(page);

		/// <summary>Applies a request's search, then its filters, then its order. The page isn't applied; use <c>ApplyPaged</c> for that.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The query, searched, filtered and ordered.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. The path points at the part, such as <c>filters[1].filters[0].field</c>.</exception>
		IQueryable<T> Apply<T>(IQueryable<T> source, QueryRequest request);

		/// <summary>
		/// Applies a request as <see cref="Apply{T}"/> does, and makes sure the rows have an order to page by. The page
		/// isn't applied; <c>ApplyPaged</c> and <c>ApplyPagedAsync</c> call this, then read it.
		/// </summary>
		/// <remarks>
		/// The order is the request's, then a tie-breaker: the default order configured for <typeparamref name="T"/>, or
		/// <paramref name="fallbackOrder"/> when none is. With no request order, a source that's already ordered keeps its
		/// order; otherwise the tie-breaker alone orders it.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <param name="fallbackOrder">An order to use when no default is configured, such as the primary key the EF add-on passes. It's trusted: it isn't validated.</param>
		/// <returns>The query, searched, filtered and ordered.</returns>
		/// <exception cref="QueryRequestException">The request is invalid.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows: no request order, an unordered source, no default order and no fallback. That's a server error.</exception>
		IQueryable<T> ApplyForPaging<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? fallbackOrder = null);

		/// <summary>
		/// Applies a request for cursor (keyset) paging: its search, filters and order, then only the rows after
		/// <c>page.after</c>, at most one more than the page size. <c>ApplyCursorPaged</c> and the EF add-on's
		/// <c>ApplyCursorPagedAsync</c> call this, then read it.
		/// </summary>
		/// <remarks>
		/// The order is the request's, then the default order configured for <typeparamref name="T"/>, then
		/// <paramref name="uniqueKey"/>, each field once; the source's own order is replaced. The last field must be unique,
		/// or rows are skipped where a page ends: with no <paramref name="uniqueKey"/>, the default order must end in one.
		/// Nulls go where <see cref="QueryShaperOptions.OrderNulls"/> says, or last when it's unset. A cursor holds the last
		/// row's order values, the default order's and the key's included, readable by whoever has it.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request. Its page has a size and an <c>after</c>, never an index.</param>
		/// <param name="uniqueKey">A unique key to end the order with, such as the primary key the EF add-on passes. It's trusted: it isn't validated against the member filter.</param>
		/// <returns>The query to read, and how to build the page from what it reads.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, such as a page index or a cursor this endpoint didn't return (path <c>page.after</c>).</exception>
		/// <exception cref="InvalidOperationException">No default order is configured and no <paramref name="uniqueKey"/> is given, which is a server error.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't page by cursor.</exception>
		CursorQuery<T> ApplyForCursor<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(ApplyForCursor)}.");

		/// <summary>
		/// Applies a request for cursor paging as <see cref="ApplyForCursor{T}"/> does, then the registered map. The order
		/// values are read next to the mapped row, so they needn't be in it.
		/// </summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <param name="uniqueKey">A unique key to end the order with. It's trusted.</param>
		/// <returns>The query to read, and how to build the page from what it reads.</returns>
		/// <exception cref="QueryRequestException">The request is invalid.</exception>
		/// <exception cref="InvalidOperationException">No default order is configured and no <paramref name="uniqueKey"/> is given, or no map is registered for the pair.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't page by cursor, or the registered mapper doesn't project with one <c>Select</c>.</exception>
		CursorQuery<TOut> ApplyForCursor<TIn, TOut>(IQueryable<TIn> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(ApplyForCursor)}.");

		/// <summary>Applies a request as <see cref="Apply{T}"/> does, then the registered map. Selectors name the source type's properties.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The projected query.</returns>
		/// <exception cref="QueryRequestException">The request is invalid.</exception>
		IQueryable<TOut> Apply<TIn, TOut>(IQueryable<TIn> source, QueryRequest request);

		/// <summary>
		/// Describes what a client may send for <typeparamref name="T"/>: the fields below <paramref name="from"/> that this
		/// shaper's member filter allows, with the conditions, order and functions each accepts, and the request caps.
		/// </summary>
		/// <remarks>
		/// A shaper from <see cref="IQueryShaperFactory.Create"/> describes under its own filter, the one its requests are
		/// checked against. A field cut off by <paramref name="depth"/>, or whose type is already on the way down, has
		/// <see cref="FieldDescription.HasMore"/> set: call again with its selector as <paramref name="from"/>.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="from">
		/// The selector to start from, such as <c>Reviews</c> or <c>Reviews|First()</c>, or <see langword="null"/> for
		/// <typeparamref name="T"/> itself.
		/// </param>
		/// <param name="depth">How many levels of members to list below <paramref name="from"/>; at least 1.</param>
		/// <returns>The description. Each call builds a new one.</returns>
		/// <exception cref="QueryRequestException"><paramref name="from"/> doesn't parse under the filter. The path is <c>from</c>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="depth"/> is below 1.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		/// <example>
		/// <code>
		/// var shaper = shapers.Create(VendorFilter);
		/// var fields = shaper.DescribeFields&lt;Product&gt;().Fields;    // Name, Price, Category (with its fields), …
		/// var more = shaper.DescribeFields&lt;Product&gt;("Reviews");     // what a review offers, one call later
		/// </code>
		/// </example>
		QueryDescription DescribeFields<T>(string? from = null, int depth = 2) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(DescribeFields)}.");

		/// <summary>
		/// Describes the columns the map from <typeparamref name="TIn"/> to <typeparamref name="TOut"/> fills, and for each
		/// whether this shaper's member filter accepts its selector, with the conditions and order it accepts then.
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
		/// var columns = shapers.Create(VendorFilter).DescribeColumns&lt;Product, ProductRow&gt;().Columns;
		/// // ReviewCount: Selector "Reviews|Count()", Queryable, Sortable; CostPrice: not Queryable
		/// </code>
		/// </example>
		ColumnsDescription DescribeColumns<TIn, TOut>() =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(DescribeColumns)}.");

		/// <summary>
		/// What can be written next in a selector being typed, under this shaper's member filter: the members, and after a
		/// <c>|</c> the functions, as <see cref="PropertySelectors.MemberFilter.Next{T}(string)"/> lists them.
		/// </summary>
		/// <remarks>
		/// A shaper from <see cref="IQueryShaperFactory.Create"/> answers under its own filter, the one its requests are
		/// checked against, so a selector built from the suggestions passes the same checks. An app doesn't recombine the
		/// filters itself.
		/// </remarks>
		/// <typeparam name="T">The type the selector starts from.</typeparam>
		/// <param name="prefix">The text typed so far, such as <c>Reviews|First()|</c>.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">The text before the part being typed doesn't parse under the filter. The path is <c>prefix</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		/// <example>
		/// <code>
		/// var next = shapers.Create(VendorFilter).Next&lt;Product&gt;("Category.");
		/// // the members of Category that a vendor's requests may use
		/// </code>
		/// </example>
		PropertySelectors.Metadata.SelectorContinuations Next<T>(string prefix) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(Next)}.");

		/// <summary>The non-generic form of <see cref="Next{T}(string)"/>, for a root type known only at run time.</summary>
		/// <param name="root">The type the selector starts from.</param>
		/// <param name="prefix">The text typed so far.</param>
		/// <returns>What can follow the prefix.</returns>
		/// <exception cref="QueryRequestException">The text before the part being typed doesn't parse under the filter. The path is <c>prefix</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't describe its requests.</exception>
		PropertySelectors.Metadata.SelectorContinuations Next(Type root, string prefix) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(Next)}.");

		/// <summary>
		/// Applies a grouped request: its search and filters on the rows, the grouping, its filters on the groups, and its
		/// order, with the keys as tie-breakers so pages are stable. The page isn't applied; use <c>ApplyGroupedPaged</c>
		/// or, on EF Core, <c>ApplyGroupedPagedAsync</c> for that.
		/// </summary>
		/// <remarks>
		/// Every selector is checked against the member filter. A key must be one value per row, and an aggregate one value
		/// per group. The order, the filters on the groups and the page run in the database.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The columns and the ordered rows, one per group.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. The path points at the part, such as <c>groupBy[0]</c>, <c>aggregates[1]</c>, <c>having[0].field</c> or <c>order[0].column</c>.</exception>
		/// <exception cref="NotSupportedException">The implementation doesn't apply grouped requests.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/reports/sales", async (GroupRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     await shaper.ApplyGroupedPagedAsync(db.OrderLines, request, ct));
		/// </code>
		/// </example>
		[Obsolete("Use QueryTable with a TableRequest: 'aggregates' becomes 'columns', and the result is a TableQuery. See the upgrade notes in the CHANGELOG.")]
		GroupedQuery ApplyGrouped<T>(IQueryable<T> source, GroupRequest request) =>
			throw new NotSupportedException($"{GetType().Name} doesn't implement {nameof(ApplyGrouped)}.");

		/// <summary>
		/// Applies a table request, for reports built in a UI: the variables, its search and filters on the rows, then
		/// either one table row per source row (no <c>groupBy</c>) or one per group, with its filters on the groups, and its
		/// order. The page isn't applied; use <c>Table</c> or, on EF Core, <c>TableAsync</c> for that.
		/// </summary>
		/// <remarks>
		/// Every selector is checked against the member filter, and the columns are capped by
		/// <see cref="QueryShaperOptions.MaxAggregates"/>. Without <c>groupBy</c>, a column is one value per row, and the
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
	}
}
