using System.Globalization;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static partial class DataErrorHint
	{
		private const int MaxListed = 5;

		private const string LongDurations = "durations below zero or past 24 hours";

		public static string Hint(QueryRequest request, DataError error) => Describe(Selectors(request), error);

		/// <summary>The selectors that use both <c>DateTime</c> and <c>UtcDateTime</c>, or nothing.</summary>
		public static string MixedDates(QueryRequest request) => MixedDates(Selectors(request));

		private static List<(string Path, string Text)> Selectors(QueryRequest request)
		{
			var found = new List<(string Path, string Text)>();
			Let(request.Let, found);
			Filters(request.Filters, "filters", found);
			for (var i = 0; i < request.Order.Count; i++)
				Add(request.Order[i]?.Field, $"order[{i}].field", found);
			return found;
		}

		public static string Hint(TableRequest request, DataError error) => Describe(Selectors(request), error);

		/// <summary>The selectors that use both <c>DateTime</c> and <c>UtcDateTime</c>, or nothing.</summary>
		public static string MixedDates(TableRequest request) => MixedDates(Selectors(request));

		private static List<(string Path, string Text)> Selectors(TableRequest request)
		{
			var found = new List<(string Path, string Text)>();
			Let(request.Let, found);
			Filters(request.Filters, "filters", found);
			for (var i = 0; i < request.GroupBy.Count; i++)
				Add(request.GroupBy[i], $"groupBy[{i}]", found);
			for (var i = 0; i < request.Columns.Count; i++)
				Add(request.Columns[i], $"columns[{i}]", found);
			Filters(request.Having, "having", found);
			for (var i = 0; i < request.Order.Count; i++)
				Add(request.Order[i]?.Field, $"order[{i}].field", found);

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
			return found;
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
						Add(condition.Field, $"{path}[{i}].field", found);
						break;
					case GroupNode group:
						Filters(group.Filters, $"{path}[{i}].filters", found);
						break;
				}
			}
		}

		private static void Add(string? text, string path, List<(string, string)> found)
		{
			if (text is not null)
				found.Add((path, text));
		}

		private static string Describe(List<(string Path, string Text)> all, DataError error)
		{
			var (pattern, what) = error switch
			{
				DataError.DateOutOfRange => (DateAdd(), "date functions"),
				DataError.DigitsOutOfRange => (Round(), "Round() calls"),
				DataError.InvalidArgument => (PartialFunction(), "calls that can do it"),
				DataError.NestedAggregate or DataError.AggregateReadsRoot => (RootReference(), "uses of $root"),
				_ => (Cast(), "casts"),
			};
			var hint = List(all, what, text => pattern.IsMatch(text));
			// The count of Take and Skip is read on the group itself, so an aggregate there needs no $root.
			if (error == DataError.NestedAggregate && hint.Length == 0)
				return List(all, "Take() and Skip() calls with a computed count", text => ComputedCount().IsMatch(text));
			// PostgreSQL gives a time of day out of range the same code as a date.
			if (error == DataError.DateOutOfRange)
				return hint + List([.. all.Where(f => HasLongDuration(f.Text))], LongDurations, _ => true);
			return error == DataError.Overflow
				? hint + List(all, "Exp() and Pow() calls", text => Growth().IsMatch(text)) + List(all, "Round() calls with computed digits, which can do it too", HasComputedDigits)
				: hint;
		}

		private static string MixedDates(List<(string Path, string Text)> all) => List(all, "selectors with both", text => LocalClock().IsMatch(text) && UtcClock().IsMatch(text));

		private static string List(List<(string Path, string Text)> all, string what, Func<string, bool> matches)
		{
			var found = all.Where(f => matches(Quoted().Replace(f.Text, "\"\""))).ToList();
			if (found.Count == 0)
				return string.Empty;
			var listed = string.Join(", ", found.Take(MaxListed).Select(f => $"'{f.Text}' at {f.Path}"));
			var more = found.Count > MaxListed ? $", and {found.Count - MaxListed} more" : string.Empty;
			return $" The request's {what}: {listed}{more}.";
		}

		/// <summary>Whether <paramref name="hint"/> is about durations alone: no date function in the request can be the cause.</summary>
		public static bool IsOfDurations(string hint) => hint.StartsWith($" The request's {LongDurations}", StringComparison.Ordinal);

		private static bool HasLongDuration(string text) => Duration().Matches(text)
			.Any(d => TimeSpan.TryParse(d.Groups[1].Value, CultureInfo.InvariantCulture, out var value) && (value < TimeSpan.Zero || value > TimeSpan.FromDays(1)));

		private static bool HasComputedDigits(string text) => Round().Matches(text).Any(round =>
		{
			var start = round.Index + round.Length;
			var (depth, last, arguments) = (0, start, 1);
			for (var i = start; i < text.Length; i++)
			{
				if (text[i] == '(')
					depth++;
				else if (text[i] == ')' && depth-- == 0)
				{
					var piped = text[..round.Index].TrimEnd().EndsWith(SelectorDefaults.PropertyDelimiter, StringComparison.Ordinal);
					var digits = text[last..i].Trim();
					return arguments + (piped ? 1 : 0) > 1 && digits.Length > 0 && !digits.All(char.IsAsciiDigit);
				}
				else if (text[i] == ',' && depth == 0)
				{
					arguments++;
					last = i + 1;
				}
			}
			return false;
		});

		[GeneratedRegex("""(?<![\w.])TimeSpan\(\s*"([^"]*)"\s*\)""", RegexOptions.IgnoreCase)]
		private static partial Regex Duration();

		[GeneratedRegex($@"(?<![\w.])(?:{SelectorDefaults.ToInt}|{SelectorDefaults.ToLong})\s*\(", RegexOptions.IgnoreCase)]
		private static partial Regex Cast();

		[GeneratedRegex($@"(?<![\w.])(?:{SelectorDefaults.DateAddYears}|{SelectorDefaults.DateAddMonths}|{SelectorDefaults.DateAddDays}|{SelectorDefaults.DateAddHours}|{SelectorDefaults.DateAddMinutes}|{SelectorDefaults.DateAddSeconds}|{SelectorDefaults.DateAddMilliseconds})\s*\(", RegexOptions.IgnoreCase)]
		private static partial Regex DateAdd();

		[GeneratedRegex($@"(?<![\w.]){SelectorDefaults.MathRound}\s*\(", RegexOptions.IgnoreCase)]
		private static partial Regex Round();

		[GeneratedRegex($@"(?<![\w.])(?:{SelectorDefaults.MathSqrt}|{SelectorDefaults.MathLog}|{SelectorDefaults.MathLog10}|{SelectorDefaults.MathPower}|{SelectorDefaults.StringSubstring})\s*\(", RegexOptions.IgnoreCase)]
		private static partial Regex PartialFunction();

		[GeneratedRegex($@"(?<![\w.])(?:{SelectorDefaults.MathExp}|{SelectorDefaults.MathPower})\s*\(", RegexOptions.IgnoreCase)]
		private static partial Regex Growth();

		[GeneratedRegex(@"\$root(?!\w)")]
		private static partial Regex RootReference();

		[GeneratedRegex($@"(?<![\w.])(?:{SelectorDefaults.FilterTake}|{SelectorDefaults.FilterSkip})\s*\([^)]*\(", RegexOptions.IgnoreCase)]
		private static partial Regex ComputedCount();

		[GeneratedRegex(@"\.DateTime\b(?!\s*\()", RegexOptions.IgnoreCase)]
		private static partial Regex LocalClock();

		[GeneratedRegex(@"\.UtcDateTime\b", RegexOptions.IgnoreCase)]
		private static partial Regex UtcClock();

		[GeneratedRegex("\"[^\"]*\"")]
		private static partial Regex Quoted();
	}
}
