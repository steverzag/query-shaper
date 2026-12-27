using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.Errors
{
	// PropertySelectors' error for Join("-", Tags) ends by recommending Tags|Join("-"), which requests can't use (decision 165).
	internal static class HiddenHints
	{
		private const string PipedJoin = " To join a collection, pipe it: '";

		public static string Remove(string detail, Exception? cause)
		{
			if (cause is not SelectorParseException { Detail: var original })
				return detail;

			var start = original.IndexOf(PipedJoin, StringComparison.Ordinal);
			return start < 0 ? detail : detail.Replace(original[start..], string.Empty, StringComparison.Ordinal);
		}
	}
}
