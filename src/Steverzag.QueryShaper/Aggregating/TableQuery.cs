using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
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
			_rows = ClockOnce.Read(rows);
			_inMemory = inMemory;
		}

		private readonly IQueryable<object?[]> _rows;
		private readonly InMemoryTable? _inMemory;

		internal TableQuery WithColumns(IReadOnlyList<TableColumn> columns) => new(columns, _rows, _inMemory);

		internal int? NeighborColumn => _inMemory?.NeighborColumns.Count > 0 ? _inMemory.NeighborColumns[0] : null;

		internal TableQuery ForInMemoryRead() => new(Columns, _rows.Provider.CreateQuery<object?[]>(
			CheckedValues.Wrap(OrdinalText.Instance.Visit(_rows.Expression), Columns, _inMemory?.HiddenPaths)), _inMemory);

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
		/// var rows = await read.Rows.ToListAsync(ct);
		/// return read.TryToPage(rows, out var result) ? result : read.ToPage(rows, await read.Count.CountAsync(ct));
		/// </code>
		/// </example>
		public TablePageQuery ForPage(PageRequest page)
		{
			ArgumentNullException.ThrowIfNull(page);
			var size = PaginationGuard.RequireSize(page);
			PaginationGuard.ValidatePage(page.Index, size);

			if (!PaginationGuard.TryGetSkip(page.Index, size, out var skip))
			{
				return new TablePageQuery(this, Countable(_rows), _rows.Take(0), page, PageWindow.Unreachable, 0, _inMemory);
			}
			var from = Math.Max(0, skip - (_inMemory?.Before ?? 0));
			var lead = skip - from;
			// With no count, at least one row after the page is read, which says whether a page follows.
			var after = Math.Max(_inMemory?.After ?? 0, page.CountMode == CountMode.None ? 1 : 0);
			var window = new PageWindow(from, (int)Math.Min(int.MaxValue, (long)size + lead + after));
			var rows = from == 0 ? _rows.Take(window.Take) : _rows.Skip(from).Take(window.Take);
			return new TablePageQuery(this, Countable(_rows), rows, page, window, lead, _inMemory);
		}

		private static IQueryable<object?[]> Countable(IQueryable<object?[]> rows)
		{
			if (rows.Expression is not MethodCallExpression { Method: { Name: nameof(Queryable.Select) } select } call
				|| select.DeclaringType != typeof(Queryable) || call.Arguments[1] is not UnaryExpression { Operand: LambdaExpression { Parameters.Count: 1 } })
			{
				return rows;
			}

			var source = call.Arguments[0];
			while (source is MethodCallExpression order && order.Method.DeclaringType == typeof(Queryable)
				&& order.Method.Name is nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending) or nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending))
			{
				source = order.Arguments[0];
			}

			var element = select.GetGenericArguments()[0];
			var nothing = Expression.Lambda(Expression.Constant(null, typeof(object?[])), Expression.Parameter(element, "x"));
			return rows.Provider.CreateQuery<object?[]>(Expression.Call(typeof(Queryable), nameof(Queryable.Select), [element, typeof(object?[])], source, Expression.Quote(nothing)));
		}
	}

	/// <summary>
	/// What to read for one page of a table, as <see cref="TableQuery.ForPage"/> returns it: read <see cref="Rows"/> and pass them to
	/// <see cref="TryToPage"/>; if it returns <see langword="false"/>, count <see cref="Count"/> and pass both to <see cref="ToPage"/>.
	/// </summary>
	public sealed class TablePageQuery
	{
		private readonly TableQuery _table;
		private readonly int _pageIndex;
		private readonly int _pageSize;
		private readonly CountMode _countMode;
		private readonly PageWindow _window;
		private readonly int _lead;
		private readonly InMemoryTable? _inMemory;

		internal TablePageQuery(TableQuery table, IQueryable<object?[]> count, IQueryable<object?[]> rows, PageRequest page, PageWindow window, int lead, InMemoryTable? inMemory)
		{
			_table = table;
			Count = count;
			Rows = rows;
			_pageIndex = page.Index;
			_pageSize = PaginationGuard.RequireSize(page);
			_countMode = page.CountMode;
			_window = window;
			_lead = lead;
			_inMemory = inMemory;
		}

		/// <summary>The rows to count for the page's totals: all of them, unpaged.</summary>
		public IQueryable<object?[]> Count { get; }

		/// <summary>
		/// The rows to read: the page, and around it the rows a column that reads neighbor rows needs. With
		/// <see cref="CountMode.None"/>, also the row after the page, if there is one.
		/// </summary>
		public IQueryable<object?[]> Rows { get; }

		/// <summary>
		/// Builds the page from its rows alone, when it needs no count: the rows that came back give the total, since they end
		/// before the page does, or the request asked for no count (<see cref="CountMode.None"/>).
		/// </summary>
		/// <param name="rows">All of <see cref="Rows"/>, as read.</param>
		/// <param name="page">The page, or <see langword="null"/> when the rows have to be counted.</param>
		/// <returns>Whether the page was built. If not, count <see cref="Count"/> and call <see cref="ToPage"/>.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
		public bool TryToPage(IReadOnlyList<object?[]> rows, [NotNullWhen(true)] out TablePage? page)
		{
			ArgumentNullException.ThrowIfNull(rows);
			var total = _window.Total(rows.Count);
			page = total is null && _countMode != CountMode.None ? null : Build(rows, total ?? _window.AtLeast(rows.Count), total is not null);
			return page is not null;
		}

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
			return Build(rows, totalCount, hasExactCount: true);
		}

		private TablePage Build(IReadOnlyList<object?[]> rows, int totalCount, bool hasExactCount)
		{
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
			return new TablePage(_table.Columns, new Page<object?[]>(items, totalCount, _pageIndex, _pageSize, hasExactCount));
		}
	}
}
