using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>Pages a query asynchronously with EF Core.</summary>
	public static class EntityFrameworkPaginationExtensions
	{
		/// <summary>
		/// Reads one page of the query, and counts the query unless the page's rows already give the total. Order the query
		/// first, or the pages aren't deterministic.
		/// </summary>
		/// <typeparam name="T">The row type.</typeparam>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="pageIndex">The page, 1-based. A page after the last one comes back empty, with the real counts.</param>
		/// <param name="pageSize">The page size.</param>
		/// <param name="cancellationToken">Cancels the queries.</param>
		/// <returns>The page.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> or <paramref name="pageSize"/> is below 1.</exception>
		public static Task<Page<T>> PaginateAsync<T>(this IQueryable<T> source, int pageIndex, int pageSize, CancellationToken cancellationToken = default)
			=> PaginateAsync(source, pageIndex, pageSize, CountMode.Exact, trace: null, cancellationToken);

		private static async Task<Page<T>> PaginateAsync<T>(IQueryable<T> source, int pageIndex, int pageSize, CountMode count, QueryRead? trace, CancellationToken cancellationToken)
		{
			ArgumentNullException.ThrowIfNull(source);
			PaginationGuard.ValidatePage(pageIndex, pageSize);

			var window = PageWindow.For(pageIndex, pageSize, count);
			var rows = window.Take > 0
				? await source.Skip(window.Skip).Take(window.Take).ToListAsync(cancellationToken).ConfigureAwait(false)
				: [];
			var total = window.Total(rows.Count);
			if (total is null && count != CountMode.None)
			{
				trace?.Counted();
				total = await source.CountAsync(cancellationToken).ConfigureAwait(false);
			}
			return new Page<T>(rows.Take(pageSize), total ?? window.AtLeast(rows.Count), pageIndex, pageSize, total is not null);
		}

		/// <summary>
		/// Reads the requested page of the query, and counts the query unless the page's rows already give the total or
		/// <see cref="PageRequest.CountMode"/> is <see cref="CountMode.None"/>.
		/// </summary>
		/// <typeparam name="T">The row type.</typeparam>
		/// <param name="source">The query. It must come from EF Core.</param>
		/// <param name="page">The page. Its size must be set; <see cref="Extensibility.IQueryShaperPipeline.ResolvePage"/> fills in the default.</param>
		/// <param name="cancellationToken">Cancels the queries.</param>
		/// <returns>The page.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="page"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException">The page has no size.</exception>
		/// <exception cref="ArgumentOutOfRangeException">The page's index or size is below 1.</exception>
		public static Task<Page<T>> PaginateAsync<T>(this IQueryable<T> source, PageRequest page, CancellationToken cancellationToken = default)
			=> PaginateAsync(source, page, trace: null, cancellationToken);

		internal static Task<Page<T>> PaginateAsync<T>(this IQueryable<T> source, PageRequest page, QueryRead? trace, CancellationToken cancellationToken)
		{
			ArgumentNullException.ThrowIfNull(page);
			return PaginateAsync(source, page.Index, PaginationGuard.RequireSize(page), page.CountMode, trace, cancellationToken);
		}

		/// <summary>
		/// Reads one page of the query by cursor (keyset paging) in one async query, as <see cref="PaginationExtensions.CursorPaginate{T}"/>
		/// does: the order must end in a unique field, and checking that is the caller's part.
		/// </summary>
		/// <typeparam name="T">The row type.</typeparam>
		/// <param name="source">The query, not ordered: the order is applied here. It must come from EF Core.</param>
		/// <param name="order">The order, the first as the primary sort, ending in a unique field.</param>
		/// <param name="pageSize">The page size.</param>
		/// <param name="after">The <see cref="CursorPage{T}.NextCursor"/> of the page before, or <see langword="null"/> for the first page.</param>
		/// <param name="cancellationToken">Cancels the query.</param>
		/// <returns>The page, with the cursor of the next one when more rows follow.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="order"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException"><paramref name="order"/> is empty, or orders by binary values.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is below 1.</exception>
		/// <exception cref="PropertySelectors.SelectorParseException">A field isn't a valid selector for <typeparamref name="T"/>.</exception>
		/// <exception cref="QueryRequestException"><paramref name="after"/> isn't a cursor this order made; a client sent it, so it's a 400.</exception>
		[RequiresUnreferencedCode(TrimmingMessages.Unreferenced), RequiresDynamicCode(TrimmingMessages.Dynamic)]
		public static async Task<CursorPage<T>> CursorPaginateAsync<T>(this IQueryable<T> source, IEnumerable<OrderParameters> order, int pageSize, string? after = null,
			CancellationToken cancellationToken = default)
		{
			var query = source.ForCursor(order, pageSize, after);
			return query.ToPage(await query.Rows.ToListAsync(cancellationToken).ConfigureAwait(false));
		}
	}
}
