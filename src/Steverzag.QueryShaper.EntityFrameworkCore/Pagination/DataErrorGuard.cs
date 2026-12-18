using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class DataErrorGuard
	{
		private const string OverflowDetail =
			"A value is out of range in the database: a cast (ToInt(), ToLong()), Exp(), Pow() or the arithmetic in the request gives a number that doesn't fit its type.";

		private const string DateDetail =
			"A date is out of range in the database: a date function (AddDays(), AddMonths(), …) in the request gives a date its type can't hold.";

		private const string DigitsDetail =
			"The digits to round to are out of range: they must be from 0 to 28 for a decimal, and from 0 to 15 for any other number.";

		private const string ArgumentDetail =
			"In the database, a function got a value it can't take, such as the square root of a negative number, the logarithm of zero, or a negative length in Substring().";

		private static string Detail(DataError error) => error switch
		{
			DataError.DateOutOfRange => DateDetail,
			DataError.DigitsOutOfRange => DigitsDetail,
			DataError.InvalidArgument => ArgumentDetail,
			_ => OverflowDetail,
		};

		private static bool IsUntranslated(Exception ex)
			=> ex is NotSupportedException || (ex is InvalidOperationException && ex.Message.Contains("could not be translated", StringComparison.Ordinal));

		public static async Task<T> Guard<T>(IQueryShaper shaper, Func<DataError, string> hint, Func<Task<T>> read, Type? rowType = null)
		{
			try
			{
				return await read().ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not QueryRequestException && QueryShaperPipeline.For(shaper).DataErrorOf(ex) is { } error)
			{
				throw new QueryRequestException("", Detail(error) + hint(error), ex);
			}
			catch (Exception ex) when (rowType is not null && IsUntranslated(ex) && QueryShaperPipeline.For(shaper).PresetHint(rowType) is { } presetHint)
			{
				var message = $"{ex.Message}{Environment.NewLine}{presetHint}";
				throw ex is NotSupportedException ? new NotSupportedException(message, ex) : new InvalidOperationException(message, ex);
			}
		}
	}
}
