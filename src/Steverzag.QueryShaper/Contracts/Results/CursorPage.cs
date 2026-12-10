namespace Steverzag.QueryShaper
{
	/// <summary>
	/// One page of a query read by cursor: the rows, and the cursor that reads the rows after them. It has no total count,
	/// since not counting the rows is part of what cursor paging saves.
	/// </summary>
	/// <remarks>System.Text.Json writes it as an object with <c>items</c>, <c>nextCursor</c>, <c>hasMore</c> and <c>pageSize</c>.</remarks>
	/// <typeparam name="T">The row type.</typeparam>
	public sealed class CursorPage<T>
	{
		/// <summary>Creates a page from rows already read.</summary>
		/// <param name="items">The page's rows.</param>
		/// <param name="nextCursor">The cursor of the last row, or <see langword="null"/> when no rows follow.</param>
		/// <param name="pageSize">The page size.</param>
		/// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is below 1.</exception>
		public CursorPage(IEnumerable<T> items, string? nextCursor, int pageSize)
		{
			ArgumentNullException.ThrowIfNull(items);
			ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
			Items = [.. items];
			NextCursor = nextCursor;
			PageSize = pageSize;
		}

		/// <summary>The page's rows, at most <see cref="PageSize"/>.</summary>
		public IReadOnlyList<T> Items { get; }

		/// <summary>
		/// What to send as <c>page.after</c> for the next page, or <see langword="null"/> when this is the last one. It's
		/// opaque: a client sends it back as it came.
		/// </summary>
		public string? NextCursor { get; }

		/// <summary>Whether more rows follow this page.</summary>
		public bool HasMore => NextCursor is not null;

		/// <summary>The requested page size.</summary>
		public int PageSize { get; }
	}
}
