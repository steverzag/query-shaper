namespace Steverzag.QueryShaper.Extensibility
{
	/// <summary>
	/// Marks a function written as selector types as an in-memory function: one that runs after the rows are read, in a
	/// table request's columns only. Register the assembly with
	/// <see cref="Configuration.QueryShaperConfigurationBuilder.AddInMemoryFunctions"/>.
	/// </summary>
	/// <remarks>
	/// It's also the key of QueryShaper's function set (<c>SelectorRegistry.Set&lt;IInMemoryFunctionSelector&gt;()</c>), so
	/// <c>SelectorRegistry.RegisterAssembly</c> skips the types it marks. Register them through QueryShaper, not through
	/// the set directly: QueryShaper wraps each overload so it runs after reading. See "In-memory functions" in
	/// <c>docs/query-shaper/guides/report-builder.md</c>.
	/// </remarks>
	public interface IInMemoryFunctionSelector;
}
