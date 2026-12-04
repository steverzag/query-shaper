using System.Text.Json.Serialization;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A grouped request applied to a query: its columns, and the ordered query that reads one row per group. The page
	/// isn't applied; <c>ApplyGroupedPaged</c> and <c>ApplyGroupedPagedAsync</c> read it.
	/// </summary>
	[Obsolete("Use TableQuery, which IQueryShaper.QueryTable returns. See the upgrade notes in the CHANGELOG.")]
	public sealed class GroupedQuery
	{
		/// <summary>Creates a grouped query.</summary>
		/// <param name="columns">The columns, the keys first, then the aggregates.</param>
		/// <param name="rows">The rows, one per group, with one value per column in the same order.</param>
		/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
		public GroupedQuery(IReadOnlyList<GroupColumn> columns, IQueryable<object?[]> rows)
		{
			ArgumentNullException.ThrowIfNull(columns);
			ArgumentNullException.ThrowIfNull(rows);
			Columns = [.. columns];
			Rows = rows;
		}

		/// <summary>The columns, the keys first, then the aggregates.</summary>
		public IReadOnlyList<GroupColumn> Columns { get; }

		/// <summary>The rows, one per group, ordered, with one value per column.</summary>
		public IQueryable<object?[]> Rows { get; }
	}

	/// <summary>Whether a column of a grouped result is a key or an aggregate.</summary>
	[JsonConverter(typeof(Serialization.NameOnlyEnumConverter<GroupColumnKind>))]
	[Obsolete("Use TableColumnKind. See the upgrade notes in the CHANGELOG.")]
	public enum GroupColumnKind
	{
		/// <summary>A value the rows are grouped by.</summary>
		Key,
		/// <summary>A value computed over a group's rows.</summary>
		Aggregate
	}

	/// <summary>One column of a grouped result.</summary>
	/// <param name="Selector">The selector text, as the request gave it.</param>
	/// <param name="Kind">Whether it's a key or an aggregate.</param>
	/// <param name="Type">The type of the column's values.</param>
	[Obsolete("Use TableColumn. See the upgrade notes in the CHANGELOG.")]
	public sealed record GroupColumn(string Selector, GroupColumnKind Kind, [property: JsonIgnore] Type Type)
	{
		/// <summary>The type's name as C# writes it, such as <c>decimal?</c>; written to JSON instead of <see cref="Type"/>.</summary>
		public string TypeName => TypeDisplay.Name(Type);
	}

	/// <summary>
	/// One page of a grouped result: the columns once, then one row per group as an array of values, with the counts a
	/// client needs to page through the rest.
	/// </summary>
	[Obsolete("Use TablePage, which Table returns. See the upgrade notes in the CHANGELOG.")]
	public sealed class GroupedPage
	{
		/// <summary>Creates a page from the columns and a page of rows already read.</summary>
		/// <param name="columns">The columns.</param>
		/// <param name="rows">The page of rows.</param>
		/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
		public GroupedPage(IReadOnlyList<GroupColumn> columns, PaginatedList<object?[]> rows)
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

		/// <summary>The columns, the keys first, then the aggregates.</summary>
		public IReadOnlyList<GroupColumn> Columns { get; }

		/// <summary>The page's rows, one per group, with one value per column in the order of <see cref="Columns"/>.</summary>
		public IReadOnlyList<object?[]> Rows { get; }

		/// <summary>The requested page, 1-based.</summary>
		public int PageIndex { get; }

		/// <summary>The requested page size.</summary>
		public int PageSize { get; }

		/// <summary>The number of groups, after the filters on the groups.</summary>
		public int TotalCount { get; }

		/// <summary>The number of pages, or 0 when there are no groups.</summary>
		public int TotalPages { get; }
	}
}
