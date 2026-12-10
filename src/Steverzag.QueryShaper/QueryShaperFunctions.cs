using Steverzag.PropertySelectors.Registration;

namespace Steverzag.QueryShaper
{
	/// <summary>The function sets QueryShaper keeps apart from PropertySelectors' main registry.</summary>
	public static class QueryShaperFunctions
	{
		/// <summary>
		/// The functions computed after the rows are read: <c>Previous</c>, <c>Next</c>, the text parsers and those the app
		/// adds with <c>AddInMemoryFunction</c>. A completion's <c>FunctionMatch.Set</c> is this set for each of them.
		/// </summary>
		/// <example><code>var inMemory = next.Functions.Where(f => f.Set == QueryShaperFunctions.InMemory);</code></example>
		public static FunctionSet InMemory => InMemoryFunctions.Set;
	}
}
