using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class ElementComparisons
	{
		public static SelectorPolicy AsConditions(SelectorPolicy policy) => policy
			.RewriteBuiltIn(SelectorDefaults.FilterAny, _ => true, built => Compared(built, ExpressionType.Equal) is var (rows, condition) ? Any(rows, condition)
				: Compared(built, ExpressionType.NotEqual) is var (others, different) ? Any(others, Negated(different))
				: built)
			.RewriteBuiltIn(SelectorDefaults.FilterAll, _ => true, built => Compared(built, ExpressionType.NotEqual) is var (rows, condition)
				? Expression.Not(Any(rows, Opposite(condition)))
				: built)
			.RewriteBuiltIn(SelectorDefaults.FilterWhere, _ => true, built => Compared(built, ExpressionType.NotEqual) is var (rows, condition)
				? Where(rows, Negated(condition))
				: built);

		private static (Expression Rows, LambdaExpression Condition)? Compared(Expression built, ExpressionType operation)
			=> built is MethodCallExpression { Arguments: [var rows, LambdaExpression { Body: BinaryExpression comparison } condition] }
				&& comparison.NodeType == operation && ParameterRead.In(comparison.Left, condition.Parameters[0]) && ParameterRead.In(comparison.Right, condition.Parameters[0])
				? (rows, condition)
				: null;

		private static LambdaExpression Opposite(LambdaExpression different)
		{
			var comparison = (BinaryExpression)different.Body;
			return Expression.Lambda(Expression.MakeBinary(ExpressionType.Equal, comparison.Left, comparison.Right), different.Parameters);
		}

		private static LambdaExpression Negated(LambdaExpression different) => Expression.Lambda(Expression.Not(Opposite(different).Body), different.Parameters);

		private static MethodCallExpression Any(Expression rows, LambdaExpression condition)
			=> Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [condition.Parameters[0].Type], Where(rows, condition));

		private static MethodCallExpression Where(Expression rows, LambdaExpression condition)
			=> Expression.Call(typeof(Enumerable), nameof(Enumerable.Where), [condition.Parameters[0].Type], rows, condition);

		private sealed class ParameterRead(ParameterExpression parameter) : ExpressionVisitor
		{
			private bool _found;

			public static bool In(Expression expression, ParameterExpression parameter)
			{
				var visitor = new ParameterRead(parameter);
				visitor.Visit(expression);
				return visitor._found;
			}

			protected override Expression VisitParameter(ParameterExpression node)
			{
				_found |= node == parameter;
				return node;
			}
		}
	}
}
