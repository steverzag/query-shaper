using Steverzag.QueryShaper.Extensibility;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	/// <summary>Applies a whole request, page included, runs it and returns the page.</summary>
	public static class QueryShaperPagingExtensions
	{
		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.Query{T}"/> does, then reads its page. A request with no page gets
		/// page 1 at the default size, so it never returns every row.
		/// </summary>
		/// <remarks>
		/// The rows need an order: the request's, the source's, or the default configured with <c>ConfigureDefaultOrder</c>.
		/// On EF Core, the add-on's <c>PageAsync</c> also falls back to the primary key.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows, which is a server error.</exception>
		public static PaginatedList<T> Page<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			var pipeline = QueryShaperPipeline.For(shaper);
			var page = DefaultQueryShaper.Within("page", () => pipeline.ResolvePage(request.Page));
			return pipeline.ForPaging(source, request).Paginate(page);
		}

		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.Query{TIn, TOut}"/> does, then reads its page of mapped rows. A
		/// request with no page gets page 1 at the default size.
		/// </summary>
		/// <remarks>The rows need an order, as for <see cref="Page{T}"/>.</remarks>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows, which is a server error.</exception>
		public static PaginatedList<TOut> Page<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			var pipeline = QueryShaperPipeline.For(shaper);
			var page = DefaultQueryShaper.Within("page", () => pipeline.ResolvePage(request.Page));
			return shaper.Map<TIn, TOut>(pipeline.ForPaging(source, request)).Paginate(page);
		}

		/// <summary>
		/// Applies a request for cursor (keyset) paging and reads its page: the rows after <c>page.after</c>, or the first
		/// ones without it. A request with no page gets the default size.
		/// </summary>
		/// <remarks>
		/// The order must end in a unique field: configure a default order that does with <c>ConfigureDefaultOrder</c>. On
		/// EF Core, the add-on's <c>CursorPageAsync</c> ends it with the primary key.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page, with the cursor of the next one.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No default order is configured for <typeparamref name="T"/>, which is a server error.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/feed", (QueryRequest request, AppDb db, IQueryShaper shaper) =>
		///     shaper.CursorPage(db.Posts, request));   // { items, nextCursor, hasMore, pageSize }
		/// </code>
		/// </example>
		public static CursorPage<T> CursorPage<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			var query = QueryShaperPipeline.For(shaper).ForCursor(source, request);
			return query.ToPage([.. query.Rows]);
		}

		/// <summary>
		/// Applies a request for cursor paging as <see cref="CursorPage{T}"/> does, then reads its page of mapped rows. The
		/// order values are read next to the mapped rows, so they needn't be in them.
		/// </summary>
		/// <remarks>The order must end in a unique field, as for <see cref="CursorPage{T}"/>.</remarks>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page, with the cursor of the next one.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No default order is configured for <typeparamref name="TIn"/>, or no map is registered for the pair.</exception>
		public static CursorPage<TOut> CursorPage<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			var query = QueryShaperPipeline.For(shaper).ForCursor<TIn, TOut>(source, request);
			return query.ToPage([.. query.Rows]);
		}

		/// <summary>
		/// Applies a table request as <see cref="IQueryShaper.QueryTable{T}"/> does, then reads one page of it. A request
		/// with no page gets page 1 at the default size: the group page sizes with <c>groupBy</c>, the row page sizes
		/// without it.
		/// </summary>
		/// <remarks>
		/// Without <c>groupBy</c>, the rows need an order: the request's, the source's, or the default configured with
		/// <c>ConfigureDefaultOrder</c>. On EF Core, the add-on's <c>TableAsync</c> also falls back to the primary key.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The columns and the page of rows.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">A table without <c>groupBy</c> has nothing to order its rows by, which is a server error.</exception>
		public static TablePage Table<T>(this IQueryShaper shaper, IQueryable<T> source, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			var page = ResolveTablePage(shaper, request);
			var read = shaper.QueryTable(source, request).ForPage(page);
			var total = read.Count.Count();
			return read.ToPage([.. read.Rows], total);
		}

		/// <summary>
		/// Applies a table request on the source it names, as <see cref="IQueryShaper.QueryTable(TableRequest, Func{IQueryable, IReadOnlyList{OrderParameters}?}?)"/>
		/// does, then reads one page of it, as <see cref="Table{T}(IQueryShaper, IQueryable{T}, TableRequest)"/> does.
		/// </summary>
		/// <remarks>
		/// Call it on a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>. On EF Core, the add-on's
		/// <c>TableAsync</c> also falls back to the source's primary key.
		/// </remarks>
		/// <param name="shaper">The shaper, bound to the request's context.</param>
		/// <param name="request">The request, naming its <c>source</c>.</param>
		/// <returns>The columns and the page of rows.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, such as a missing or unknown source (path <c>source</c>).</exception>
		/// <exception cref="InvalidOperationException">The source is registered for another context type, or a table without <c>groupBy</c> has nothing to order its rows by. Both are server errors.</exception>
		public static TablePage Table(this IQueryShaper shaper, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			var page = ResolveTablePage(shaper, request);
			var read = shaper.QueryTable(request).ForPage(page);
			var total = read.Count.Count();
			return read.ToPage([.. read.Rows], total);
		}

		/// <summary>
		/// Applies a table request without <c>groupBy</c> as <see cref="IQueryShaper.QueryCursorTable{T}"/> does, then reads
		/// its page: the rows after <c>page.after</c>, or the first ones without it, with no count.
		/// </summary>
		/// <remarks>The order must end in a unique field: configure a default order that does with <c>ConfigureDefaultOrder</c>.
		/// On EF Core, the add-on's <c>CursorTableAsync</c> ends it with the primary key.</remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The columns, the page of rows and the cursor of the next page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No default order is configured for <typeparamref name="T"/>, which is a server error.</exception>
		public static TableCursorPage CursorTable<T>(this IQueryShaper shaper, IQueryable<T> source, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			var query = shaper.QueryCursorTable(source, request);
			return query.ToPage([.. query.Rows]);
		}

		/// <summary>
		/// Applies a table request on the named source it names, as <see cref="IQueryShaper.QueryCursorTable(TableRequest, Func{IQueryable, IReadOnlyList{OrderParameters}?}?)"/>
		/// does, then reads its page as <see cref="CursorTable{T}(IQueryShaper, IQueryable{T}, TableRequest)"/> does.
		/// </summary>
		/// <remarks>Call it on a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>.</remarks>
		/// <param name="shaper">The shaper, bound to the request's context.</param>
		/// <param name="request">The request, naming its <c>source</c>.</param>
		/// <returns>The columns, the page of rows and the cursor of the next page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, such as a union, which is paged by number.</exception>
		/// <exception cref="InvalidOperationException">The source is registered for another context type, or there's no unique field to end the order with. Both are server errors.</exception>
		public static TableCursorPage CursorTable(this IQueryShaper shaper, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			var query = shaper.QueryCursorTable(request);
			return query.ToPage([.. query.Rows]);
		}

		internal static PageRequest ResolveTablePage(IQueryShaper shaper, TableRequest request)
		{
			var pipeline = QueryShaperPipeline.For(shaper);
			return DefaultQueryShaper.Within("page", () => request.GroupBy.Count > 0 ? pipeline.ResolveGroupPage(request.Page) : pipeline.ResolvePage(request.Page));
		}

		/// <summary>Obsolete: use <see cref="Page{T}"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page.</returns>
		[Obsolete("Use Page. See the upgrade notes in the CHANGELOG.")]
		public static PaginatedList<T> ApplyPaged<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
			=> shaper.Page(source, request);

		/// <summary>Obsolete: use <see cref="Page{TIn, TOut}"/>.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page.</returns>
		[Obsolete("Use Page. See the upgrade notes in the CHANGELOG.")]
		public static PaginatedList<TOut> ApplyPaged<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request)
			=> shaper.Page<TIn, TOut>(source, request);

		/// <summary>Obsolete: use <see cref="CursorPage{T}"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page, with the cursor of the next one.</returns>
		[Obsolete("Use CursorPage. See the upgrade notes in the CHANGELOG.")]
		public static CursorPage<T> ApplyCursorPaged<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
			=> shaper.CursorPage(source, request);

		/// <summary>Obsolete: use <see cref="CursorPage{TIn, TOut}"/>.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page, with the cursor of the next one.</returns>
		[Obsolete("Use CursorPage. See the upgrade notes in the CHANGELOG.")]
		public static CursorPage<TOut> ApplyCursorPaged<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request)
			=> shaper.CursorPage<TIn, TOut>(source, request);

		/// <summary>
		/// Applies a grouped request as <see cref="IQueryShaper.ApplyGrouped{T}"/> does, then reads its page of groups. A
		/// request with no page gets page 1 at the default size.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The columns and the page of groups.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		[Obsolete("Use Table with a TableRequest: 'aggregates' becomes 'columns', and the result is a TablePage. See the upgrade notes in the CHANGELOG.")]
		public static GroupedPage ApplyGroupedPaged<T>(this IQueryShaper shaper, IQueryable<T> source, GroupRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			var page = DefaultQueryShaper.Within("page", () => QueryShaperPipeline.For(shaper).ResolveGroupPage(request.Page));
			var grouped = shaper.ApplyGrouped(source, request);
			return new GroupedPage(grouped.Columns, grouped.Rows.Paginate(page));
		}
	}
}
