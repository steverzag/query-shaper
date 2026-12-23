using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper
{
	internal static class TracedRead
	{
		public static T Run<T>(Func<QueryRead?> start, Func<QueryRead?, T> body, Func<T, int> rows)
		{
			if (!QueryTelemetry.IsEnabled)
			{
				return body(null);
			}
			using var read = start();
			try
			{
				var result = body(read);
				read?.Completed(rows(result));
				return result;
			}
			catch (Exception ex)
			{
				read?.Failed(ex);
				throw;
			}
		}
	}
}
