using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class DataErrorGuard
	{
		private const string OverflowDetail =
			"A value is out of range in the database: a cast (ToInt(), ToLong()) or the arithmetic in the request gives a number that doesn't fit its type.";

		private const string DateDetail =
			"A date is out of range in the database: a date function (AddDays(), AddMonths(), …) in the request gives a date its type can't hold.";

		public static async Task<T> Guard<T>(IQueryShaper shaper, Func<DataError, string> hint, Func<Task<T>> read)
		{
			try
			{
				return await read().ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not QueryRequestException && QueryShaperPipeline.For(shaper).DataErrorOf(ex) is { } error)
			{
				throw new QueryRequestException("", (error == DataError.Overflow ? OverflowDetail : DateDetail) + hint(error), ex);
			}
		}
	}
}
