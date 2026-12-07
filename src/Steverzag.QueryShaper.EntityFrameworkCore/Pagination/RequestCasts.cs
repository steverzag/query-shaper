using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static partial class RequestCasts
	{
		private const int MaxListed = 5;

		public static string Hint(QueryRequest request)
		{
			var found = new List<(string Path, string Text)>();
			Let(request.Let, found);
			Filters(request.Filters, "filters", found);
			for (var i = 0; i < request.Order.Count; i++)
				Add(request.Order[i]?.Field, $"order[{i}].field", found);
			return Describe(found);
		}

		public static string Hint(TableRequest request)
		{
			var found = new List<(string Path, string Text)>();
			Let(request.Let, found);
			Filters(request.Filters, "filters", found);
			for (var i = 0; i < request.GroupBy.Count; i++)
				Add(request.GroupBy[i], $"groupBy[{i}]", found);
			for (var i = 0; i < request.Columns.Count; i++)
				Add(request.Columns[i], $"columns[{i}]", found);
			Filters(request.Having, "having", found);

			var dataSource = request.DataSource;
			for (var i = 0; i < (dataSource?.Union?.Count ?? 0); i++)
			{
				var branch = dataSource!.Union![i];
				if (branch is null)
					continue;
				var path = $"dataSource.union[{i}]";
				foreach (var (alias, text) in branch.Columns)
					Add(text, $"{path}.columns.{alias}", found);
				Filters(branch.Filters, $"{path}.filters", found);
			}
			for (var i = 0; i < (dataSource?.Blend?.Count ?? 0); i++)
			{
				var side = dataSource!.Blend![i];
				if (side is null)
					continue;
				var path = $"dataSource.blend[{i}]";
				foreach (var (name, text) in side.Columns)
					Add(text, $"{path}.columns.{name}", found);
				Filters(side.Filters, $"{path}.filters", found);
				Filters(side.Having, $"{path}.having", found);
			}
			return Describe(found);
		}

		private static void Let(IReadOnlyDictionary<string, QueryVariable> let, List<(string, string)> found)
		{
			foreach (var (name, variable) in let)
				Add(variable?.Selector, $"let.{name}", found);
		}

		private static void Filters(IReadOnlyList<FilterNode> nodes, string path, List<(string, string)> found)
		{
			for (var i = 0; i < nodes.Count; i++)
			{
				switch (nodes[i])
				{
					case ConditionNode condition:
						Add(condition.Field.ToString(), $"{path}[{i}].field", found);
						break;
					case GroupNode group:
						Filters(group.Filters, $"{path}[{i}].filters", found);
						break;
				}
			}
		}

		private static void Add(string? text, string path, List<(string, string)> found)
		{
			if (text is not null && Cast().IsMatch(Quoted().Replace(text, "\"\"")))
				found.Add((path, text));
		}

		private static string Describe(List<(string Path, string Text)> found)
		{
			if (found.Count == 0)
				return string.Empty;
			var listed = string.Join(", ", found.Take(MaxListed).Select(f => $"'{f.Text}' at {f.Path}"));
			var more = found.Count > MaxListed ? $", and {found.Count - MaxListed} more" : string.Empty;
			return $" The request's casts: {listed}{more}.";
		}

		[GeneratedRegex($@"(?<![\w.])(?:{SelectorDefaults.ToInt}|{SelectorDefaults.ToLong})\s*\(", RegexOptions.IgnoreCase)]
		private static partial Regex Cast();

		[GeneratedRegex("\"[^\"]*\"")]
		private static partial Regex Quoted();
	}
}
