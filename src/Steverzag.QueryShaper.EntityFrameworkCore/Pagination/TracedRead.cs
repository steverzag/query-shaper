using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class TracedRead
	{
		public static Task<T> RunAsync<T>(Func<QueryRead?> start, Func<QueryRead?, Task<T>> body, Func<T, int> rows)
			=> QueryTelemetry.IsEnabled ? Traced(start, body, rows) : body(null);

		// The span starts in this async method, so it's the current one for the read only, not for the caller.
		private static async Task<T> Traced<T>(Func<QueryRead?> start, Func<QueryRead?, Task<T>> body, Func<T, int> rows)
		{
			using var read = start();
			try
			{
				var result = await body(read).ConfigureAwait(false);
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
