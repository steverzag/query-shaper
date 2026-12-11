namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class TrimmingMessages
	{
		internal const string Unreferenced = "QueryShaper builds queries from client text over your types' members, read by reflection; trimming can remove them. Trimmed and native AOT apps aren't supported (decision 128).";
		internal const string Dynamic = "QueryShaper builds generic methods and types for types chosen at run time, which native AOT can't compile ahead of time (decision 128).";
	}
}
