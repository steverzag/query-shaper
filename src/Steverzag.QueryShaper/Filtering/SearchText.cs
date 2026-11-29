using System.Globalization;
using System.Text;

namespace Steverzag.QueryShaper.Filtering
{
	/// <summary>Text functions an accent-insensitive search is built from.</summary>
	public static class SearchText
	{
		private static readonly Dictionary<char, string> BaseLetters = new()
		{
			['ß'] = "ss", ['ẞ'] = "SS",
			['æ'] = "ae", ['Æ'] = "AE",
			['œ'] = "oe", ['Œ'] = "OE",
			['ø'] = "o", ['Ø'] = "O",
			['ł'] = "l", ['Ł'] = "L",
			['đ'] = "d", ['Đ'] = "D",
			['ð'] = "d", ['Ð'] = "D",
			['þ'] = "th", ['Þ'] = "TH",
			['ħ'] = "h", ['Ħ'] = "H",
			['ŧ'] = "t", ['Ŧ'] = "T",
			['ı'] = "i",
		};

		/// <summary>
		/// The text without its accents (<c>José</c> → <c>Jose</c>, <c>Müller</c> → <c>Muller</c>, <c>Łódź</c> → <c>Lodz</c>,
		/// <c>Straße</c> → <c>Strasse</c>). A search with <c>ignoreAccents: true</c> wraps each lookup and the search text in it.
		/// </summary>
		/// <remarks>
		/// The text is decomposed (Unicode form D) and its non-spacing marks dropped; Latin letters that don't decompose
		/// (<c>ß æ œ ø ł đ ð þ ħ ŧ ı</c>) are replaced as PostgreSQL's <c>unaccent</c> replaces them. EF Core evaluates it on
		/// a parameter, such as the search text, before the query is sent, and can't translate it on a column on its own:
		/// the EF add-on's <c>UseAccentInsensitiveSearch()</c> rewrites it for PostgreSQL and SQL Server.
		/// </remarks>
		/// <param name="text">The text, or <see langword="null"/>.</param>
		/// <returns>The folded text, or <see langword="null"/> for <see langword="null"/>.</returns>
		public static string? FoldAccents(string? text)
		{
			if (text is null)
				return null;

			var decomposed = text.Normalize(NormalizationForm.FormD);
			var builder = new StringBuilder(decomposed.Length);
			foreach (var c in decomposed)
			{
				if (BaseLetters.TryGetValue(c, out var replacement))
					builder.Append(replacement);
				else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
					builder.Append(c);
			}

			return builder.ToString().Normalize(NormalizationForm.FormC);
		}
	}
}
