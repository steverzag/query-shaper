using System.Data.Common;

namespace Steverzag.QueryShaper
{
	internal static class DataErrors
	{
		public static string Detail(DataError error) => error == DataError.Overflow
			? "A value is out of range: a cast (ToInt(), ToLong()) or the arithmetic gives a number that doesn't fit its type."
			: "A date is out of range: a date function (AddDays(), AddMonths(), …) gives a date its type can't hold.";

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
			ArgumentOutOfRangeException { ParamName: "value" or "months" or "years" } => DataError.DateOutOfRange,
			_ => null,
		};
	}
}
