namespace Steverzag.QueryShaper
{
	internal static class RowTypeNames
	{
		public const string Joined = "the joined row";
		public const string Blended = "the blended row";

		public static string Replace(string detail, string type, string row, string? alone = null)
		{
			detail = detail.Replace(" an " + type, " " + row, StringComparison.Ordinal).Replace(" a " + type, " " + row, StringComparison.Ordinal);
			return alone is null ? detail : detail.Replace(type, alone, StringComparison.Ordinal);
		}
	}
}
