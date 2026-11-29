using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal sealed class DoubleRoundingAsDecimalInterceptor : IQueryExpressionInterceptor
	{
		public static DoubleRoundingAsDecimalInterceptor Instance { get; } = new();

		private DoubleRoundingAsDecimalInterceptor() { }

		public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
			=> eventData.Context?.Database.ProviderName == ProviderNames.PostgreSql
				? Rewriter.Instance.Visit(queryExpression)
				: queryExpression;

		private sealed class Rewriter : ExpressionVisitor
		{
			public static readonly Rewriter Instance = new();

			private static readonly MethodInfo DoubleRound = typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!;
			private static readonly MethodInfo DecimalRound = typeof(Math).GetMethod(nameof(Math.Round), [typeof(decimal), typeof(int)])!;

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				var visited = (MethodCallExpression)base.VisitMethodCall(node);
				if (visited.Method != DoubleRound)
					return visited;

				var asDecimal = Expression.Call(DecimalRound, Expression.Convert(visited.Arguments[0], typeof(decimal)), visited.Arguments[1]);
				return Expression.Convert(asDecimal, typeof(double));
			}
		}
	}
}
