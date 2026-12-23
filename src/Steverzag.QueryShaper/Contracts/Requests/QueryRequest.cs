
namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A client's data request: search, filters, order and page. It binds from JSON with no setup, and
	/// <see cref="IQueryShaper"/> applies it.
	/// </summary>
	/// <remarks>
	/// Every part is optional, so <c>{}</c> is a valid request. Selectors name the source type's properties. See
	/// <c>docs/query-shaper/reference/requests.md</c> for the JSON shape.
	/// </remarks>
	public sealed record QueryRequest
	{
		private readonly IReadOnlyList<FilterNode> _filters = [];
		private readonly IReadOnlyList<OrderParameters> _order = [];

		/// <summary>
		/// The text to search for, using the search configured for the type with <c>ConfigureSearch&lt;T&gt;</c>, or
		/// <see langword="null"/> for no search. A client can't choose which properties are searched.
		/// </summary>
		public string? Search { get; init; }

		/// <summary>The filters, combined left to right. Empty by default; <see langword="null"/> is read as empty.</summary>
		public IReadOnlyList<FilterNode> Filters
		{
			get => _filters;
			init => _filters = value ?? [];
		}

		/// <summary>The orders, the first as the primary sort. Empty by default; <see langword="null"/> is read as empty.</summary>
		public IReadOnlyList<OrderParameters> Order
		{
			get => _order;
			init => _order = value ?? [];
		}

		/// <summary>The page, or <see langword="null"/> for page 1 at the default size.</summary>
		public PageRequest? Page { get; init; }

		/// <summary>
		/// The request's variables, by name, which its filters and orders use as <c>:name</c>: <c>"let": { "total": "Sum(Quantity)" }</c>
		/// makes <c>Quantity / :total</c> each row's share. Empty by default; <see langword="null"/> is read as empty.
		/// </summary>
		/// <remarks>
		/// A filter can use a literal or a variable over <see cref="VariableRows.All"/>, but not one over the filtered rows,
		/// which depends on the filters themselves. See "Variables: let" in <c>docs/query-shaper/reference/requests.md</c>.
		/// </remarks>
		public IReadOnlyDictionary<string, QueryVariable> Let
		{
			get => _let;
			init => _let = value ?? EmptyLet;
		}

		private static readonly IReadOnlyDictionary<string, QueryVariable> EmptyLet = new Dictionary<string, QueryVariable>();

		private readonly IReadOnlyDictionary<string, QueryVariable> _let = EmptyLet;
	}

	/// <summary>The page a request asks for.</summary>
	/// <param name="Index">The 1-based page number. 1 by default.</param>
	/// <param name="Size">The number of rows per page, or <see langword="null"/> for the configured default.</param>
	public sealed record PageRequest(int Index = 1, int? Size = null)
	{
		/// <summary>
		/// For an endpoint that pages by cursor: the previous page's <c>NextCursor</c>, to read the rows after it, or
		/// <see langword="null"/> (or empty) for the first page. An endpoint that pages by number rejects it.
		/// </summary>
		[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
		public string? After { get; init; }

		/// <summary>
		/// Whether to count all the rows. <see cref="CountMode.Exact"/> by default; <see cref="CountMode.None"/> saves the count, which
		/// can cost more than the page on a large table. An endpoint that pages by cursor never counts, and ignores it.
		/// </summary>
		[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
		public CountMode CountMode { get; init; }
	}
}
