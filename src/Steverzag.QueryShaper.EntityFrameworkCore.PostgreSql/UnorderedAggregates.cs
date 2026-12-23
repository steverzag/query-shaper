using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// Drops the order of the rows an aggregate reads, which can't change its value. Npgsql writes it into the aggregate, and
	/// PostgreSQL refuses <c>COUNT(* ORDER BY …)</c>, and a <c>DISTINCT</c> ordered by anything but its own value.
	/// </summary>
	internal static class UnorderedAggregates
	{
		public static SelectorPolicy DropOrder(SelectorPolicy policy) => new[]
		{
			SelectorDefaults.CountAggregateFunction, SelectorDefaults.LongCountAggregateFunction, SelectorDefaults.CountDistinctAggregateFunction,
			SelectorDefaults.SumAggregateFunction, SelectorDefaults.AvgAggregateFunction,
			SelectorDefaults.MaxAggregateFunction, SelectorDefaults.MinAggregateFunction,
		}.Aggregate(policy, (result, name) => result.RewriteBuiltIn(name, _ => true, Aggregate));

		private static Expression Aggregate(Expression built) => built switch
		{
			UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert => convert.Update(Aggregate(convert.Operand)),
			MethodCallExpression { Arguments: [var rows, ..] } call when IsLinq(call) => WithRows(call, Rows(rows)),
			_ => built,
		};

		private static Expression Rows(Expression rows)
		{
			if (rows is not MethodCallExpression { Arguments: [var source, ..] } call || !IsLinq(call))
				return rows;

			return call.Method.Name switch
			{
				nameof(Enumerable.OrderBy) or nameof(Enumerable.OrderByDescending) or nameof(Enumerable.ThenBy) or nameof(Enumerable.ThenByDescending) => Rows(source),
				nameof(Enumerable.Where) or nameof(Enumerable.Select) or nameof(Enumerable.Distinct) => WithRows(call, Rows(source)),
				_ => rows, // Take, Skip and the rest can pick other rows in another order.
			};
		}

		private static MethodCallExpression WithRows(MethodCallExpression call, Expression rows) => call.Update(call.Object, [rows, .. call.Arguments.Skip(1)]);

		private static bool IsLinq(MethodCallExpression call) => call.Method.DeclaringType == typeof(Enumerable) || call.Method.DeclaringType == typeof(Queryable);
	}
}
