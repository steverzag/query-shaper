using System.Diagnostics.CodeAnalysis;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A client's grouped request: search and filters on the rows, the keys to group by, the aggregates to compute per
	/// group, filters on those aggregates, an order and a page. It binds from JSON with no setup, and
	/// <see cref="IQueryShaper.ApplyGrouped{T}"/> applies it.
	/// </summary>
	/// <remarks>
	/// <see cref="Search"/>, <see cref="Filters"/> and <see cref="GroupBy"/> name the source type's properties.
	/// <see cref="Aggregates"/> and <see cref="Having"/> are read on a group's rows, such as <c>Count()</c> or
	/// <c>Sum(Quantity * UnitPrice)</c>. See "Grouped requests" in <c>docs/query-shaper.md</c>.
	/// </remarks>
	/// <example>
	/// <code>
	/// {
	///   "filters":    [{ "field": "Order.Status", "condition": "Equals", "value": "Delivered" }],
	///   "groupBy":    ["Product.Vendor.Name"],
	///   "aggregates": ["Sum(Quantity * UnitPrice)", "Count"],
	///   "having":     [{ "field": "Count", "condition": "GreaterThan", "value": 5 }],
	///   "order":      [{ "column": 1, "direction": "Descending" }],
	///   "page":       { "index": 1, "size": 10 }
	/// }
	/// </code>
	/// </example>
	[Obsolete("Use TableRequest with IQueryShaper.QueryTable: 'aggregates' becomes 'columns'. See the upgrade notes in the CHANGELOG.")]
	public sealed record GroupRequest
	{
		private readonly IReadOnlyList<FilterNode> _filters = [];
		private readonly IReadOnlyList<string> _groupBy = [];
		private readonly IReadOnlyList<string> _aggregates = [];
		private readonly IReadOnlyList<FilterNode> _having = [];
		private readonly IReadOnlyList<GroupOrder> _order = [];

		/// <summary>The text to search the rows for, with the search configured for the type, or <see langword="null"/> for no search.</summary>
		public string? Search { get; init; }

		/// <summary>The filters on the rows, applied before grouping. Empty by default; <see langword="null"/> is read as empty.</summary>
		public IReadOnlyList<FilterNode> Filters
		{
			get => _filters;
			init => _filters = value ?? [];
		}

		/// <summary>The selectors to group by, one value per row each, such as <c>Category.Name</c>. At least one is needed.</summary>
		public IReadOnlyList<string> GroupBy
		{
			get => _groupBy;
			init => _groupBy = value ?? [];
		}

		/// <summary>The aggregates to compute for each group, such as <c>Count()</c> or <c>Price|Average()</c>. Empty by default.</summary>
		public IReadOnlyList<string> Aggregates
		{
			get => _aggregates;
			init => _aggregates = value ?? [];
		}

		/// <summary>
		/// The filters on the groups, applied after grouping, with fields read on a group's rows, such as
		/// <c>Count()</c>. A key can't be filtered here; filter it in <see cref="Filters"/>. Empty by default.
		/// </summary>
		public IReadOnlyList<FilterNode> Having
		{
			get => _having;
			init => _having = value ?? [];
		}

		/// <summary>
		/// The orders, the first as the primary sort, by column: the keys first, then the aggregates. The keys not ordered
		/// already break ties, ascending. Empty by default, which orders by the keys.
		/// </summary>
		public IReadOnlyList<GroupOrder> Order
		{
			get => _order;
			init => _order = value ?? [];
		}

		/// <summary>The page, or <see langword="null"/> for page 1 at the default size.</summary>
		public PageRequest? Page { get; init; }
	}

	/// <summary>One order of a <see cref="GroupRequest"/>: a column and a direction.</summary>
	[Obsolete("Use TableOrder with a TableRequest. See the upgrade notes in the CHANGELOG.")]
	public sealed record GroupOrder
	{
		/// <summary>Creates an order; set <see cref="Column"/>.</summary>
		public GroupOrder() { }

		/// <summary>Creates an order on a column.</summary>
		/// <param name="column">The 0-based column: the keys first, then the aggregates.</param>
		/// <param name="direction">The direction. Ascending by default.</param>
		[SetsRequiredMembers]
		public GroupOrder(int column, OrderDirection direction = OrderDirection.Ascending)
		{
			Column = column;
			Direction = direction;
		}

		/// <summary>The 0-based column to order by: the keys first, then the aggregates.</summary>
		public required int Column { get; init; }

		/// <summary>The direction. Ascending by default.</summary>
		public OrderDirection Direction { get; init; }
	}
}
