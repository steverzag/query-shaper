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

		// Where a path in a rewritten text starts: not inside a longer path, except after $. and $root.
		internal const string PathStart = @"(?:(?<![\w.])|(?<=\$(?:root)?\.))";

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
			return Regex.Replace(text, $@"{PathStart}(?:{string.Join('|', alternatives)})",
				m => aliases.TryGetValue(m.Value, out var alias) ? alias : "");
		}

		public static string Prefix(string text, string path) => new JoinAliases(path, new Dictionary<string, string>()).Rewrite(text);

		public TableRequest Rewrite(TableRequest request) => request with
		{
			DataSource = null,
			Search = null,
			Columns = [.. request.Columns.Select(c => c is null ? null! : Rewrite(c, runs: true))],
			GroupBy = [.. request.GroupBy.Select(g => g is null ? null! : Rewrite(g, runs: true))],
			Filters = Rewrite(request.Filters),
			Having = Rewrite(request.Having),
			Order = [.. request.Order.Select(o => o?.Field is { } field ? o with { Field = Rewrite(field, runs: true) } : o!)],
			Let = request.Let.ToDictionary(
				v => v.Key,
				v => v.Value is null || v.Value.Selector is null ? v.Value! : v.Value with { Selector = Rewrite(v.Value.Selector, runs: true) },
				StringComparer.Ordinal),
		};

		public IReadOnlyList<FilterNode> Rewrite(IReadOnlyList<FilterNode> nodes)
			=> [.. nodes.Select(node => node switch
			{
				GroupNode group => group with { Filters = Rewrite(group.Filters) },
				ConditionNode condition => condition with { Field = Rewrite(condition.Field, runs: true) },
				var other => other,
			})];

		public string Rewrite(string text) => Rewrite(text, runs: false);

		private string Rewrite(string text, bool runs)
		{
			var edits = new List<Edit>();
			var rewritten = RowNames.Rewrite(text, (result, start, end, oneAt) =>
			{
				var name = text[start..end];
				if (Keywords.Contains(name))
				{
					return null;
				}
				var isAlias = _paths.TryGetValue(name, out var path);
				// First()|v.Page runs as Select(v)|First()|Page, so the row can be null and EF Core never reads a relation through the
				// pair First() gives, which it gets wrong on a nested one.
				if (runs && oneAt is { } at && (isAlias ? AfterSeparator(text, end) : end) is { } next)
				{
					var select = SelectSide(path ?? _sourcePath);
					result.Insert(at, select);
					edits.Add(new Edit(at, select.Length, 0));
					if (isAlias)
						edits.Add(new Edit(result.Length, 0, next - start));
					else
						result.Append(name);
					return next;
				}
				if (path is not null)
				{
					edits.Add(new Edit(result.Length, path.Length, end - start));
					result.Append(path);
				}
				else
				{
					edits.Add(new Edit(result.Length, _sourcePath.Length + 1, 0));
					result.Append(_sourcePath).Append('.').Append(name);
				}
				return end;
			});
			if (edits.Count > 0)
				_rewritten.TryAdd(rewritten, new Rewritten(text, edits));
			return rewritten;
		}

		private static string SelectSide(string path) => $"{SelectorDefaults.ProjectSelect}({path})|";

		// Where the member after a '.' or a '|' starts, or null if none follows.
		private static int? AfterSeparator(string text, int end)
		{
			while (end < text.Length && char.IsWhiteSpace(text[end]))
				end++;
			return end < text.Length && (text[end] == '.' || (text[end] == '|' && (end + 1 == text.Length || text[end + 1] != '|'))) ? end + 1 : null;
		}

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
			foreach (var path in _paths.Values.Append(_sourcePath))
				detail = detail.Replace(SelectSide(path), "", StringComparison.Ordinal);
			foreach (var (path, alias) in _paths.Select(p => (p.Value, p.Key + ".")).Append((_sourcePath, "")).OrderByDescending(p => p.Item1.Length))
			{
				detail = Regex.Replace(detail, $@"{PathStart}{Regex.Escape(path)}\.", alias.Replace("$", "$$", StringComparison.Ordinal));
			}
			detail = WithoutPairNames(detail);
			return ex.With(ex.Path, detail);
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
				detail = string.Concat(detail.AsSpan(0, start), RowTypeNames.Joined, detail.AsSpan(end + 1));
			}
			return RowTypeNames.Replace(detail, RowTypeNames.Joined, "a joined row");
		}
	}
}
