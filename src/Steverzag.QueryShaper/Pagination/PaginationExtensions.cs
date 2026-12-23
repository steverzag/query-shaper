using System.Diagnostics.CodeAnalysis;
using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>Pages a query.</summary>
	/// <remarks>
	/// For trusted input built in code: these methods have no options and no guard rails. Pass client requests
	/// through <see cref="IQueryShaper"/>, which validates them first.
	/// </remarks>
	public static class PaginationExtensions
	{
		/// <summary>
		/// Reads one page of the query, and counts the query unless the page's rows already give the total. Order the query
		/// first, or the pages aren't deterministic. For EF Core, <c>PaginateAsync</c> in <c>Steverzag.QueryShaper.EntityFrameworkCore</c> does the
		/// same asynchronously.
		/// </summary>
		/// <typeparam name="T">The row type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="pageIndex">The page, 1-based. A page after the last one comes back empty, with the real counts.</param>
		/// <param name="pageSize">The page size.</param>
		/// <returns>The page.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> or <paramref name="pageSize"/> is below 1.</exception>
		public static Page<T> Paginate<T>(this IQueryable<T> source, int pageIndex, int pageSize)
			=> Paginate(source, pageIndex, pageSize, CountMode.Exact, trace: null);

		private static Page<T> Paginate<T>(IQueryable<T> source, int pageIndex, int pageSize, CountMode count, QueryRead? trace)
		{
			ArgumentNullException.ThrowIfNull(source);
			PaginationGuard.ValidatePage(pageIndex, pageSize);

			var window = PageWindow.For(pageIndex, pageSize, count);
			var rows = window.Take > 0 ? source.Skip(window.Skip).Take(window.Take).ToList() : [];
			var total = window.Total(rows.Count);
			if (total is null && count != CountMode.None)
			{
				trace?.Counted();
				total = source.Count();
			}
			return new Page<T>(rows.Take(pageSize), total ?? window.AtLeast(rows.Count), pageIndex, pageSize, total is not null);
		}

		/// <summary>
		/// Reads the requested page of the query, and counts the query unless the page's rows already give the total or
		/// <see cref="PageRequest.CountMode"/> is <see cref="CountMode.None"/>.
		/// </summary>
		/// <typeparam name="T">The row type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="page">The page. Its size must be set; <see cref="Extensibility.IQueryShaperPipeline.ResolvePage"/> fills in the default.</param>
		/// <returns>The page.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="page"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException">The page has no size.</exception>
		/// <exception cref="ArgumentOutOfRangeException">The page's index or size is below 1.</exception>
		public static Page<T> Paginate<T>(this IQueryable<T> source, PageRequest page)
			=> Paginate(source, page, trace: null);

		internal static Page<T> Paginate<T>(this IQueryable<T> source, PageRequest page, QueryRead? trace)
			=> Paginate(source, page?.Index ?? throw new ArgumentNullException(nameof(page)), PaginationGuard.RequireSize(page), page.CountMode, trace);

		/// <summary>
		/// Reads one page of the query by cursor (keyset paging): the rows after <paramref name="after"/> in
		/// <paramref name="order"/>, in one query that reads one row more than the page to know whether more follow. For EF
		/// Core, <c>CursorPaginateAsync</c> in <c>Steverzag.QueryShaper.EntityFrameworkCore</c> does the same asynchronously.
		/// </summary>
		/// <remarks>
		/// The order must end in a unique field, such as the primary key, or rows that tie on every field can be skipped or
		/// repeated between pages: checking that is the caller's part. Empty values sort last, whatever the database's own
		/// rule, so the next page starts where this one ends.
		/// </remarks>
		/// <typeparam name="T">The row type.</typeparam>
		/// <param name="source">The query, not ordered: the order is applied here.</param>
		/// <param name="order">The order, the first as the primary sort, ending in a unique field.</param>
		/// <param name="pageSize">The page size.</param>
		/// <param name="after">The <see cref="CursorPage{T}.NextCursor"/> of the page before, or <see langword="null"/> for the first page.</param>
		/// <returns>The page, with the cursor of the next one when more rows follow.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="order"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException"><paramref name="order"/> is empty, or orders by binary values.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is below 1.</exception>
		/// <exception cref="PropertySelectors.SelectorParseException">A field isn't a valid selector for <typeparamref name="T"/>.</exception>
		/// <exception cref="QueryRequestException"><paramref name="after"/> isn't a cursor this order made; a client sent it, so it's a 400.</exception>
		/// <example>
		/// <code>
		/// var page = db.Orders.Where(o => o.CustomerId == id)
		///     .CursorPaginate([new("PlacedAt", OrderDirection.Descending), new("Id")], 20, after);
		/// </code>
		/// </example>
		[RequiresUnreferencedCode(TrimmingMessages.Unreferenced), RequiresDynamicCode(TrimmingMessages.Dynamic)]
		public static CursorPage<T> CursorPaginate<T>(this IQueryable<T> source, IEnumerable<OrderParameters> order, int pageSize, string? after = null)
		{
			var query = source.ForCursor(order, pageSize, after);
			return query.ToPage(query.Rows.ToList());
		}

		/// <summary>
		/// What to read for one page by cursor, as <see cref="CursorPaginate{T}"/> reads it: read <see cref="CursorQuery{T}.Rows"/>
		/// and pass them to <see cref="CursorQuery{T}.ToPage"/>. A reader for another provider uses it.
		/// </summary>
		/// <typeparam name="T">The row type.</typeparam>
		/// <param name="source">The query, not ordered: the order is applied here.</param>
		/// <param name="order">The order, the first as the primary sort, ending in a unique field.</param>
		/// <param name="pageSize">The page size.</param>
		/// <param name="after">The <see cref="CursorPage{T}.NextCursor"/> of the page before, or <see langword="null"/> for the first page.</param>
		/// <returns>What to read.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="order"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException"><paramref name="order"/> is empty, or orders by binary values.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is below 1.</exception>
		/// <exception cref="PropertySelectors.SelectorParseException">A field isn't a valid selector for <typeparamref name="T"/>.</exception>
		/// <exception cref="QueryRequestException"><paramref name="after"/> isn't a cursor this order made.</exception>
		[RequiresUnreferencedCode(TrimmingMessages.Unreferenced), RequiresDynamicCode(TrimmingMessages.Dynamic)]
		public static CursorQuery<T> ForCursor<T>(this IQueryable<T> source, IEnumerable<OrderParameters> order, int pageSize, string? after = null)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(order);
			ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

			List<OrderParameters<T>> typed = [.. order.Select(o => o as OrderParameters<T> ?? new OrderParameters<T>(o.Field, o.Direction))];
			if (typed.Count == 0)
			{
				throw new ArgumentException("The order can't be empty: it must end in a unique field.", nameof(order));
			}
			var parameter = System.Linq.Expressions.Expression.Parameter(typeof(T), "p");
			foreach (var o in typed)
			{
				if (Keyset<T>.Problem(PropertySelectors.SelectorExpressions.CreateMemberAccess(parameter, o.Field).Type) is { } problem)
				{
					throw new ArgumentException($"'{o.Field}' can't be used to page by cursor: {problem}", nameof(order));
				}
			}

			var keyset = new Keyset<T>(typed, NullsPosition.Last);
			var rows = after is null ? source : source.Where(keyset.After(keyset.Read(after)));
			return CursorQuery<T>.Over(keyset.Sort(rows), keyset, pageSize);
		}
	}
}
