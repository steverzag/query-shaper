using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	// SQLite and SQL Server write a Guid in uppercase, and .NET and PostgreSQL in lowercase: a filter on its text would miss rows on SQLite.
	internal static class GuidText
	{
		public static SelectorPolicy InLowercase(SelectorPolicy policy) => policy.RewriteBuiltIn(SelectorDefaults.ToText, _ => true, Lowercase.Instance.Visit);

		private sealed class Lowercase : ExpressionVisitor
		{
			public static readonly Lowercase Instance = new();

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				var visited = base.VisitMethodCall(node);
				return visited is MethodCallExpression { Method.Name: nameof(ToString), Object: { } value } && value.Type == typeof(Guid)
					? Expression.Call(visited, typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!)
					: visited;
			}
		}
	}
}
