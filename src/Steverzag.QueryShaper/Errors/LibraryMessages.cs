using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	internal interface ILibraryMessage;

	internal sealed class ValueCastException(string message) : InvalidCastException(message), ILibraryMessage;

	internal sealed class ValueFormatException(string message) : FormatException(message), ILibraryMessage;

	internal sealed class ValueOverflowException(string message) : OverflowException(message), ILibraryMessage;

	internal sealed class ValueArgumentException(string message) : ArgumentException(message), ILibraryMessage;

	internal static class LibraryMessages
	{
		public static bool IsOurs(Exception exception)
			=> exception is SelectorParseException or QueryRequestException or ILibraryMessage
				or FilterNotSupportedException or FilterConditionAndValueNotSupportedException or InMemoryColumnException;

		public static string Of(Exception exception, string fallback) => IsOurs(exception) ? exception.Message : fallback;
	}
}
