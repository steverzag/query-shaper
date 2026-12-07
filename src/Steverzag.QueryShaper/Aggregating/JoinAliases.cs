using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal sealed partial class JoinAliases
	{
		private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase) { "true", "false", "null" };

		private readonly string _sourcePath;
		private readonly IReadOnlyDictionary<string, string> _paths;
		private readonly Dictionary<string, Rewritten> _rewritten = new(StringComparer.Ordinal);

		public JoinAliases(string sourcePath, IReadOnlyDictionary<string, string> paths)
		{
			_sourcePath = sourcePath;
			_paths = paths;
		}

		private sealed record Edit(int At, int Length, int ClientLength);

		private sealed record Rewritten(string Client, IReadOnlyList<Edit> Edits)
		{
			public int ClientPosition(int position)
			{
				var shift = 0;
				foreach (var edit in Edits)
				{
					if (position < edit.At)
						break;
					if (position < edit.At + edit.Length)
						return edit.At - shift;
					shift += edit.Length - edit.ClientLength;
				}
				return position - shift;
			}
		}

		public string SourcePath => _sourcePath;

		public string ClientPrefix(string text)
		{
			var aliases = _paths.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
			var alternatives = _paths.Values.Select(p => (Path: p, Pattern: Regex.Escape(p) + @"(?!\w)"))
				.Append((Path: _sourcePath + ".", Pattern: Regex.Escape(_sourcePath + ".")))
				.OrderByDescending(a => a.Path.Length)
				.Select(a => a.Pattern);
			return Regex.Replace(text, $@"(?<![\w.])(?:{string.Join('|', alternatives)})",
				m => aliases.TryGetValue(m.Value, out var alias) ? alias : "");
		}

		public static string Prefix(string text, string path) => new JoinAliases(path, new Dictionary<string, string>()).Rewrite(text);

		public TableRequest Rewrite(TableRequest request) => request with
		{
			DataSource = null,
			Search = null,
			Columns = [.. request.Columns.Select(c => c is null ? null! : Rewrite(c))],
			GroupBy = [.. request.GroupBy.Select(g => g is null ? null! : Rewrite(g))],
			Filters = Rewrite(request.Filters),
			Having = Rewrite(request.Having),
			Let = request.Let.ToDictionary(
				v => v.Key,
				v => v.Value is null || v.Value.Selector is null ? v.Value! : v.Value with { Selector = Rewrite(v.Value.Selector) },
				StringComparer.Ordinal),
		};

		public IReadOnlyList<FilterNode> Rewrite(IReadOnlyList<FilterNode> nodes)
			=> [.. nodes.Select(node => node switch
			{
				GroupNode group => group with { Filters = Rewrite(group.Filters) },
				ConditionNode condition => Rewrite(condition, Rewrite(condition.FieldText)),
				var other => other,
			})];

		private static ConditionNode Rewrite(ConditionNode condition, string field)
		{
			PropertySelector selector;
			try
			{
				selector = field;
			}
			catch (SelectorParseException ex)
			{
				return new ConditionNode(field, ex) { Condition = condition.Condition, Value = condition.Value, Connector = condition.Connector };
			}
			return condition with { Field = selector };
		}

		public string Rewrite(string text)
		{
			var result = new StringBuilder(text.Length + 16);
			var edits = new List<Edit>();
			var scopes = new Stack<bool>();
			var rewrite = true;
			bool? function = null;
			var i = 0;
			while (i < text.Length)
			{
				var c = text[i];
				if (c == '"')
				{
					var end = i + 1;
					while (end < text.Length)
					{
						if (text[end] == '"')
						{
							if (end + 1 < text.Length && text[end + 1] == '"')
							{
								end += 2;
								continue;
							}
							end++;
							break;
						}
						end++;
					}
					result.Append(text, i, end - i);
					i = end;
					continue;
				}
				if (char.IsDigit(c))
				{
					var end = i;
					while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '.'))
						end++;
					result.Append(text, i, end - i);
					i = end;
					continue;
				}
				if (c == '(')
				{
					scopes.Push(rewrite);
					rewrite = function ?? rewrite;
					function = null;
					result.Append(c);
					i++;
					continue;
				}
				if (c == ')')
				{
					if (scopes.Count > 0)
						rewrite = scopes.Pop();
					result.Append(c);
					i++;
					continue;
				}
				var nameStart = c == '@' ? i + 1 : i;
				if (nameStart < text.Length && (char.IsLetter(text[nameStart]) || text[nameStart] == '_'))
				{
					var end = nameStart;
					while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
						end++;
					var name = text[nameStart..end];
					var head = UnionAliases.IsHead(text, i);
					if (c != '@' && end < text.Length && text[end] == '(')
					{
						function = rewrite && (head || !ReadsElements(name));
						result.Append(text, i, end - i);
					}
					else if (!head || !rewrite || (c != '@' && Keywords.Contains(name)))
					{
						result.Append(text, i, end - i);
					}
					else if (c != '@' && _paths.TryGetValue(name, out var path))
					{
						edits.Add(new Edit(result.Length, path.Length, end - i));
						result.Append(path);
					}
					else
					{
						edits.Add(new Edit(result.Length, _sourcePath.Length + 1, 0));
						result.Append(_sourcePath).Append('.').Append(text, i, end - i);
					}
					i = end;
					continue;
				}
				result.Append(c);
				i++;
			}

			var rewritten = result.ToString();
			if (edits.Count > 0)
				_rewritten.TryAdd(rewritten, new Rewritten(text, edits));
			return rewritten;
		}

		private static bool ReadsElements(string function) => FunctionCatalog.Find(function)?.Arguments == ArgumentScope.TargetElement;

		public QueryRequestException Unalias(QueryRequestException ex)
		{
			var detail = ex.Detail;
			foreach (var (rewritten, info) in _rewritten.OrderByDescending(r => r.Key.Length))
			{
				var quoted = Regex.Escape(rewritten);
				detail = Regex.Replace(detail, $@"Position (\d+)(.*?) in '{quoted}'",
					m => $"Position {info.ClientPosition(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))}{m.Groups[2].Value} in '{info.Client}'");
				detail = detail.Replace($"'{rewritten}'", $"'{info.Client}'", StringComparison.Ordinal);
			}
			foreach (var (path, alias) in _paths.Select(p => (p.Value, p.Key + ".")).Append((_sourcePath, "")).OrderByDescending(p => p.Item1.Length))
			{
				detail = Regex.Replace(detail, $@"(?<![\w.]){Regex.Escape(path)}\.", alias.Replace("$", "$$", StringComparison.Ordinal));
			}
			detail = WithoutPairNames(detail);
			return new QueryRequestException(ex.Path, detail, ex.InnerException);
		}

		private static string WithoutPairNames(string detail)
		{
			int start;
			while ((start = detail.IndexOf("JoinRow<", StringComparison.Ordinal)) >= 0)
			{
				var depth = 0;
				var end = start + "JoinRow".Length;
				for (; end < detail.Length; end++)
				{
					if (detail[end] == '<')
						depth++;
					else if (detail[end] == '>' && --depth == 0)
						break;
				}
				if (end >= detail.Length)
					break;
				if (start >= "Left".Length && detail.AsSpan(start - "Left".Length, "Left".Length).SequenceEqual("Left"))
					start -= "Left".Length;
				detail = string.Concat(detail.AsSpan(0, start), "the joined row", detail.AsSpan(end + 1));
			}
			return detail;
		}
	}
}
