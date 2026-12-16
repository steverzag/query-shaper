using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	internal static class PresetMessages
	{
		// A hidden member reads "was not found", so a client can't tell it exists, with the real reason in the innermost
		// exception. The app's own selectors get that reason (decision 147).
		public static string Of(SelectorParseException exception)
		{
			var reason = exception;
			while (reason.InnerException is SelectorParseException inner)
			{
				reason = inner;
			}
			return reason.Detail == exception.Detail ? exception.Message : $"{reason.Detail} The preset hides it.";
		}
	}
}
