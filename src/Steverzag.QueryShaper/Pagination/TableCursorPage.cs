namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A table request applied for cursor paging, as <see cref="IQueryShaper.QueryCursorTable{T}"/> returns it: read
	/// <see cref="Rows"/> and pass them to <see cref="ToPage"/>.
	/// </summary>
	public sealed class TableCursorQuery
	{
		private readonly int _valueCount;
		private readonly Func<IReadOnlyList<object?>, string> _encode;
		private readonly InMemoryTable? _inMemory;

		internal TableCursorQuery(IReadOnlyList<TableColumn> columns, IQueryable<object?[]> rows, int pageSize, int valueCount,
			Func<IReadOnlyList<object?>, string> encode, InMemoryTable? inMemory)
		{
			Columns = [.. columns];
			Rows = rows;
			PageSize = pageSize;
			_valueCount = valueCount;
			_encode = encode;
			_inMemory = inMemory;
		}

		/// <summary>The columns.</summary>
		public IReadOnlyList<TableColumn> Columns { get; }

		/// <summary>
		/// The rows to read: up to one more than <see cref="PageSize"/>, after the cursor, each with the values the next
		/// cursor is made from after the columns'.
		/// </summary>
		public IQueryable<object?[]> Rows { get; }

		/// <summary>The page size.</summary>
		public int PageSize { get; }

		/// <summary>Builds the page from what was read.</summary>
		/// <param name="rows">All of <see cref="Rows"/>, as read.</param>
		/// <returns>The page, with one value per column, and the cursor of the next page when there is one.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
		public TableCursorPage ToPage(IReadOnlyList<object?[]> rows)
		{
			ArgumentNullException.ThrowIfNull(rows);
			var hasMore = rows.Count > PageSize;
			var page = (hasMore ? rows.Take(PageSize) : rows).Select(r => r[.._valueCount]).ToArray();
			var items = _inMemory is null ? page : [.. Enumerable.Range(0, page.Length).Select(i => _inMemory.Compute(page, i))];
			var next = hasMore ? _encode(rows[PageSize - 1][_valueCount..]) : null;
			return new TableCursorPage(Columns, items, next, PageSize);
		}
	}

	/// <summary>One page of a table read by cursor: the columns once, then one array of values per row.</summary>
	public sealed class TableCursorPage
	{
		/// <summary>Creates a page.</summary>
		/// <param name="columns">The columns.</param>
		/// <param name="rows">The page of rows, with one value per column.</param>
		/// <param name="nextCursor">The cursor of the next page, or <see langword="null"/> on the last one.</param>
		/// <param name="pageSize">The page size.</param>
		/// <exception cref="ArgumentNullException"><paramref name="columns"/> or <paramref name="rows"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is below 1.</exception>
		public TableCursorPage(IReadOnlyList<TableColumn> columns, IEnumerable<object?[]> rows, string? nextCursor, int pageSize)
		{
			ArgumentNullException.ThrowIfNull(columns);
			ArgumentNullException.ThrowIfNull(rows);
			ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
			Columns = [.. columns];
			Rows = [.. rows];
			NextCursor = nextCursor;
			PageSize = pageSize;
		}

		/// <summary>The columns.</summary>
		public IReadOnlyList<TableColumn> Columns { get; }

		/// <summary>The page of rows, with one value per column.</summary>
		public IReadOnlyList<object?[]> Rows { get; }

		/// <summary>The cursor to send as <c>page.after</c> for the next page, or <see langword="null"/> on the last one.</summary>
		public string? NextCursor { get; }

		/// <summary>Whether there's a next page.</summary>
		public bool HasMore => NextCursor is not null;

		/// <summary>The page size.</summary>
		public int PageSize { get; }
	}
}
