using System.Text;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal static partial class RowNames
	{
		private static readonly HashSet<string> KeepsRows = new(StringComparer.Ordinal)
		{
			SelectorDefaults.FilterWhere, SelectorDefaults.FilterTake, SelectorDefaults.FilterSkip, SelectorDefaults.FilterDistinct, SelectorDefaults.FilterDistinctBy,
			SelectorDefaults.OrderAscending, SelectorDefaults.OrderDescending, SelectorDefaults.ThenOrderByAscending, SelectorDefaults.ThenOrderByDescending,
		};

		private static readonly HashSet<string> GivesOneRow = new(StringComparer.Ordinal)
		{
			SelectorDefaults.ElementFirst, SelectorDefaults.ElementLast, SelectorDefaults.ElementAtIndex,
		};

		/// <summary>Writes what a name becomes.</summary>
		/// <param name="result">The text so far, to append to.</param>
		/// <param name="start">Where the name starts, at its <c>@</c> if it has one.</param>
		/// <param name="end">Where the name ends.</param>
		/// <param name="oneAt">Where in <paramref name="result"/> the function that gives the row starts, as <c>First()</c> does in <c>First()|Name</c>, or <see langword="null"/>.</param>
		/// <returns>Where to read on from, or <see langword="null"/> to keep the name as written.</returns>
		public delegate int? Replace(StringBuilder result, int start, int end, int? oneAt);

		public static string Rewrite(string text, Replace replace)
		{
			var result = new StringBuilder(text.Length + 16);
			var scopes = new Stack<(bool Rewrite, bool? OnRows, int? OneAt)>();
			var rewrite = true;
			bool? function = null;
			var onRows = false;
			var keepsRows = false;
			int? oneAt = null;
			int? givesOneAt = null;
			var i = 0;
			while (i < text.Length)
			{
				var c = text[i];
				var nameStart = c == '@' ? i + 1 : i;
				if (c == '"' || char.IsDigit(c))
				{
					var end = c == '"' ? LiteralEnd(text, i) : NumberEnd(text, i);
					result.Append(text, i, end - i);
					onRows = false;
					i = end;
				}
				else if (c == '(')
				{
					scopes.Push((rewrite, function is null ? null : keepsRows, function is null ? null : givesOneAt));
					rewrite = function ?? rewrite;
					function = null;
					onRows = false;
					result.Append(c);
					i++;
				}
				else if (c == ')')
				{
					if (scopes.Count > 0)
					{
						(rewrite, var after, oneAt) = scopes.Pop();
						onRows = after ?? onRows;
					}
					result.Append(c);
					i++;
				}
				else if (nameStart < text.Length && (char.IsLetter(text[nameStart]) || text[nameStart] == '_'))
				{
					var end = WordEnd(text, nameStart);
					var onRow = onRows || (rewrite && IsHead(text, i));
					if (c != '@' && end < text.Length && text[end] == '(')
					{
						var name = text[i..end];
						function = onRow || (rewrite && !ReadsElements(name));
						givesOneAt = onRow && GivesOneRow.Contains(name) ? result.Length : null;
						keepsRows = givesOneAt is not null || (onRow && KeepsRows.Contains(name));
						result.Append(name);
						i = end;
						continue;
					}
					var fromOne = onRows ? oneAt : null;
					onRows = false;
					if (onRow && replace(result, i, end, fromOne) is { } next)
					{
						i = next;
						continue;
					}
					result.Append(text, i, end - i);
					i = end;
				}
				else if (c == '$')
				{
					var end = WordEnd(text, i + 1);
					var reference = text[i..end];
					oneAt = null;
					onRows = reference == SelectorDefaults.RootReference || (rewrite && reference is [SelectorDefaults.ElementReference]);
					result.Append(reference);
					i = end;
				}
				else
				{
					if (c is not ('.' or '|') && !char.IsWhiteSpace(c))
						onRows = false;
					result.Append(c);
					i++;
				}
			}
			return result.ToString();
		}

		/// <summary>The row's member a prefix ends in the middle of, or <see langword="null"/>.</summary>
		public static string? Partial(string prefix)
			=> TrailingName().Match(prefix) is { Success: true } name && (IsHead(prefix, name.Index) || ReadsRow(prefix, name.Index)) ? name.Value : null;

		public static bool ReadsRow(string text, int at)
		{
			var reads = false;
			Rewrite(text, (_, start, _, _) =>
			{
				reads |= start == at;
				return null;
			});
			return reads;
		}

		/// <summary>Whether a name starts an expression, rather than follow a dot or a pipe.</summary>
		public static bool IsHead(string text, int start)
		{
			var k = start - 1;
			while (k >= 0 && char.IsWhiteSpace(text[k]))
				k--;
			if (k < 0)
				return true;
			var previous = text[k];
			if (previous == '|')
				return k > 0 && text[k - 1] == '|';
			return previous is '(' or ',' or '+' or '-' or '*' or '/' or '%' or '<' or '>' or '=' or '!' or '&';
		}

		public static int WordEnd(string text, int start)
		{
			var end = start;
			while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
				end++;
			return end;
		}

		private static int NumberEnd(string text, int start)
		{
			var end = start;
			while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '.'))
				end++;
			return end;
		}

		private static int LiteralEnd(string text, int start)
		{
			var end = start + 1;
			while (end < text.Length)
			{
				if (text[end] != '"')
					end++;
				else if (end + 1 < text.Length && text[end + 1] == '"')
					end += 2;
				else
					return end + 1;
			}
			return end;
		}

		private static bool ReadsElements(string function) => FunctionCatalog.Find(function)?.Arguments == ArgumentScope.TargetElement;

		[GeneratedRegex(@"(?<![\w@$:])@?[A-Za-z_]\w*$")]
		private static partial Regex TrailingName();
	}
}
