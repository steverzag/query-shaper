using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Extensibility;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	/// <summary>Applies a whole request and reads its page asynchronously with EF Core.</summary>
	public static class EntityFrameworkQueryShaperExtensions
	{
		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.Query{T}"/> does, with the entity's primary key as the
		/// fallback order, then reads its page asynchronously. A request with no page gets page 1 at the default size, so it
		/// never returns every row.
		/// </summary>
		/// <remarks>
		/// The primary key breaks ties after the request's order, or orders the page alone, when no default order is
		/// configured for <typeparamref name="T"/>. It's found only when <paramref name="source"/> starts from an entity of
		/// type <typeparamref name="T"/> whose key properties are all CLR properties.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="request">The request.</param>
		/// <param name="cancellationToken">Cancels the queries.</param>
		/// <returns>The page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows, not even a primary key, which is a server error.</exception>
		public static Task<Page<T>> PageAsync<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			return TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.Page, typeof(T), request), trace =>
			{
				var page = ResolvePage(shaper, request);
				var query = QueryShaperPipeline.For(shaper).ForPaging(source, request, PrimaryKeyOrder.For(source));
				return DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), () => query.PaginateAsync(page, trace, cancellationToken), typeof(T));
			}, r => r.Items.Count);
		}

		/// <summary>
		/// Applies a request as <see cref="PageAsync{T}"/> does, primary key fallback included, then the registered
		/// map, and reads its page asynchronously. A request with no page gets page 1 at the default size.
		/// </summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="request">The request.</param>
		/// <param name="cancellationToken">Cancels the queries.</param>
		/// <returns>The page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows, not even a primary key, which is a server error.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     shaper.PageAsync&lt;Product, ProductDto&gt;(db.Products, request, ct));   // { items, pageIndex, pageSize, totalCount, … }
		/// </code>
		/// </example>
		public static Task<Page<TOut>> PageAsync<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			return TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.Page, typeof(TIn), request), trace =>
			{
				var page = ResolvePage(shaper, request);
				var query = shaper.Map<TIn, TOut>(QueryShaperPipeline.For(shaper).ForPaging(source, request, PrimaryKeyOrder.For(source)));
				return DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), () => query.PaginateAsync(page, trace, cancellationToken), typeof(TIn));
			}, r => r.Items.Count);
		}

		/// <summary>
		/// Applies a table request as <see cref="IQueryShaper.QueryTable{T}"/> does, with the entity's primary key as the
		/// fallback order of a table without <c>groupBy</c>, then reads one page of the rows, and counts them unless the
		/// page gives the total or the request asks for no count. A request with no page gets page 1 at the default size.
		/// </summary>
		/// <remarks>
		/// The primary key breaks ties after the request's order, or orders the rows alone, when no default order is
		/// configured for <typeparamref name="T"/>. It's found only when <paramref name="source"/> starts from an entity of
		/// type <typeparamref name="T"/>. With <c>groupBy</c>, the keys break ties instead.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="request">The request.</param>
		/// <param name="cancellationToken">Cancels the queries.</param>
		/// <returns>The columns and the page of rows.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <exception cref="InvalidOperationException">A table without <c>groupBy</c> has nothing to order its rows by, not even a primary key, which is a server error.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/reports/custom", async (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     await shaper.TableAsync(db.OrderLines, request, ct));
		/// </code>
		/// </example>
		public static async Task<TablePage> TableAsync<T>(this IQueryShaper shaper, IQueryable<T> source, TableRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			return await TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.Table, typeof(T), request), async trace =>
			{
				var page = ResolvePage(() => request.GroupBy.Count > 0 ? QueryShaperPipeline.For(shaper).ResolveGroupPage(request.Page) : QueryShaperPipeline.For(shaper).ResolvePage(request.Page));
				var read = shaper.QueryTable(source, request, request.GroupBy.Count > 0 ? null : PrimaryKeyOrder.For(source)).ForPage(page);
				return await DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), async () =>
				{
					var rows = await read.Rows.ToListAsync(cancellationToken).ConfigureAwait(false);
					if (read.TryToPage(rows, out var result))
					{
						return result;
					}
					trace?.Counted();
					return read.ToPage(rows, await read.Count.CountAsync(cancellationToken).ConfigureAwait(false));
				}, typeof(T)).ConfigureAwait(false);
			}, r => r.Rows.Count).ConfigureAwait(false);
		}

		/// <summary>
		/// Applies a table request on the named source it names, as <see cref="IQueryShaper.QueryTableAsync(TableRequest, Func{IQueryable, IReadOnlyList{OrderParameters}?}?, CancellationToken)"/>
		/// does, with the source's primary key as the fallback order, then counts and reads one page as
		/// <see cref="TableAsync{T}(IQueryShaper, IQueryable{T}, TableRequest, CancellationToken)"/> does.
		/// </summary>
		/// <remarks>
		/// Call it on a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>. The primary key is
		/// found as for the overload with a source: when the named source starts from an entity of its type. A row set
		/// (<c>"rowSet"</c>) or a blend is read in memory.
		/// </remarks>
		/// <param name="shaper">The shaper, bound to the request's context.</param>
		/// <param name="request">The request, naming its <c>source</c>.</param>
		/// <param name="cancellationToken">Cancels the queries.</param>
		/// <returns>The columns and the page of rows.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, such as a missing or unknown source (path <c>source</c>).</exception>
		/// <exception cref="InvalidOperationException">The source is registered for another context type, or a table without <c>groupBy</c> has nothing to order its rows by. Both are server errors.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/reports", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     shaper.WithContext(db).TableAsync(request, ct));
		/// </code>
		/// </example>
		public static async Task<TablePage> TableAsync(this IQueryShaper shaper, TableRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			return await TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.Table, null, request), async trace =>
			{
				var page = ResolvePage(() => request.GroupBy.Count > 0 ? QueryShaperPipeline.For(shaper).ResolveGroupPage(request.Page) : QueryShaperPipeline.For(shaper).ResolvePage(request.Page));
				var read = (await DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), () => shaper.QueryTableAsync(request, PrimaryKeyOrder.For, cancellationToken).AsTask()).ConfigureAwait(false)).ForPage(page);
				if (read.Rows.Provider is not IAsyncQueryProvider)
				{
					object?[][] rows = [.. read.Rows];
					return read.TryToPage(rows, out var result) ? result : read.ToPage(rows, read.Count.Count());
				}
				return await DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), async () =>
				{
					var rows = await read.Rows.ToListAsync(cancellationToken).ConfigureAwait(false);
					if (read.TryToPage(rows, out var result))
					{
						return result;
					}
					trace?.Counted();
					return read.ToPage(rows, await read.Count.CountAsync(cancellationToken).ConfigureAwait(false));
				}).ConfigureAwait(false);
			}, r => r.Rows.Count).ConfigureAwait(false);
		}

		/// <summary>
		/// Applies a table request without <c>groupBy</c> as <see cref="IQueryShaper.QueryCursorTable{T}"/> does, with the
		/// primary key as the order's last field, and reads its page asynchronously, in one query with no count: the rows
		/// after <c>page.after</c>, or the first ones without it.
		/// </summary>
		/// <remarks>
		/// The primary key is added after the request's order and the default order, unless it's already in them. It's found
		/// only when <paramref name="source"/> starts from an entity of type <typeparamref name="T"/>; otherwise configure a
		/// default order that ends in a unique field.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="request">The request.</param>
		/// <param name="cancellationToken">Cancels the query.</param>
		/// <returns>The columns, the page of rows and the cursor of the next page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No primary key is found and no default order is configured, which is a server error.</exception>
		public static async Task<CursorTablePage> CursorTableAsync<T>(this IQueryShaper shaper, IQueryable<T> source, TableRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			return await TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.CursorTable, typeof(T), request), async _ =>
			{
				var query = shaper.QueryCursorTable(source, request, PrimaryKeyOrder.For(source));
				return query.ToPage(await DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), () => query.Rows.ToListAsync(cancellationToken), typeof(T)).ConfigureAwait(false));
			}, r => r.Rows.Count).ConfigureAwait(false);
		}

		/// <summary>
		/// Applies a table request on the named source it names, as <see cref="IQueryShaper.QueryCursorTableAsync(TableRequest, Func{IQueryable, IReadOnlyList{OrderParameters}?}?, CancellationToken)"/>
		/// does, with the source's primary key as the order's last field, and reads its page as
		/// <see cref="CursorTableAsync{T}(IQueryShaper, IQueryable{T}, TableRequest, CancellationToken)"/> does.
		/// </summary>
		/// <remarks>Call it on a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>. A union, row
		/// set, blend or join is a request error: page those with <c>TableAsync</c>.</remarks>
		/// <param name="shaper">The shaper, bound to the request's context.</param>
		/// <param name="request">The request, naming its <c>source</c>.</param>
		/// <param name="cancellationToken">Cancels the query.</param>
		/// <returns>The columns, the page of rows and the cursor of the next page.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, such as a missing or unknown source (path <c>dataSource.source</c>).</exception>
		/// <exception cref="InvalidOperationException">The source is registered for another context type, or there's no unique field to end the order with. Both are server errors.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/reports/scroll", (TableRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     shaper.WithContext(db).CursorTableAsync(request, ct));   // { columns, rows, nextCursor, hasMore, pageSize }
		/// </code>
		/// </example>
		public static async Task<CursorTablePage> CursorTableAsync(this IQueryShaper shaper, TableRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			return await TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.CursorTable, null, request), async _ =>
			{
				var query = await shaper.QueryCursorTableAsync(request, PrimaryKeyOrder.For, cancellationToken).ConfigureAwait(false);
				if (query.Rows.Provider is not IAsyncQueryProvider)
				{
					return query.ToPage([.. query.Rows]);
				}
				return query.ToPage(await DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), () => query.Rows.ToListAsync(cancellationToken)).ConfigureAwait(false));
			}, r => r.Rows.Count).ConfigureAwait(false);
		}

		/// <summary>
		/// Applies a request as <see cref="QueryShaperPagingExtensions.CursorPage{T}"/> does, with the primary key as the order's last
		/// field, and reads its page asynchronously, in one query with no count: the rows after <c>page.after</c>, or the
		/// first ones without it.
		/// </summary>
		/// <remarks>
		/// The primary key is added after the request's order and the default order, unless it's already in them, so the
		/// order is always unique. It's found only when <paramref name="source"/> starts from an entity of type
		/// <typeparamref name="T"/>; otherwise configure a default order that ends in a unique field.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="request">The request.</param>
		/// <param name="cancellationToken">Cancels the query.</param>
		/// <returns>The page, with the cursor of the next one.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No primary key is found and no default order is configured, which is a server error.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/feed", (QueryRequest request, AppDb db, IQueryShaper shaper, CancellationToken ct) =>
		///     shaper.CursorPageAsync(db.Posts, request, ct));   // { items, nextCursor, hasMore, pageSize }
		/// </code>
		/// </example>
		public static async Task<CursorPage<T>> CursorPageAsync<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			return await TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.CursorPage, typeof(T), request), async _ =>
			{
				var query = QueryShaperPipeline.For(shaper).ForCursor(source, request, PrimaryKeyOrder.For(source));
				return query.ToPage(await DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), () => query.Rows.ToListAsync(cancellationToken), typeof(T)).ConfigureAwait(false));
			}, r => r.Items.Count).ConfigureAwait(false);
		}

		/// <summary>
		/// Applies a request as <see cref="CursorPageAsync{T}"/> does, primary key included, then the registered map,
		/// and reads its page asynchronously. The order values are read next to the mapped rows, so they needn't be in them.
		/// </summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="request">The request.</param>
		/// <param name="cancellationToken">Cancels the query.</param>
		/// <returns>The page, with the cursor of the next one.</returns>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.after</c>.</exception>
		/// <exception cref="InvalidOperationException">No primary key is found and no default order is configured, or no map is registered for the pair.</exception>
		public static async Task<CursorPage<TOut>> CursorPageAsync<TIn, TOut>(this IQueryShaper shaper, IQueryable<TIn> source, QueryRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			return await TracedRead.RunAsync(() => QueryTelemetry.Start(shaper, QueryReadKind.CursorPage, typeof(TIn), request), async _ =>
			{
				var query = QueryShaperPipeline.For(shaper).ForCursor<TIn, TOut>(source, request, PrimaryKeyOrder.For(source));
				return query.ToPage(await DataErrorGuard.Guard(shaper, error => DataErrorHint.Hint(request, error), () => DataErrorHint.MixedDates(request), () => query.Rows.ToListAsync(cancellationToken), typeof(TIn)).ConfigureAwait(false));
			}, r => r.Items.Count).ConfigureAwait(false);
		}

		private static PageRequest ResolvePage(IQueryShaper shaper, QueryRequest request) => ResolvePage(() => QueryShaperPipeline.For(shaper).ResolvePage(request.Page));

		private static PageRequest ResolvePage(Func<PageRequest> resolve)
		{
			try
			{
				return resolve();
			}
			catch (QueryRequestException ex)
			{
				throw ex.Within("page");
			}
		}
	}
}
