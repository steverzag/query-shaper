using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper
{
	internal sealed class OrdinalText : ExpressionVisitor
	{
		internal static readonly OrdinalText Instance = new();

		private static readonly Dictionary<string, MethodInfo> OrderWithComparer = typeof(Queryable).GetMethods()
			.Where(m => m.Name is nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending) or nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending)
				&& m.GetParameters().Length == 3)
			.ToDictionary(m => m.Name);

		private static readonly Dictionary<string, MethodInfo> ExtremeWithComparer = typeof(Enumerable).GetMethods()
			.Where(m => m.Name is nameof(Enumerable.Min) or nameof(Enumerable.Max) && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1
				&& m.GetParameters() is [_, { ParameterType: { IsGenericType: true } comparer }] && comparer.GetGenericTypeDefinition() == typeof(IComparer<>))
			.ToDictionary(m => m.Name, m => m.MakeGenericMethod(typeof(string)));

		private static readonly MethodInfo Compare = typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;
		private static readonly MethodInfo CompareOrdinal = typeof(string).GetMethod(nameof(string.CompareOrdinal), [typeof(string), typeof(string)])!;
		private static readonly MethodInfo StartsWith = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;
		private static readonly MethodInfo EndsWith = typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string)])!;
		private static readonly MethodInfo StartsWithComparison = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string), typeof(StringComparison)])!;
		private static readonly MethodInfo EndsWithComparison = typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string), typeof(StringComparison)])!;
		private static readonly MethodInfo IndexOf = typeof(string).GetMethod(nameof(string.IndexOf), [typeof(string)])!;
		private static readonly MethodInfo IndexOfComparison = typeof(string).GetMethod(nameof(string.IndexOf), [typeof(string), typeof(StringComparison)])!;
		private static readonly Expression Ordinal = Expression.Constant(StringComparison.Ordinal);

		protected override Expression VisitMethodCall(MethodCallExpression node)
		{
			var visited = (MethodCallExpression)base.VisitMethodCall(node);
			var method = visited.Method;
			if (method == Compare)
			{
				return Expression.Call(CompareOrdinal, visited.Arguments);
			}
			if (method == IndexOf)
			{
				return Expression.Call(visited.Object, IndexOfComparison, visited.Arguments[0], Ordinal);
			}
			if (method == StartsWith || method == EndsWith)
			{
				return Expression.Call(visited.Object, method == StartsWith ? StartsWithComparison : EndsWithComparison, visited.Arguments[0], Ordinal);
			}
			if (method.DeclaringType == typeof(Enumerable) && visited.Arguments.Count == 1 && method.IsGenericMethod
				&& method.GetGenericArguments()[0] == typeof(string) && ExtremeWithComparer.TryGetValue(method.Name, out var extreme))
			{
				return Expression.Call(extreme, visited.Arguments[0], Expression.Constant(StringComparer.Ordinal, typeof(IComparer<string>)));
			}
			if (method.DeclaringType == typeof(Queryable) && visited.Arguments.Count == 2 && OrderWithComparer.TryGetValue(method.Name, out var order))
			{
				var types = method.GetGenericArguments();
				object? comparer = types[1] == typeof(string) ? StringComparer.Ordinal
					: types[1] == typeof(object) ? ObjectComparer.Instance
					: null;
				if (comparer is not null)
				{
					return Expression.Call(order.MakeGenericMethod(types), visited.Arguments[0], visited.Arguments[1],
						Expression.Constant(comparer, typeof(IComparer<>).MakeGenericType(types[1])));
				}
			}
			return visited;
		}

		private sealed class ObjectComparer : IComparer<object?>
		{
			internal static readonly ObjectComparer Instance = new();

			public int Compare(object? x, object? y)
				=> x is string a && y is string b ? string.CompareOrdinal(a, b) : Comparer<object?>.Default.Compare(x, y);
		}
	}
}
