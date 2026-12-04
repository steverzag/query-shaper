using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	/// <summary>Applies a whole request, page included, and reads the page.</summary>
	public static class QueryShaperPagingExtensions
	{
		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.ApplyForPaging{T}"/> does, then reads its page. A request with no
		/// page gets page 1 at the default size, so it never returns every row.
		/// </summary>
		/// <remarks>
		/// The rows need an order: the request's, the source's, or the default configured with <c>ConfigureDefaultOrder</c>.
		/// On EF Core, the add-on's <c>ApplyPagedAsync</c> also falls back to the primary key.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows, which is a server error.</exception>
		public static PaginatedList<T> ApplyPaged<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			var page = DefaultQueryShaper.Within("page", () => shaper.ResolvePage(request.Page));
			return shaper.ApplyForPaging(source, request).Paginate(page);
		}

		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.ApplyForPaging{T}"/> does, then the registered map, then reads its
		/// page. A request with no page gets page 1 at the default size.
		/// </summary>
		/// <remarks>The rows need an order, as for <see cref="ApplyPaged{T}"/>.</remarks>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows, which is a server error.</exception>
		public static PaginatedList<TOut> ApplyPaged<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			var page = DefaultQueryShaper.Within("page", () => shaper.ResolvePage(request.Page));
			return shaper.Map<TIn, TOut>(shaper.ApplyForPaging(source, request)).Paginate(page);
		}

		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.ApplyForCursor{T}"/> does, then reads its page: the rows after
		/// <c>page.after</c>, or the first ones without it. A request with no page gets the default size.
		/// </summary>
		/// <remarks>
		/// The order must end in a unique field: configure a default order that does with <c>ConfigureDefaultOrder</c>. On
		/// EF Core, the add-on's <c>ApplyCursorPagedAsync</c> ends it with the primary key.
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
		///     shaper.ApplyCursorPaged(db.Posts, request));   // { items, nextCursor, hasMore, pageSize }
		/// </code>
		/// </example>
		public static CursorPage<T> ApplyCursorPaged<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			var query = shaper.ApplyForCursor(source, request);
			return query.ToPage([.. query.Rows]);
		}

		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.ApplyForCursor{TIn, TOut}"/> does, then reads its page of mapped
		/// rows. A request with no page gets the default size.
		/// </summary>
		/// <remarks>The order must end in a unique field, as for <see cref="ApplyCursorPaged{T}"/>.</remarks>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <returns>The page, with the cursor of the next one.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No default order is configured for <typeparamref name="TIn"/>, or no map is registered for the pair.</exception>
		public static CursorPage<TOut> ApplyCursorPaged<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			var query = shaper.ApplyForCursor<TIn, TOut>(source, request);
			return query.ToPage([.. query.Rows]);
		}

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
			var page = DefaultQueryShaper.Within("page", () => shaper.ResolveGroupPage(request.Page));
			var grouped = shaper.ApplyGrouped(source, request);
			return new GroupedPage(grouped.Columns, grouped.Rows.Paginate(page));
		}

		/// <summary>
		/// Applies a table request as <see cref="IQueryShaper.QueryTable{T}"/> does, then reads its page. A request with no
		/// page gets page 1 at the default size: the group page sizes with <c>groupBy</c>, the row page sizes without it.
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
			var page = DefaultQueryShaper.Within("page", () => ResolveTablePage(shaper, request));
			var table = shaper.QueryTable(source, request);
			return new TablePage(table.Columns, table.Rows.Paginate(page));
		}

		private static PageRequest ResolveTablePage(IQueryShaper shaper, TableRequest request)
			=> request.GroupBy.Count > 0 ? shaper.ResolveGroupPage(request.Page) : shaper.ResolvePage(request.Page);
	}
}
