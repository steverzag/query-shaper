using System.Diagnostics.CodeAnalysis;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A client's table request, for reports built in a UI: search and filters on the rows, optional keys to group by,
	/// the columns, filters on the groups, an order by column and a page. It binds from JSON with no setup, and
	/// <see cref="IQueryShaper.QueryTable{T}"/> applies it.
	/// </summary>
	/// <remarks>
	/// Without <see cref="GroupBy"/>, each column is read on one row, such as <c>Product.Name</c> or
	/// <c>Quantity / :total * 100</c>. With it, the keys are the first columns and each column is read on a group's rows,
	/// such as <c>Count()</c> or <c>Sum(Quantity * UnitPrice)</c>. The result has the same shape either way: the columns
	/// once, then one array of values per row. See "Tables" in <c>docs/query-shaper.md</c>.
	/// </remarks>
	/// <example>
	/// <code>
	/// {
	///   "let":     { "total": "Sum(Quantity)" },
	///   "filters": [{ "field": "Order.Status", "condition": "Equals", "value": "Delivered" }],
	///   "columns": ["Product.Name", "Quantity", "Quantity * 100.0 / :total"],
	///   "order":   [{ "column": 2, "direction": "Descending" }],
	///   "page":    { "index": 1, "size": 20 }
	/// }
	/// </code>
	/// </example>
	public sealed record TableRequest
	{
		private static readonly IReadOnlyDictionary<string, QueryVariable> EmptyLet = new Dictionary<string, QueryVariable>();

		private readonly IReadOnlyList<FilterNode> _filters = [];
		private readonly IReadOnlyList<string> _groupBy = [];
		private readonly IReadOnlyList<string> _columns = [];
		private readonly IReadOnlyList<FilterNode> _having = [];
		private readonly IReadOnlyList<TableOrder> _order = [];
		private readonly IReadOnlyDictionary<string, QueryVariable> _let = EmptyLet;

		/// <summary>
		/// The name of a source the server registered with <c>AddSource</c>, to read the rows from, or
		/// <see langword="null"/> when the endpoint passes the source. Only an endpoint that calls the overloads without a
		/// source, on a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>, accepts it.
		/// </summary>
		public string? Source { get; init; }

		/// <summary>
		/// The branches of a union of named sources, appended into the rows the rest of the request runs on, or
		/// <see langword="null"/> for none. Each branch fills the same columns, by alias, which the other parts use like
		/// properties. Not with <see cref="Source"/>. See "Unions" in <c>docs/query-shaper.md</c>.
		/// </summary>
		public IReadOnlyList<UnionBranch>? Union { get; init; }

		/// <summary>The text to search the rows for, with the search configured for the type, or <see langword="null"/> for no search.</summary>
		public string? Search { get; init; }

		/// <summary>The filters on the rows, applied before grouping. Empty by default; <see langword="null"/> is read as empty.</summary>
		public IReadOnlyList<FilterNode> Filters
		{
			get => _filters;
			init => _filters = value ?? [];
		}

		/// <summary>
		/// The request's variables, by name, which its other selectors use as <c>:name</c>, as in
		/// <see cref="QueryRequest.Let"/>. Empty by default; <see langword="null"/> is read as empty.
		/// </summary>
		public IReadOnlyDictionary<string, QueryVariable> Let
		{
			get => _let;
			init => _let = value ?? EmptyLet;
		}

		/// <summary>
		/// The selectors to group by, one value per row each, such as <c>Category.Name</c>. Empty by default, which gives one
		/// table row per source row.
		/// </summary>
		public IReadOnlyList<string> GroupBy
		{
			get => _groupBy;
			init => _groupBy = value ?? [];
		}

		/// <summary>
		/// The columns: read on each row without <see cref="GroupBy"/>, such as <c>Product.Name</c>, and on each group's rows
		/// with it, such as <c>Price|Average()</c>. At least one is needed without <see cref="GroupBy"/>.
		/// </summary>
		public IReadOnlyList<string> Columns
		{
			get => _columns;
			init => _columns = value ?? [];
		}

		/// <summary>
		/// The filters on the groups, applied after grouping, with fields read on a group's rows, such as <c>Count()</c>.
		/// Only with <see cref="GroupBy"/>. Empty by default.
		/// </summary>
		public IReadOnlyList<FilterNode> Having
		{
			get => _having;
			init => _having = value ?? [];
		}

		/// <summary>
		/// The orders, the first as the primary sort, by 0-based column: the keys first, then <see cref="Columns"/>. Empty by
		/// default. With <see cref="GroupBy"/> the keys not ordered break ties; without it the type's default order does.
		/// </summary>
		public IReadOnlyList<TableOrder> Order
		{
			get => _order;
			init => _order = value ?? [];
		}

		/// <summary>The page, or <see langword="null"/> for page 1 at the default size.</summary>
		public PageRequest? Page { get; init; }
	}

	/// <summary>
	/// One branch of a <see cref="TableRequest.Union"/>: a named source, the union's columns filled with selectors on that
	/// source, and filters on its rows.
	/// </summary>
	/// <example>
	/// <code>
	/// { "source": "Leads", "columns": { "Kind": "\"Leads\"", "At": "CreatedAt", "Rep": "RepId" },
	///   "filters": [{ "field": "Status", "condition": "Equals", "value": "Won" }] }
	/// </code>
	/// </example>
	public sealed record UnionBranch
	{
		private static readonly IReadOnlyDictionary<string, string?> NoColumns = new Dictionary<string, string?>();

		private readonly IReadOnlyDictionary<string, string?> _columns = NoColumns;
		private readonly IReadOnlyList<FilterNode> _filters = [];

		/// <summary>The name of a source the server registered with <c>AddSource</c>.</summary>
		public string? Source { get; init; }

		/// <summary>
		/// The union's columns, by alias, each a selector on the source, such as <c>CreatedAt</c> or <c>"Leads"</c>, or
		/// <see langword="null"/> to leave the column empty in this branch. Every branch fills the same aliases.
		/// </summary>
		public IReadOnlyDictionary<string, string?> Columns
		{
			get => _columns;
			init => _columns = value ?? NoColumns;
		}

		/// <summary>The filters on this source's rows, with its own fields, applied before the rows are appended. Empty by default.</summary>
		public IReadOnlyList<FilterNode> Filters
		{
			get => _filters;
			init => _filters = value ?? [];
		}
	}

	/// <summary>One order of a <see cref="TableRequest"/>: a column and a direction.</summary>
	public sealed record TableOrder
	{
		/// <summary>Creates an order; set <see cref="Column"/>.</summary>
		public TableOrder() { }

		/// <summary>Creates an order on a column.</summary>
		/// <param name="column">The 0-based column: the keys first, then the columns.</param>
		/// <param name="direction">The direction. Ascending by default.</param>
		[SetsRequiredMembers]
		public TableOrder(int column, OrderDirection direction = OrderDirection.Ascending)
		{
			Column = column;
			Direction = direction;
		}

		/// <summary>The 0-based column to order by: the keys first, then the columns.</summary>
		public required int Column { get; init; }

		/// <summary>The direction. Ascending by default.</summary>
		public OrderDirection Direction { get; init; }
	}
}
