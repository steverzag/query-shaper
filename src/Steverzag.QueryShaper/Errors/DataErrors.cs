using System.Data.Common;

namespace Steverzag.QueryShaper
{
	internal static class DataErrors
	{
		public static string Detail(DataError error) => error switch
		{
			DataError.DateOutOfRange => "A date is out of range: a date function (AddDays(), AddMonths(), …) gives a date its type can't hold.",
			DataError.DigitsOutOfRange => "The digits to round to are out of range: they must be from 0 to 28 for a decimal, and from 0 to 15 for any other number.",
			DataError.InvalidArgument => "A function got a value it can't take, such as the square root of a negative number, the logarithm of zero, or a negative length in Substring().",
			DataError.NestedAggregate => "An aggregate of the group is read for each of its elements, and it can't be computed there.",
			DataError.AggregateReadsRoot => "An aggregate's value reads both the element and $root, and it can't be computed there.",
			_ => "A value is out of range: a cast (ToInt(), ToLong()) or the arithmetic gives a number that doesn't fit its type.",
		};

		/// <summary>The request error for what <paramref name="exception"/> says about the data, or one with the library's own message.</summary>
		public static QueryRequestException Of(string path, Exception exception) => Recognize(exception, []) is { } error
			? new(path, Detail(error), error, exception)
			: new(path, LibraryMessages.Of(exception, "This value can't be computed."), exception);

		public static DataError? Recognize(Exception exception, IEnumerable<QueryPreset?> presets)
		{
			var hooks = presets.Select(p => p?.RecognizeDataError).OfType<Func<Exception, DataError?>>().ToList();
			for (var e = exception; e is not null; e = e.InnerException)
			{
				if (e is QueryRequestException)
					return null;
				foreach (var hook in hooks)
				{
					if (hook(e) is { } recognized)
						return recognized;
				}
				if (Generic(e) is { } generic)
					return generic;
			}
			return null;
		}

		private static DataError? Generic(Exception e) => e switch
		{
			OverflowException => DataError.Overflow,
			DbException { SqlState: "22003" } => DataError.Overflow,
			DbException { SqlState: "22008" } => DataError.DateOutOfRange,
			DbException { SqlState: "22011" or "2201E" or "2201F" } => DataError.InvalidArgument,
			ArgumentOutOfRangeException { ParamName: "value" or "months" or "years" } => DataError.DateOutOfRange,
			ArgumentOutOfRangeException { ParamName: "digits" or "decimals" } => DataError.DigitsOutOfRange,
			_ => null,
		};
	}
}
