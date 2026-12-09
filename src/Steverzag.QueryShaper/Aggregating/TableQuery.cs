using System.Text.Json.Serialization;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A table request applied to a query: its columns, and the ordered query that reads one array of values per row or
	/// group. The page isn't applied; <c>Table</c> and <c>TableAsync</c> read it.
	/// </summary>
	public sealed class TableQuery
	{
		/// <summary>Creates a table query.</summary>
		/// <param name="columns">The columns, the keys first.</param>
		/// <param name="rows">The rows, with one value per column in the same order.</param>
		/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
		public TableQuery(IReadOnlyList<TableColumn> columns, IQueryable<object?[]> rows)
			: this(columns, rows, null)
		{
		}

		internal TableQuery(IReadOnlyList<TableColumn> columns, IQueryable<object?[]> rows, InMemoryTable? inMemory)
		{
			ArgumentNullException.ThrowIfNull(columns);
			ArgumentNullException.ThrowIfNull(rows);
			Columns = [.. columns];
			_rows = rows;
			_inMemory = inMemory;
		}

		private readonly IQueryable<object?[]> _rows;
		private readonly InMemoryTable? _inMemory;

		internal TableQuery WithColumns(IReadOnlyList<TableColumn> columns) => new(columns, _rows, _inMemory);

		internal TableQuery ForInMemoryRead() => new(Columns, _rows.Provider.CreateQuery<object?[]>(
			CheckedCasts.Wrap(OrdinalText.Instance.Visit(_rows.Expression), Columns, exactColumns: _inMemory is null)), _inMemory);

		/// <summary>The columns, the keys first.</summary>
		public IReadOnlyList<TableColumn> Columns { get; }

		/// <summary>The rows, ordered, with one value per column.</summary>
		/// <exception cref="NotSupportedException">
		/// A column is computed after the rows are read, such as one that uses <c>Previous</c>, or is filled in after reading,
		/// such as a date literal (<c>DateOnly("2026-01-01")</c>), so the query can't hold its values. Read the table with
		/// <c>Table</c>, <c>TableAsync</c> or <see cref="ForPage"/>.
		/// </exception>
		public IQueryable<object?[]> Rows => _inMemory is null
			? _rows
			: throw new NotSupportedException(
				"A column of this table is computed or filled in after the rows are read, so its rows can't be read as a query. Read it with Table, TableAsync or ForPage.");

		/// <summary>
		/// What to read for one page: the rows to count, the rows to read, and how to build the page from them. The paging
		/// readers (<c>Table</c>, and <c>TableAsync</c> in the EF Core add-on) use it; a reader for another provider does too.
		/// </summary>
		/// <remarks>
		/// When a column reads neighbor rows (<c>Previous(n)</c>, <c>Next(n)</c>), <see cref="TablePageQuery.Rows"/> also
		/// reads the rows around the page that those columns need, and <see cref="TablePageQuery.ToPage"/> computes the
		/// columns and keeps the page's rows.
		/// </remarks>
		/// <param name="page">The page. Its size must be set; <see cref="Extensibility.IQueryShaperPipeline.ResolvePage"/> fills in the default.</param>
		/// <returns>What to read.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="page"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException">The page has no size.</exception>
		/// <exception cref="ArgumentOutOfRangeException">The page's index or size is below 1.</exception>
		/// <example>
		/// <code>
		/// var read = table.ForPage(page);
		/// var total = await read.Count.CountAsync(ct);
		/// var rows = await read.Rows.ToListAsync(ct);
		/// return read.ToPage(rows, total);
		/// </code>
		/// </example>
		public TablePageQuery ForPage(PageRequest page)
		{
			ArgumentNullException.ThrowIfNull(page);
			var size = PaginationGuard.RequireSize(page);
			PaginationGuard.ValidatePage(page.Index, size);

			if (!PaginationGuard.TryGetSkip(page.Index, size, out var skip))
			{
				return new TablePageQuery(this, _rows, _rows.Take(0), page.Index, size, 0, _inMemory);
			}
			var from = Math.Max(0, skip - (_inMemory?.Before ?? 0));
			var lead = skip - from;
			var take = size + lead + (_inMemory?.After ?? 0);
			var window = from == 0 ? _rows.Take(take) : _rows.Skip(from).Take(take);
			return new TablePageQuery(this, _rows, window, page.Index, size, lead, _inMemory);
		}
	}

	/// <summary>
	/// What to read for one page of a table, as <see cref="TableQuery.ForPage"/> returns it: count <see cref="Count"/>,
	/// read <see cref="Rows"/>, and pass both to <see cref="ToPage"/>.
	/// </summary>
	public sealed class TablePageQuery
	{
		private readonly TableQuery _table;
		private readonly int _pageIndex;
		private readonly int _pageSize;
		private readonly int _lead;
		private readonly InMemoryTable? _inMemory;

		internal TablePageQuery(TableQuery table, IQueryable<object?[]> count, IQueryable<object?[]> rows, int pageIndex, int pageSize, int lead, InMemoryTable? inMemory)
		{
			_table = table;
			Count = count;
			Rows = rows;
			_pageIndex = pageIndex;
			_pageSize = pageSize;
			_lead = lead;
			_inMemory = inMemory;
		}

		/// <summary>The rows to count for the page's totals: all of them, unpaged.</summary>
		public IQueryable<object?[]> Count { get; }

		/// <summary>
		/// The rows to read: the page, and around it the rows a column that reads neighbor rows needs. Without such a
		/// column, just the page.
		/// </summary>
		public IQueryable<object?[]> Rows { get; }

		/// <summary>Builds the page from what was read.</summary>
		/// <param name="rows">All of <see cref="Rows"/>, as read.</param>
		/// <param name="totalCount">The count of <see cref="Count"/>.</param>
		/// <returns>The page, with one value per column of the table.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentOutOfRangeException"><paramref name="totalCount"/> is negative.</exception>
		public TablePage ToPage(IReadOnlyList<object?[]> rows, int totalCount)
		{
			ArgumentNullException.ThrowIfNull(rows);
			ArgumentOutOfRangeException.ThrowIfNegative(totalCount);

			IEnumerable<object?[]> items;
			if (_inMemory is null)
			{
				items = rows.Take(_pageSize);
			}
			else
			{
				var read = rows as object?[][] ?? [.. rows];
				var end = Math.Min(read.Length, _lead + _pageSize);
				items = [.. Enumerable.Range(_lead, Math.Max(0, end - _lead)).Select(i => _inMemory.Compute(read, i))];
			}
			return new TablePage(_table.Columns, new PaginatedList<object?[]>(items, totalCount, _pageIndex, _pageSize));
		}
	}

	/// <summary>What a column of a table holds.</summary>
	[JsonConverter(typeof(Serialization.NameOnlyEnumConverter<TableColumnKind>))]
	public enum TableColumnKind
	{
		/// <summary>A value read on each row, in a table without keys.</summary>
		Value,
		/// <summary>A value the rows are grouped by.</summary>
		Key,
		/// <summary>A value computed over a group's rows.</summary>
		Aggregate
	}

	/// <summary>One column of a table.</summary>
	/// <param name="Selector">The selector text, as the request gave it.</param>
	/// <param name="Kind">Whether it's a per-row value, a key or an aggregate.</param>
	/// <param name="Type">The type of the column's values.</param>
	public sealed record TableColumn(string Selector, TableColumnKind Kind, [property: JsonIgnore] Type Type)
	{
		/// <summary>The type's name as C# writes it, such as <c>decimal?</c>; written to JSON instead of <see cref="Type"/>.</summary>
		public string TypeName => TypeDisplay.Name(Type);
	}

	/// <summary>
	/// One page of a table: the columns once, then one array of values per row or group, with the counts a client needs
	/// to page through the rest.
	/// </summary>
	public sealed class TablePage
	{
		/// <summary>Creates a page from the columns and a page of rows already read.</summary>
		/// <param name="columns">The columns.</param>
		/// <param name="rows">The page of rows.</param>
		/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
		public TablePage(IReadOnlyList<TableColumn> columns, PaginatedList<object?[]> rows)
		{
			ArgumentNullException.ThrowIfNull(columns);
			ArgumentNullException.ThrowIfNull(rows);
			Columns = [.. columns];
			Rows = rows;
			PageIndex = rows.PageIndex;
			PageSize = rows.PageSize;
			TotalCount = rows.TotalCount;
			TotalPages = rows.TotalPages;
		}

		/// <summary>The columns, the keys first.</summary>
		public IReadOnlyList<TableColumn> Columns { get; }

		/// <summary>The page's rows, with one value per column in the order of <see cref="Columns"/>.</summary>
		public IReadOnlyList<object?[]> Rows { get; }

		/// <summary>The requested page, 1-based.</summary>
		public int PageIndex { get; }

		/// <summary>The requested page size.</summary>
		public int PageSize { get; }

		/// <summary>The number of rows, or of groups after the filters on the groups.</summary>
		public int TotalCount { get; }

		/// <summary>The number of pages, or 0 when there are no rows.</summary>
		public int TotalPages { get; }
	}
}
