using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class DataErrorGuard
	{
		private const string OverflowDetail =
			"A value is out of range in the database: a cast (ToInt(), ToLong()), Exp(), Pow() or the arithmetic in the request gives a number that doesn't fit its type.";

		private const string DateDetail =
			"A date is out of range in the database: a date function (AddDays(), AddMonths(), …) in the request gives a date its type can't hold.";

		private const string DurationDetail =
			"A duration is out of range in the database: a time of day can only be compared with a TimeSpan from \"00:00:00\" to \"1.00:00:00\".";

		private const string DigitsDetail =
			"The digits to round to are out of range: they must be from 0 to 28 for a decimal, and from 0 to 15 for any other number.";

		private const string ArgumentDetail =
			"In the database, a function got a value it can't take, such as the square root of a negative number, the logarithm of zero, or a negative length in Substring().";

		private const string NestedDetail =
			"The database can't compute an aggregate of the group, such as '$root|Count()' or 'Take(Count() - 1)', inside another function here.";

		private const string ReadsRootDetail =
			"The database can't compute an aggregate whose value reads both the element and '$root', such as 'Lines|Sum(Quantity * $root.Rate)'. " +
			"Move a condition into Where() or Count(), or a factor out of the aggregate: 'Lines|Sum(Quantity) * Rate'.";

		private const string MixedDatesDetail = "The database can't compare or combine 'DateTime' and 'UtcDateTime' of a DateTimeOffset. Use 'UtcDateTime' in both places.";

		private static string Detail(DataError error, string hint) => error switch
		{
			DataError.DateOutOfRange when DataErrorHint.IsOfDurations(hint) => DurationDetail,
			DataError.DateOutOfRange => DateDetail,
			DataError.DigitsOutOfRange => DigitsDetail,
			DataError.InvalidArgument => ArgumentDetail,
			DataError.NestedAggregate => NestedDetail,
			DataError.AggregateReadsRoot => ReadsRootDetail,
			_ => OverflowDetail,
		};

		// Only $root, or a computed Take or Skip, causes either from a request; without one, the app's own configuration did.
		private static bool IsTheRequests(DataError error, Func<DataError, string> hint) => error is not (DataError.NestedAggregate or DataError.AggregateReadsRoot) || hint(error).Length > 0;

		private static bool IsUntranslated(Exception ex)
			=> ex is NotSupportedException || (ex is InvalidOperationException && ex.Message.Contains("could not be translated", StringComparison.Ordinal));

		public static async Task<T> Guard<T>(IQueryShaper shaper, Func<DataError, string> hint, Func<string> mixedDates, Func<Task<T>> read, Type? rowType = null)
		{
			try
			{
				return await read().ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not QueryRequestException && QueryShaperPipeline.For(shaper).DataErrorOf(ex) is { } error && IsTheRequests(error, hint))
			{
				throw new QueryRequestException("", Detail(error, hint(error)) + hint(error), error, ex);
			}
			catch (NotSupportedException ex) when (mixedDates().Length > 0)
			{
				throw new QueryRequestException("", MixedDatesDetail + mixedDates(), ex);
			}
			catch (Exception ex) when (rowType is not null && IsUntranslated(ex) && QueryShaperPipeline.For(shaper).PresetHint(rowType) is { } presetHint)
			{
				var message = $"{ex.Message}{Environment.NewLine}{presetHint}";
				throw ex is NotSupportedException ? new NotSupportedException(message, ex) : new InvalidOperationException(message, ex);
			}
		}
	}
}
