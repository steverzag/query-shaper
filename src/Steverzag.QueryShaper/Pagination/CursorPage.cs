namespace Steverzag.QueryShaper.Pagination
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

	/// <summary>
	/// A request applied for cursor paging, before it's read: <see cref="Rows"/> reads one row more than the page holds,
	/// and <see cref="ToPage"/> builds the page from what it read.
	/// </summary>
	/// <remarks>
	/// What <see cref="IQueryShaper.ApplyForCursor{T}"/> returns. <c>ApplyCursorPaged</c> reads <see cref="Rows"/> with
	/// <c>ToList</c>, the EF add-on's <c>ApplyCursorPagedAsync</c> with <c>ToListAsync</c>.
	/// </remarks>
	/// <typeparam name="T">The row type.</typeparam>
	public sealed class CursorQuery<T>
	{
		private readonly Func<IReadOnlyList<object?>, string> _encode;

		internal CursorQuery(IQueryable<CursorRow<T>> rows, int pageSize, Func<IReadOnlyList<object?>, string> encode)
		{
			Rows = rows;
			PageSize = pageSize;
			_encode = encode;
		}

		/// <summary>The rows after the cursor, in order, each with its order values: at most one more than <see cref="PageSize"/>.</summary>
		public IQueryable<CursorRow<T>> Rows { get; }

		/// <summary>The page size.</summary>
		public int PageSize { get; }

		/// <summary>Builds the page from the rows <see cref="Rows"/> read.</summary>
		/// <param name="rows">The rows read.</param>
		/// <returns>The page: up to <see cref="PageSize"/> rows, and a cursor when more were read.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
		public CursorPage<T> ToPage(IReadOnlyList<CursorRow<T>> rows)
		{
			ArgumentNullException.ThrowIfNull(rows);
			var hasMore = rows.Count > PageSize;
			var items = hasMore ? rows.Take(PageSize) : rows;
			var next = hasMore ? _encode(rows[PageSize - 1].Keys) : null;
			return new CursorPage<T>(items.Select(r => r.Item), next, PageSize);
		}
	}

	/// <summary>A row read for cursor paging, with the values it's ordered by. Only <see cref="CursorQuery{T}"/> builds and reads it.</summary>
	/// <typeparam name="T">The row type.</typeparam>
	public sealed class CursorRow<T>
	{
		/// <summary>The row.</summary>
		public T Item { get; init; } = default!;

		/// <summary>The row's order values, one per order key.</summary>
		public IReadOnlyList<object?> Keys { get; init; } = [];
	}
}
