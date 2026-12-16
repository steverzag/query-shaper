using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class DataErrorGuard
	{
		private const string OverflowDetail =
			"A value is out of range in the database: a cast (ToInt(), ToLong()) or the arithmetic in the request gives a number that doesn't fit its type.";

		private const string DateDetail =
			"A date is out of range in the database: a date function (AddDays(), AddMonths(), …) in the request gives a date its type can't hold.";

		private const string DigitsDetail =
			"A Round()'s digits are out of range: they must be from 0 to 28 for a decimal, and from 0 to 15 for any other number.";

		private static string Detail(DataError error) => error switch
		{
			DataError.DateOutOfRange => DateDetail,
			DataError.DigitsOutOfRange => DigitsDetail,
			_ => OverflowDetail,
		};

		public static async Task<T> Guard<T>(IQueryShaper shaper, Func<DataError, string> hint, Func<Task<T>> read)
		{
			try
			{
				return await read().ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not QueryRequestException && QueryShaperPipeline.For(shaper).DataErrorOf(ex) is { } error)
			{
				throw new QueryRequestException("", Detail(error) + hint(error), ex);
			}
		}
	}
}
