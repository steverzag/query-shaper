namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A table request applied for cursor paging, as <see cref="IQueryShaper.QueryCursorTable{T}"/> returns it: read
	/// <see cref="Rows"/> and pass them to <see cref="ToPage"/>.
	/// </summary>
	public sealed class CursorTableQuery
	{
		private readonly int _valueCount;
		private readonly Func<IReadOnlyList<object?>, string> _encode;
		private readonly InMemoryTable? _inMemory;

		internal CursorTableQuery WithColumns(IReadOnlyList<TableColumn> columns) => new(columns, Rows, PageSize, _valueCount, _encode, _inMemory);

		internal CursorTableQuery(IReadOnlyList<TableColumn> columns, IQueryable<object?[]> rows, int pageSize, int valueCount,
			Func<IReadOnlyList<object?>, string> encode, InMemoryTable? inMemory)
		{
			Columns = [.. columns];
			Rows = ClockOnce.Read(rows);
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
		public CursorTablePage ToPage(IReadOnlyList<object?[]> rows)
		{
			ArgumentNullException.ThrowIfNull(rows);
			var hasMore = rows.Count > PageSize;
			var page = (hasMore ? rows.Take(PageSize) : rows).Select(r => r[.._valueCount]).ToArray();
			var items = _inMemory is null ? page : [.. Enumerable.Range(0, page.Length).Select(i => _inMemory.Compute(page, i))];
			var next = hasMore ? _encode(rows[PageSize - 1][_valueCount..]) : null;
			return new CursorTablePage(Columns, items, next, PageSize);
		}
	}
}
