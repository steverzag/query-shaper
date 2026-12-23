using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal static class WholeRows
	{
		public static bool Is(Type type)
		{
			var row = Nullable.GetUnderlyingType(type) ?? type;
			return row == typeof(UnionRow) || row == typeof(TextRow) || IsPair(row);
		}

		private static bool IsPair(Type type)
			=> type.IsGenericType && type.GetGenericTypeDefinition() is var pair && (pair == typeof(JoinRow<,>) || pair == typeof(LeftJoinRow<,>) || pair == typeof(BlendRow<,>));

		public static string? Problem(Type type)
			=> Is(type) ? $"it's a whole row, not one value. Name the column to read from it, as in '{SelectorDefaults.ElementFirst}()|Name'." : null;

		/// <summary>
		/// Refuses, in a database, an aggregate over the distinct rows of a group. EF Core writes <c>Distinct()</c> into the aggregate
		/// itself: <c>COUNT(DISTINCT *)</c>, which no database runs, or <c>SUM(DISTINCT x)</c>, which adds each value once, not each row.
		/// </summary>
		public static SelectorPolicy DistinctRefused { get; } = new[]
		{
			SelectorDefaults.CountAggregateFunction, SelectorDefaults.LongCountAggregateFunction, SelectorDefaults.CountDistinctAggregateFunction,
			SelectorDefaults.SumAggregateFunction, SelectorDefaults.AvgAggregateFunction,
		}.Aggregate(SelectorPolicy.All, (policy, name) => policy.RewriteBuiltIn(name, _ => true, built => ReadsDistinctRows(built)
			? throw new SelectorParseException(
				$"'{name}' can't read the distinct whole rows of a join or a union in the database. Pick a column first, as in '{SelectorDefaults.ProjectSelect}(Name)|{SelectorDefaults.FilterDistinct}()|{SelectorDefaults.CountAggregateFunction}()', or read every row, without '{SelectorDefaults.FilterDistinct}()'.", name)
			: built));

		/// <summary>
		/// In memory, compares the rows a <c>Distinct()</c> reads by their columns. Each is an object of its own, so C#'s
		/// <c>Distinct()</c> would drop none.
		/// </summary>
		public static SelectorPolicy DistinctByColumns { get; } = new[] { SelectorDefaults.FilterDistinct, SelectorDefaults.CountDistinctAggregateFunction }
			.Aggregate(SelectorPolicy.All, (policy, name) => policy.RewriteBuiltIn(name, _ => true, CompareRows.Instance.Visit));

		private sealed class CompareRows : ExpressionVisitor
		{
			public static readonly CompareRows Instance = new();

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				var visited = base.VisitMethodCall(node);
				if (visited is not MethodCallExpression { Method: { Name: nameof(Enumerable.Distinct) } method, Arguments: [var rows] } || method.GetGenericArguments() is not [var row] || !Is(row))
					return visited;

				var comparer = Expression.Constant(WholeRowComparer.For(row), typeof(IEqualityComparer<>).MakeGenericType(row));
				return method.DeclaringType == typeof(Enumerable) || method.DeclaringType == typeof(Queryable)
					? Expression.Call(method.DeclaringType, nameof(Enumerable.Distinct), [row], rows, comparer)
					: visited;
			}
		}

		private static bool ReadsDistinctRows(Expression built)
		{
			while (built is UnaryExpression { NodeType: ExpressionType.Convert } convert)
				built = convert.Operand;

			var distinct = false;
			while (built is MethodCallExpression { Arguments: [var source, ..] } call && (call.Method.DeclaringType == typeof(Enumerable) || call.Method.DeclaringType == typeof(Queryable)))
			{
				switch (call.Method.Name)
				{
					case nameof(Enumerable.Take) or nameof(Enumerable.Skip):
						return false;
					case nameof(Enumerable.Distinct):
						if (!Is(call.Method.GetGenericArguments()[0]))
							return false;
						distinct = true;
						break;
				}
				built = source;
			}
			return distinct;
		}
	}
}
