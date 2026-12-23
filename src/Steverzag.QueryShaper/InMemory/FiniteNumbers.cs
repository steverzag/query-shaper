using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper
{
	// A real number computed from finite ones that is NaN or infinite is an error, as in a database; C# gives NaN or infinity.
	internal static class FiniteNumbers
	{
		private static readonly MethodInfo ArithmeticMethod = ((Func<double?, double?, double?, string, double?>)Arithmetic).Method;
		private static readonly MethodInfo FunctionMethod = ((Func<double?, string, string, double?, double?, string, double?>)Function).Method;
		private static readonly MethodInfo AggregateMethod = ((Func<double?, IEnumerable<double?>, string, string, double?>)Aggregate).Method;
		private static readonly MethodInfo SelectMethod = typeof(Enumerable).GetMethods()
			.Single(m => m.Name == nameof(Enumerable.Select) && m.GetParameters()[1].ParameterType.GetGenericArguments().Length == 2);

		public static bool IsReal(Type type) => (Nullable.GetUnderlyingType(type) ?? type) is var t && (t == typeof(double) || t == typeof(float));

		public static Expression Of(BinaryExpression node, string path)
		{
			if (!IsReal(node.Type) || node.NodeType is not (ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply or ExpressionType.Divide))
				return node;
			var left = Expression.Variable(node.Left.Type, "left");
			var right = Expression.Variable(node.Right.Type, "right");
			var check = Expression.Call(ArithmeticMethod, Real(node.Update(left, node.Conversion, right)), Real(left), Real(right), Expression.Constant(path));
			return Expression.Block([left, right], Expression.Assign(left, node.Left), Expression.Assign(right, node.Right), Expression.Convert(check, node.Type));
		}

		public static Expression Of(MethodCallExpression node, string path)
		{
			if (!IsReal(node.Type))
				return node;
			if (node.Method.DeclaringType == typeof(Math) || node.Method.DeclaringType == typeof(MathF))
				return Function(node, path);
			if ((node.Method.DeclaringType == typeof(Enumerable) || node.Method.DeclaringType == typeof(Queryable))
				&& node.Method.Name is nameof(Enumerable.Sum) or nameof(Enumerable.Average) && Values(node) is { } values)
				return Expression.Convert(Expression.Call(AggregateMethod, Real(node), values, Expression.Constant(OutOfRange(node.Method.Name, node.Type)), Expression.Constant(path)), node.Type);
			return node;
		}

		private static Expression Function(MethodCallExpression node, string path)
		{
			if (node.Arguments.Count is 0 or > 2 || !node.Arguments.All(a => IsReal(a.Type)))
				return node;
			var arguments = node.Arguments.Select((a, i) => Expression.Variable(a.Type, $"argument{i}")).ToList();
			var check = Expression.Call(FunctionMethod, Real(node.Update(null, arguments)), Expression.Constant(node.Method.Name), Expression.Constant(OutOfRange(node.Method.Name, node.Type)),
				Real(arguments[0]), arguments.Count == 2 ? Real(arguments[1]) : Expression.Constant(null, typeof(double?)), Expression.Constant(path));
			return Expression.Block(arguments, [.. node.Arguments.Select((a, i) => Expression.Assign(arguments[i], a)), Expression.Convert(check, node.Type)]);
		}

		// The values the aggregate reads, read again only when its result isn't finite.
		private static Expression? Values(MethodCallExpression node)
		{
			var source = node.Arguments[0];
			if (node.Arguments.Count == 1)
			{
				var element = source.Type.GetInterfaces().Append(source.Type)
					.FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
				if (element is null || !IsReal(element))
					return null;
				var value = Expression.Parameter(element, "value");
				return Select(source, Expression.Lambda(Real(value), value));
			}
			var selector = node.Arguments[1] is UnaryExpression { NodeType: ExpressionType.Quote, Operand: LambdaExpression quoted } ? quoted : node.Arguments[1] as LambdaExpression;
			return node.Arguments.Count == 2 && selector is { Parameters.Count: 1 } && IsReal(selector.Body.Type)
				? Select(source, Expression.Lambda(Real(selector.Body), selector.Parameters))
				: null;
		}

		private static string OutOfRange(string function, Type type)
			=> $"{function}() gives a number out of the range of a {((Nullable.GetUnderlyingType(type) ?? type) == typeof(float) ? "float" : "double")}.";

		private static Expression Select(Expression source, LambdaExpression selector)
			=> Expression.Call(SelectMethod.MakeGenericMethod(selector.Parameters[0].Type, typeof(double?)), source, selector);

		private static Expression Real(Expression value) => value.Type == typeof(double?) ? value : Expression.Convert(value, typeof(double?));

		private static bool Finite(double? value) => value is not { } v || double.IsFinite(v);

		private static double? Arithmetic(double? result, double? left, double? right, string path)
			=> Finite(result) || !Finite(left) || !Finite(right) ? result : throw Error(DataError.Overflow, path);

		// Like PostgreSQL: the logarithm of zero and zero to a negative power are a value the function can't take.
		private static double? Function(double? result, string name, string outOfRange, double? first, double? second, string path)
		{
			if (Finite(result) || !Finite(first) || !Finite(second))
				return result;
			var invalid = double.IsNaN(result!.Value) || name is nameof(Math.Log) or nameof(Math.Log10) or nameof(Math.Log2) || (name == nameof(Math.Pow) && first == 0);
			throw invalid ? Error(DataError.InvalidArgument, path) : new QueryRequestException(path, outOfRange, DataError.Overflow);
		}

		private static double? Aggregate(double? result, IEnumerable<double?> values, string outOfRange, string path)
			=> Finite(result) || !values.All(Finite) ? result : throw new QueryRequestException(path, outOfRange, DataError.Overflow);

		private static QueryRequestException Error(DataError error, string path) => new(path, DataErrors.Detail(error), error);
	}
}
