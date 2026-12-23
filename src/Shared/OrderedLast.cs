using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	// EF Core runs Last() by reversing the order, so it throws on rows nothing orders; Distinct() loses the order before it.
	internal static class OrderedLast
	{
		public static SelectorPolicy RequireOrder(SelectorPolicy policy) => policy.RewriteBuiltIn(SelectorDefaults.ElementLast, _ => true, built =>
			built is MethodCallExpression { Arguments: [var rows, ..] } && !IsOrdered(rows)
				? throw new SelectorParseException($"'{SelectorDefaults.ElementLast}' needs rows in an order in this database. Write one before it: '{SelectorDefaults.OrderAscending}(…)|{SelectorDefaults.ElementLast}()'.", SelectorDefaults.ElementLast)
				: built);

		private static bool IsOrdered(Expression rows)
		{
			while (rows is MethodCallExpression { Arguments: [var source, ..] } call)
			{
				if (call.Method.DeclaringType != typeof(Enumerable) && call.Method.DeclaringType != typeof(Queryable))
					return true; // A function of the app's: EF Core decides.
				switch (call.Method.Name)
				{
					case nameof(Enumerable.OrderBy) or nameof(Enumerable.OrderByDescending) or nameof(Enumerable.ThenBy) or nameof(Enumerable.ThenByDescending):
						return true;
					case nameof(Enumerable.Distinct):
						return false;
				}
				rows = source;
			}
			return false;
		}
	}
}
