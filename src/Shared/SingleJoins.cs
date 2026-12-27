using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	// Join("-", Name) is Name: SQL Server's CONCAT_WS, which EF Core writes, takes two values or more. A null joins as an empty text.
	internal static class SingleJoins
	{
		public static SelectorPolicy AsValue(SelectorPolicy policy) => policy.RewriteBuiltIn(SelectorDefaults.StringJoin, _ => true, built =>
			built is MethodCallExpression { Arguments: [_, NewArrayExpression { Expressions: [var only] }] } call && call.Method.DeclaringType == typeof(string)
				? only is ConstantExpression { Value: not null } ? only : Expression.Coalesce(only, Expression.Constant(string.Empty))
				: built);
	}
}
