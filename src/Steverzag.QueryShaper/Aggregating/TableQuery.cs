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
		{
			ArgumentNullException.ThrowIfNull(columns);
			ArgumentNullException.ThrowIfNull(rows);
			Columns = [.. columns];
			Rows = rows;
		}

		/// <summary>The columns, the keys first.</summary>
		public IReadOnlyList<TableColumn> Columns { get; }

		/// <summary>The rows, ordered, with one value per column.</summary>
		public IQueryable<object?[]> Rows { get; }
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
