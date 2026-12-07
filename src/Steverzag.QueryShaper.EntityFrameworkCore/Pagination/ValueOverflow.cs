using System.Data.Common;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class ValueOverflow
	{
		private const string Detail =
			"A value is out of range in the database: a cast (ToInt(), ToLong()) or the arithmetic in the request gives a number that doesn't fit its type.";

		public static async Task<T> Guard<T>(Func<string> hint, Func<Task<T>> read)
		{
			try
			{
				return await read();
			}
			catch (Exception ex) when (ex is not QueryRequestException && IsOverflow(ex))
			{
				throw new QueryRequestException("", Detail + hint(), ex);
			}
		}

		private static bool IsOverflow(Exception ex)
		{
			for (var e = ex; e is not null; e = e.InnerException)
			{
				if (e is OverflowException || e is DbException { SqlState: "22003" } || IsSqlServerOverflow(e))
				{
					return true;
				}
			}
			return false;
		}

		private static bool IsSqlServerOverflow(Exception e)
			=> e is DbException && e.GetType().FullName is "Microsoft.Data.SqlClient.SqlException" or "System.Data.SqlClient.SqlException"
				&& e.GetType().GetProperty("Number")?.GetValue(e) is 8115 or 232;
	}
}
