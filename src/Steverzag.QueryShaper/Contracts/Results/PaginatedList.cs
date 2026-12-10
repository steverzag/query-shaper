namespace Steverzag.QueryShaper
{
	/// <summary>One page of a query's rows, with the counts a client needs to page through the rest.</summary>
	/// <remarks>
	/// It can't be changed after it's built, so its items always agree with <see cref="TotalCount"/> and
	/// <see cref="TotalPages"/>. System.Text.Json writes it whole, as <c>{ items, pageIndex, pageSize, totalCount, totalPages,
	/// hasPreviousPage, hasNextPage }</c>, so an endpoint can return it as it is.
	/// </remarks>
	/// <typeparam name="T">The row type.</typeparam>
	public sealed class PaginatedList<T>
	{
		/// <summary>The page's rows.</summary>
		public IReadOnlyList<T> Items { get; }

		/// <summary>The requested page, 1-based.</summary>
		public int PageIndex { get; }

		/// <summary>The requested page size. The last page may hold fewer items.</summary>
		public int PageSize { get; }

		/// <summary>The number of rows in the whole source, after any filters.</summary>
		public int TotalCount { get; }

		/// <summary>The number of pages, or 0 for an empty source.</summary>
		public int TotalPages { get; }

		/// <summary>Creates a page from rows already read.</summary>
		/// <param name="items">The page's rows.</param>
		/// <param name="count">The number of rows in the whole source.</param>
		/// <param name="pageIndex">The page, 1-based.</param>
		/// <param name="pageSize">The page size.</param>
		/// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> or <paramref name="pageSize"/> is below 1, or <paramref name="count"/> is negative.</exception>
		public PaginatedList(IEnumerable<T> items, int count, int pageIndex, int pageSize)
		{
			ArgumentNullException.ThrowIfNull(items);
			PaginationGuard.ValidatePage(pageIndex, pageSize);
			ArgumentOutOfRangeException.ThrowIfNegative(count);

			Items = [.. items];
			PageIndex = pageIndex;
			PageSize = pageSize;
			TotalCount = count;
			TotalPages = (int)Math.Ceiling(count / (double)pageSize);
		}

		/// <summary>Whether there is a page before this one.</summary>
		public bool HasPreviousPage => PageIndex > 1;

		/// <summary>Whether there is a page after this one.</summary>
		public bool HasNextPage => PageIndex < TotalPages;
	}
}
