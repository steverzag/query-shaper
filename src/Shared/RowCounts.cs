using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class RowCounts
	{
		public static SelectorPolicy AtLeastZero(SelectorPolicy policy) => new[] { SelectorDefaults.FilterTake, SelectorDefaults.FilterSkip }
			.Aggregate(policy, (result, name) => result.RewriteBuiltIn(name, _ => true, AtLeastZero));

		private static Expression AtLeastZero(Expression built)
		{
			if (built is not MethodCallExpression { Arguments: [var rows, var count] } call || count is ConstantExpression)
				return built;

			var zero = Expression.Constant(0);
			return call.Update(call.Object, [rows, Expression.Condition(Expression.LessThan(count, zero), zero, count)]);
		}
	}
}
