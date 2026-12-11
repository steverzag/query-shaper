using System.Collections.Frozen;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;

namespace Steverzag.QueryShaper
{
	/// <summary>Text functions an accent-insensitive search is built from.</summary>
	public static class SearchText
	{
		private static readonly FrozenDictionary<char, string> BaseLetters = new Dictionary<char, string>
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
		}.ToFrozenDictionary();

		/// <summary>
		/// The text without its accents (<c>José</c> → <c>Jose</c>, <c>Müller</c> → <c>Muller</c>, <c>Łódź</c> → <c>Lodz</c>,
		/// <c>Straße</c> → <c>Strasse</c>). A search with <c>ignoreAccents: true</c> wraps each lookup and the search text in it.
		/// </summary>
		/// <remarks>
		/// The text is decomposed (Unicode form D) and its non-spacing marks dropped; Latin letters that don't decompose
		/// (<c>ß æ œ ø ł đ ð þ ħ ŧ ı</c>) are replaced as PostgreSQL's <c>unaccent</c> replaces them. EF Core evaluates it on
		/// a parameter, such as the search text, before the query is sent, and can't translate it on a column on its own: a
		/// shaper builds the search with its preset's <see cref="QueryPreset.FoldAccents"/> instead.
		/// </remarks>
		/// <param name="text">The text, or <see langword="null"/>.</param>
		/// <returns>The folded text, or <see langword="null"/> for <see langword="null"/>.</returns>
		public static string? FoldAccents(string? text)
		{
			if (text is null)
				return null;

			if (Ascii.IsValid(text))
				return text;

			var decomposed = text.Normalize(NormalizationForm.FormD);
			var length = 2 * decomposed.Length;
			var folded = length <= 512 ? stackalloc char[length] : new char[length];
			var written = 0;
			foreach (var c in decomposed)
			{
				if (BaseLetters.TryGetValue(c, out var replacement))
				{
					replacement.CopyTo(folded[written..]);
					written += replacement.Length;
				}
				else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
				{
					folded[written++] = c;
				}
			}

			return new string(folded[..written]).Normalize(NormalizationForm.FormC);
		}

		private static readonly System.Reflection.MethodInfo FoldAccentsMethod = typeof(SearchText).GetMethod(nameof(FoldAccents))!;

		internal static Expression<Func<T, bool>> FoldWith<T>(Expression<Func<T, bool>> predicate, Func<Expression, Expression> fold)
			=> (Expression<Func<T, bool>>)new FoldRewriter(fold).Visit(predicate);

		private sealed class FoldRewriter(Func<Expression, Expression> fold) : ExpressionVisitor
		{
			protected override Expression VisitMethodCall(MethodCallExpression node)
				=> node.Method == FoldAccentsMethod && ReadsARow.Finds(node.Arguments[0]) ? fold(Visit(node.Arguments[0])) : base.VisitMethodCall(node);
		}

		private sealed class ReadsARow : ExpressionVisitor
		{
			private bool _found;

			public static bool Finds(Expression expression)
			{
				var finder = new ReadsARow();
				finder.Visit(expression);
				return finder._found;
			}

			protected override Expression VisitParameter(ParameterExpression node)
			{
				_found = true;
				return node;
			}
		}
	}
}
