using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper
{
	// Names the part of the request an expression comes from, for rows in memory: CheckedValues reads it.
	internal static class RequestPart
	{
		private static readonly MethodInfo AtMethod = ((Func<object, string, object>)At<object>).Method.GetGenericMethodDefinition();

		internal static Expression Mark(Expression value, string? path)
			=> path is null ? value : Expression.Call(AtMethod.MakeGenericMethod(value.Type), value, Expression.Constant(path));

		internal static bool TryRead(MethodCallExpression node, out Expression value, out string path)
		{
			var found = node.Method.IsGenericMethod && node.Method.GetGenericMethodDefinition() == AtMethod;
			(value, path) = found ? (node.Arguments[0], (string)((ConstantExpression)node.Arguments[1]).Value!) : (node, "");
			return found;
		}

		private static T At<T>(T value, string path) => value;
	}
}
