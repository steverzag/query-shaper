namespace Steverzag.QueryShaper
{
	/// <summary>One page of a table read by cursor: the columns once, then one array of values per row.</summary>
	public sealed class CursorTablePage
	{
		/// <summary>Creates a page.</summary>
		/// <param name="columns">The columns.</param>
		/// <param name="rows">The page of rows, with one value per column.</param>
		/// <param name="nextCursor">The cursor of the next page, or <see langword="null"/> on the last one.</param>
		/// <param name="pageSize">The page size.</param>
		/// <exception cref="ArgumentNullException"><paramref name="columns"/> or <paramref name="rows"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is below 1.</exception>
		public CursorTablePage(IReadOnlyList<TableColumn> columns, IEnumerable<object?[]> rows, string? nextCursor, int pageSize)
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
