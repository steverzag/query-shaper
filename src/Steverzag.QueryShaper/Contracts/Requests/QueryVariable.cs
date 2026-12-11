using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Steverzag.QueryShaper.Serialization;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A request variable: a named selector the request's other selectors use as <c>:name</c>. In JSON it's the selector
	/// text, or an object with <c>selector</c> and <c>over</c>.
	/// </summary>
	/// <remarks>
	/// The selector is a literal, such as <c>2500</c> or <c>DateTime("2025-01-01")</c>, sent as a query parameter with the
	/// literal's own type, or an aggregate over the rows, such as <c>Sum(Quantity)</c>, computed once in the same query.
	/// See "Variables: let" in <c>docs/query-shaper/reference/requests.md</c>.
	/// </remarks>
	/// <example>
	/// <code>
	/// "let": {
	///   "total":  "Sum(Quantity)",
	///   "budget": "2500",
	///   "grand":  { "selector": "Sum(Quantity)", "over": "all" }
	/// }
	/// </code>
	/// </example>
	[JsonConverter(typeof(QueryVariableJsonConverter))]
	public sealed record QueryVariable
	{
		/// <summary>Creates a variable; set <see cref="Selector"/>.</summary>
		public QueryVariable() { }

		/// <summary>Creates a variable from its selector.</summary>
		/// <param name="selector">The selector, such as <c>Sum(Quantity)</c> or <c>2500</c>.</param>
		/// <param name="over">The rows an aggregate is computed over.</param>
		[SetsRequiredMembers]
		public QueryVariable(string selector, VariableRows over = VariableRows.Filtered)
		{
			Selector = selector;
			Over = over;
		}

		/// <summary>The selector: a literal, or an aggregate read on the rows, such as <c>Sum(Quantity)</c> or <c>Count()</c>.</summary>
		public required string Selector { get; init; }

		/// <summary>The rows an aggregate is computed over. <see cref="VariableRows.Filtered"/> by default; a literal ignores it.</summary>
		public VariableRows Over { get; init; }

		/// <summary>A variable from its selector text, as the JSON shorthand reads it.</summary>
		/// <param name="selector">The selector.</param>
		public static implicit operator QueryVariable(string selector) => new(selector);
	}

	/// <summary>The rows a variable's aggregate is computed over. In JSON it's written by name, ignoring case.</summary>
	[JsonConverter(typeof(NameOnlyEnumConverter<VariableRows>))]
	public enum VariableRows
	{
		/// <summary>The rows the request's search and filters keep: "share of what I'm looking at". The default.</summary>
		Filtered,
		/// <summary>Every row of the source, before the request's search and filters: "share of the whole".</summary>
		All
	}
}
