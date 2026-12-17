using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Steverzag.QueryShaper.Serialization;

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
	/// once, then one array of values per row. See <c>docs/query-shaper/guides/report-builder.md</c>.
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
		/// Where the rows come from: a named source with its joins, or a union of named sources; or
		/// <see langword="null"/> when the endpoint passes the source. Only an endpoint that calls the overloads without a
		/// source, on a shaper bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>, accepts it.
		/// </summary>
		public TableDataSource? DataSource { get; init; }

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
		/// The orders, the first as the primary sort, each by 0-based column (the keys first, then <see cref="Columns"/>) or by
		/// a field the columns needn't show. Empty by default. With <see cref="GroupBy"/> the keys not ordered break ties;
		/// without it the type's default order does.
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
	/// Where a <see cref="TableRequest"/>'s rows come from: a named <see cref="Source"/> with its <see cref="Join"/> list, or
	/// a <see cref="Union"/> of named sources, a <see cref="RowSet"/> or a <see cref="Blend"/>. It's also what
	/// <see cref="IQueryShaper.CompleteAsync(TableDataSource, string, bool, IReadOnlyDictionary{string, QueryVariable}?, CancellationToken)"/> and
	/// <see cref="IQueryShaper.DescribeSourceAsync(TableDataSource, string?, int, bool, IReadOnlyDictionary{string, QueryVariable}?, CancellationToken)"/> read.
	/// </summary>
	/// <example>
	/// <code>
	/// { "source": "Contacts", "join": [{ "relation": "Visits", "as": "v" }] }
	/// </code>
	/// </example>
	public sealed record TableDataSource
	{
		private readonly IReadOnlyList<TableJoin> _join = [];

		/// <summary>The name of a source the server registered with <c>AddSource</c>, to read the rows from. Not with <see cref="Union"/>.</summary>
		public string? Source { get; init; }

		/// <summary>
		/// The joins, applied in order to the rows of <see cref="Source"/>: each adds the rows of a relation or navigation, one
		/// row per match, under an alias the request's other parts use as a prefix (<c>v.Page</c>). Not with
		/// <see cref="Union"/> (a branch joins on its own). Empty by default. See "Joins" in <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </summary>
		public IReadOnlyList<TableJoin> Join
		{
			get => _join;
			init => _join = value ?? [];
		}

		/// <summary>
		/// The branches of a union of named sources, appended into the rows the rest of the request runs on, or
		/// <see langword="null"/> for none. Each branch fills the same columns, by alias, which the other parts use like
		/// properties. Not with <see cref="Source"/>. See "Unions" in <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </summary>
		public IReadOnlyList<UnionBranch>? Union { get; init; }

		/// <summary>
		/// The key of a row set the app hands over (<c>AddRowSets</c>), such as an uploaded sheet, to read the rows from, or
		/// <see langword="null"/> for none. The app's resolver gives the key its meaning. Not with <see cref="Source"/> or
		/// <see cref="Union"/>, and with no <see cref="Join"/>. The columns are text, named by the app. See "Row sets" in
		/// <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </summary>
		public string? RowSet { get; init; }

		/// <summary>
		/// The sides of a blend, or <see langword="null"/> for none: each side is read on its own to its final rows, then the
		/// sides are joined in memory on their columns, left to right, and the rest of the request runs on the joined rows,
		/// naming each side's columns as <c>alias.Column</c>. Not with any other kind. See "Blends" in
		/// <c>docs/query-shaper/guides/report-builder.md</c>.
		/// </summary>
		public IReadOnlyList<BlendSide>? Blend { get; init; }
	}

	/// <summary>
	/// One side of a <see cref="TableDataSource.Blend"/>: a data source read as a table of its own, to named columns, and,
	/// from the second side on, how it joins the sides before it.
	/// </summary>
	/// <example>
	/// <code>
	/// { "as": "s", "kind": "full", "on": [["sales.Month", "s.Month"]],
	///   "dataSource": { "rowSet": "upload:spends-2026" },
	///   "columns": { "Month": "Month|ParseDate(\"MMM yyyy\")", "Spend": "Spend|ParseDecimal()" } }
	/// </code>
	/// </example>
	public sealed record BlendSide
	{
		private static readonly IReadOnlyDictionary<string, string?> NoColumns = new Dictionary<string, string?>();

		private readonly IReadOnlyDictionary<string, string?> _columns = NoColumns;
		private readonly IReadOnlyList<FilterNode> _filters = [];
		private readonly IReadOnlyList<string> _groupBy = [];
		private readonly IReadOnlyList<FilterNode> _having = [];
		private readonly IReadOnlyList<IReadOnlyList<string>> _on = [];

		/// <summary>
		/// The side's alias, which the request's other parts write before its columns: <c>s.Spend</c>. A letter or
		/// <c>_</c>, then letters, digits or <c>_</c>; unique in the blend, ignoring case.
		/// </summary>
		public string? As { get; init; }

		/// <summary>Where the side's rows come from: a <c>source</c> with its joins, a <c>union</c> or a <c>rowSet</c>; not a blend.</summary>
		public TableDataSource? DataSource { get; init; }

		/// <summary>
		/// The side's columns, by name, each a selector on its rows, such as <c>Amount</c> or <c>Sum(Amount)</c>. Names are
		/// identifiers, unique ignoring case. With <see cref="GroupBy"/>, the key columns are read on each row and the others
		/// on each group.
		/// </summary>
		public IReadOnlyDictionary<string, string?> Columns
		{
			get => _columns;
			init => _columns = value ?? NoColumns;
		}

		/// <summary>The text to search the side's rows for, with its data source's search, or <see langword="null"/> for none.</summary>
		public string? Search { get; init; }

		/// <summary>The filters on the side's rows, before grouping. Empty by default.</summary>
		public IReadOnlyList<FilterNode> Filters
		{
			get => _filters;
			init => _filters = value ?? [];
		}

		/// <summary>
		/// The names of the <see cref="Columns"/> that are the side's keys: the side has one row per key, and its other columns
		/// are read on each group. Empty by default, for one row per row of the data source.
		/// </summary>
		public IReadOnlyList<string> GroupBy
		{
			get => _groupBy;
			init => _groupBy = value ?? [];
		}

		/// <summary>The filters on the side's groups, with fields read on a group's rows. Only with <see cref="GroupBy"/>. Empty by default.</summary>
		public IReadOnlyList<FilterNode> Having
		{
			get => _having;
			init => _having = value ?? [];
		}

		/// <summary>
		/// What happens to rows with no match, from the second side on: <see cref="JoinKind.Inner"/> (the default) drops them,
		/// <see cref="JoinKind.Left"/> keeps the earlier sides', <see cref="JoinKind.Right"/> this side's,
		/// <see cref="JoinKind.Full"/> both. A side with no match has empty columns.
		/// </summary>
		public JoinKind Kind { get; init; }

		/// <summary>
		/// The join's keys, from the second side on: pairs of an earlier side's column and this side's, such as
		/// <c>["sales.Month", "s.Month"]</c>, all of which must be equal. The columns' types must match (integers of any width
		/// match each other); an empty value never matches.
		/// </summary>
		public IReadOnlyList<IReadOnlyList<string>> On
		{
			get => _on;
			init => _on = value ?? [];
		}

		[JsonExtensionData]
		[JsonInclude]
		internal Dictionary<string, System.Text.Json.JsonElement>? OtherFields { get; init; }
	}

	/// <summary>
	/// One branch of a <see cref="TableDataSource.Union"/>: a named source with its joins, the union's columns filled with
	/// selectors on its rows, and filters on them.
	/// </summary>
	/// <example>
	/// <code>
	/// { "dataSource": { "source": "Leads" }, "columns": { "Kind": "\"Leads\"", "At": "CreatedAt", "Rep": "RepId" },
	///   "filters": [{ "field": "Status", "condition": "Equals", "value": "Won" }] }
	/// </code>
	/// </example>
	public sealed record UnionBranch
	{
		private static readonly IReadOnlyDictionary<string, string?> NoColumns = new Dictionary<string, string?>();

		private readonly IReadOnlyDictionary<string, string?> _columns = NoColumns;
		private readonly IReadOnlyList<FilterNode> _filters = [];

		/// <summary>
		/// Where this branch's rows come from: a named <see cref="TableDataSource.Source"/>, with joins whose aliases are its
		/// own. A branch can't be a union.
		/// </summary>
		public TableDataSource? DataSource { get; init; }

		/// <summary>
		/// The union's columns, by alias, each a selector on the source, such as <c>CreatedAt</c> or <c>"Leads"</c>, or
		/// <see langword="null"/> to leave the column empty in this branch. Every branch fills the same aliases.
		/// </summary>
		public IReadOnlyDictionary<string, string?> Columns
		{
			get => _columns;
			init => _columns = value ?? NoColumns;
		}

		/// <summary>
		/// The filters on this source's rows, with its own fields and its joins' aliases, applied before the rows are
		/// appended. Empty by default.
		/// </summary>
		public IReadOnlyList<FilterNode> Filters
		{
			get => _filters;
			init => _filters = value ?? [];
		}

		[JsonExtensionData]
		[JsonInclude]
		internal Dictionary<string, System.Text.Json.JsonElement>? OtherFields { get; init; }
	}

	/// <summary>
	/// One join of a <see cref="TableDataSource"/>: a relation or navigation to follow, from the source or an earlier alias, and
	/// the alias of the rows it adds.
	/// </summary>
	/// <example>
	/// <code>
	/// { "relation": "Visits", "as": "v" }
	/// { "relation": "v.Campaign", "as": "c", "kind": "left" }
	/// </code>
	/// </example>
	public sealed record TableJoin
	{
		/// <summary>
		/// The relation (<c>AddRelationMany</c>, <c>AddRelationOne</c>) or model navigation to follow: a member of the source,
		/// such as <c>Visits</c>, or of an earlier join's rows, such as <c>v.Campaign</c>.
		/// </summary>
		public string? Relation { get; init; }

		/// <summary>
		/// The alias of the joined rows, which the request's other parts use as a prefix: <c>v.Page</c>. A letter or
		/// <c>_</c>, then letters, digits or <c>_</c>; unique in the data source, and not a member of the source.
		/// </summary>
		public string? As { get; init; }

		/// <summary>What happens to a row with no match: <see cref="JoinKind.Inner"/>, the default, drops it.</summary>
		public JoinKind Kind { get; init; }
	}

	/// <summary>What a <see cref="TableJoin"/> does with a row that has no match.</summary>
	[JsonConverter(typeof(NameOnlyEnumConverter<JoinKind>))]
	public enum JoinKind
	{
		/// <summary>Drops it: only rows with a match, one per match, as SQL's <c>JOIN</c>.</summary>
		Inner,

		/// <summary>Keeps it once, with the joined side <see langword="null"/>, as SQL's <c>LEFT JOIN</c>.</summary>
		Left,

		/// <summary>
		/// Keeps a row of the joined side with no match once, with the earlier sides empty, as SQL's <c>RIGHT JOIN</c>. Only in
		/// a blend (<see cref="BlendSide.Kind"/>).
		/// </summary>
		Right,

		/// <summary>Keeps the rows of both sides with no match, as SQL's <c>FULL JOIN</c>. Only in a blend (<see cref="BlendSide.Kind"/>).</summary>
		Full,
	}

	/// <summary>
	/// One order of a <see cref="TableRequest"/>: a <see cref="Column"/> or a <see cref="Field"/>, exactly one, and a
	/// direction.
	/// </summary>
	public sealed record TableOrder
	{
		/// <summary>Creates an order; set <see cref="Column"/> or <see cref="Field"/>.</summary>
		public TableOrder() { }

		/// <summary>Creates an order on a column.</summary>
		/// <param name="column">The 0-based column: the keys first, then the columns.</param>
		/// <param name="direction">The direction. Ascending by default.</param>
		public TableOrder(int column, OrderDirection direction = OrderDirection.Ascending)
		{
			Column = column;
			Direction = direction;
		}

		/// <summary>Creates an order on a field, shown or not.</summary>
		/// <param name="field">A selector, read as a column would be: on each row, or with <c>groupBy</c> a key or a value read on the group's rows.</param>
		/// <param name="direction">The direction. Ascending by default.</param>
		public TableOrder(string field, OrderDirection direction = OrderDirection.Ascending)
		{
			Field = field;
			Direction = direction;
		}

		/// <summary>The 0-based column to order by: the keys first, then the columns.</summary>
		public int? Column { get; init; }

		/// <summary>
		/// A selector to order by, read as a column would be (<c>CreatedAt</c>, or with <c>groupBy</c> <c>Count()</c>): it
		/// needn't be one of the columns, and the result doesn't show it.
		/// </summary>
		public string? Field { get; init; }

		/// <summary>The direction. Ascending by default.</summary>
		public OrderDirection Direction { get; init; }
	}
}
