namespace Steverzag.QueryShaper
{
	/// <summary>
	/// Rows an app hands over as text, such as a sheet a user uploaded, for a table request to read by key through
	/// <c>"dataSource": { "rowSet": "…" }</c>. The resolver registered with <c>AddRowSets</c> returns it.
	/// </summary>
	/// <remarks>
	/// The column names are the app's: each must be an identifier (a letter or <c>_</c>, then letters, digits or <c>_</c>),
	/// unique ignoring case, and there can be at most <see cref="QueryShaperOptions.MaxRowSetColumns"/>. Each row has one
	/// value per column, in the same order; <see langword="null"/> is an empty cell. A row set that breaks these rules is
	/// an app bug, an <see cref="InvalidOperationException"/>, not a 400. Every column is usable: leave out a column a
	/// client shouldn't see. See "Row sets" in <c>docs/query-shaper/guides/report-builder.md</c>.
	/// </remarks>
	/// <param name="Columns">The column names.</param>
	/// <param name="Rows">
	/// The rows. A table read enumerates them once, up to <see cref="QueryShaperOptions.MaxRowSetRows"/> and one more, so
	/// they may be read lazily; completion and descriptions read only <paramref name="Columns"/>.
	/// </param>
	/// <example>
	/// <code>
	/// new RowSet(["Month", "Spend"], [["Jan 2026", "1,200.50"], ["Feb 2026", "980"]])
	/// </code>
	/// </example>
	public sealed record RowSet(IReadOnlyList<string> Columns, IEnumerable<string?[]> Rows);
}
