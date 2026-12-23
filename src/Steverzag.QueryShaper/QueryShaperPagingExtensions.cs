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
		public static Page<T> Page<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			return TracedRead.Run(() => QueryTelemetry.Start(shaper, QueryReadKind.Page, typeof(T), request), trace =>
			{
				var pipeline = QueryShaperPipeline.For(shaper);
				var page = DefaultQueryShaper.Within("page", () => pipeline.ResolvePage(request.Page));
				return pipeline.ForPaging(source, request).Paginate(page, trace);
			}, r => r.Items.Count);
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
		public static Page<TOut> Page<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			return TracedRead.Run(() => QueryTelemetry.Start(shaper, QueryReadKind.Page, typeof(TIn), request), trace =>
			{
				var pipeline = QueryShaperPipeline.For(shaper);
				var page = DefaultQueryShaper.Within("page", () => pipeline.ResolvePage(request.Page));
				return shaper.Map<TIn, TOut>(pipeline.ForPaging(source, request)).Paginate(page, trace);
			}, r => r.Items.Count);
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
			return TracedRead.Run(() => QueryTelemetry.Start(shaper, QueryReadKind.CursorPage, typeof(T), request), _ =>
			{
				var query = QueryShaperPipeline.For(shaper).ForCursor(source, request);
				return query.ToPage([.. query.Rows]);
			}, r => r.Items.Count);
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
			return TracedRead.Run(() => QueryTelemetry.Start(shaper, QueryReadKind.CursorPage, typeof(TIn), request), _ =>
			{
				var query = QueryShaperPipeline.For(shaper).ForCursor<TIn, TOut>(source, request);
				return query.ToPage([.. query.Rows]);
			}, r => r.Items.Count);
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
			return TracedRead.Run(() => QueryTelemetry.Start(shaper, QueryReadKind.Table, typeof(T), request), trace =>
			{
				var page = ResolveTablePage(shaper, request);
				var read = shaper.QueryTable(source, request).ForPage(page);
				object?[][] rows = [.. read.Rows];
				if (read.TryToPage(rows, out var result))
				{
					return result;
				}
				trace?.Counted();
				return read.ToPage(rows, read.Count.Count());
			}, r => r.Rows.Count);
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
		public static CursorTablePage CursorTable<T>(this IQueryShaper shaper, IQueryable<T> source, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			return TracedRead.Run(() => QueryTelemetry.Start(shaper, QueryReadKind.CursorTable, typeof(T), request), _ =>
			{
				var query = shaper.QueryCursorTable(source, request);
				return query.ToPage([.. query.Rows]);
			}, r => r.Rows.Count);
		}

		internal static PageRequest ResolveTablePage(IQueryShaper shaper, TableRequest request)
		{
			var pipeline = QueryShaperPipeline.For(shaper);
			return DefaultQueryShaper.Within("page", () => request.GroupBy.Count > 0 ? pipeline.ResolveGroupPage(request.Page) : pipeline.ResolvePage(request.Page));
		}

	}
}
