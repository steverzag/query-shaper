using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	// Finds the values that are the same for every row, even when they name a field: "1 > 0", "Id / 0", "If(1 > 0, 1, Id)".
	internal static class ConstantValues
	{
		public static Expression Settle(Expression value, string path)
		{
			if (InMemoryFunctions.HasMarker(value))
				return value;

			var folded = new Folder().Visit(value)!;
			if (FreeParameters.Of(folded).Count > 0)
				return value;
			if (InMemoryFunctions.IsLiteral(folded) || NotComputable.Finds(folded))
				return folded;

			try
			{
				return Literal(Evaluate(CheckedValues.WrapValue(folded, path)), value.Type);
			}
			catch (Exception ex) when (ex is NotSupportedException or NotImplementedException)
			{
				return value;
			}
			catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or ArithmeticException or InvalidOperationException or NullReferenceException)
			{
				throw new QueryRequestException(path, DataErrors.Recognize(ex, []) is { } error ? DataErrors.Detail(error) : LibraryMessages.Of(ex, "This value can't be computed."), ex);
			}
		}

		public static bool IsConstant(Expression settled) => InMemoryFunctions.IsLiteral(settled);

		public static bool IsAlwaysNull(Expression value)
			=> (!value.Type.IsValueType || Nullable.GetUnderlyingType(value.Type) is not null) && Folder.IsNull(new Folder().Visit(value)!);

		private static Expression Literal(object? value, Type type)
			=> value is null ? Expression.Constant(null, type) : ParameterHolder.Parameter(value, type);

		private static object? Evaluate(Expression value)
			=> Expression.Lambda<Func<object?>>(Expression.Convert(CheckedArithmetic.Instance.Visit(value)!, typeof(object))).Compile(preferInterpretation: true)();

		private sealed class Folder : ExpressionVisitor
		{
			protected override Expression VisitExtension(Expression node) => node;

			protected override Expression VisitConditional(ConditionalExpression node)
			{
				var test = Visit(node.Test);
				if (TryEvaluate(test, out var value) && value is bool passes)
					return Visit(passes ? node.IfTrue : node.IfFalse);
				return node.Update(test, Visit(node.IfTrue), Visit(node.IfFalse));
			}

			protected override Expression VisitBinary(BinaryExpression node)
			{
				if (node.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse && node.Type == typeof(bool))
					return Logical(node);

				var left = Visit(node.Left);
				var right = Visit(node.Right);
				if (node.NodeType == ExpressionType.Coalesce && node.Conversion is null && TryEvaluate(left, out var first))
					return As(first is null ? right : left, node.Type);
				if (node.IsLifted && (IsNull(left) || IsNull(right)))
				{
					if (node.NodeType is ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply or ExpressionType.Divide)
						return Expression.Constant(null, node.Type);
					if (node.NodeType is ExpressionType.LessThan or ExpressionType.LessThanOrEqual or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual)
						return node.IsLiftedToNull ? Expression.Constant(null, node.Type) : Expression.Constant(false);
				}
				return node.Update(left, node.Conversion, right);
			}

			private Expression Logical(BinaryExpression node)
			{
				var settles = node.NodeType == ExpressionType.OrElse;
				var left = Visit(node.Left);
				if (TryEvaluate(left, out var first) && first is bool leftValue)
					return leftValue == settles ? Expression.Constant(settles) : Visit(node.Right);

				var right = Visit(node.Right);
				if (TryEvaluate(right, out var second) && second is bool rightValue)
					return rightValue == settles ? Expression.Constant(settles) : left;
				return node.Update(left, node.Conversion, right);
			}

			private static Expression As(Expression value, Type type) => value.Type == type ? value : Expression.Convert(value, type);

			public static bool IsNull(Expression value) => TryEvaluate(value, out var result) && result is null;

			private static bool TryEvaluate(Expression value, out object? result)
			{
				if (value is ConstantExpression constant)
				{
					result = constant.Value;
					return true;
				}

				result = null;
				if (FreeParameters.Of(value).Count > 0 || NotComputable.Finds(value))
					return false;

				try
				{
					result = Evaluate(value);
					return true;
				}
				catch (Exception)
				{
					return false;
				}
			}
		}

		// Left to whatever runs the query: a query, a value that changes each time it's read, and a call this library doesn't know.
		private sealed class NotComputable : ExpressionVisitor
		{
			private static readonly HashSet<Assembly> Known =
				[typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(Regex).Assembly, typeof(PropertySelector).Assembly, typeof(ConstantValues).Assembly];

			private bool _found;

			public static bool Finds(Expression expression)
			{
				var finder = new NotComputable();
				finder.Visit(expression);
				return finder._found;
			}

			public override Expression? Visit(Expression? node)
			{
				if (node is not null && typeof(IQueryable).IsAssignableFrom(node.Type))
					_found = true;
				return _found ? node : base.Visit(node);
			}

			protected override Expression VisitMember(MemberExpression node)
			{
				_found |= ClockOnce.IsClock(node) || (node.Expression is null && !IsKnown(node.Member));
				return base.VisitMember(node);
			}

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				_found |= !IsKnown(node.Method) || IsRandom(node.Method);
				return base.VisitMethodCall(node);
			}

			private static bool IsKnown(MemberInfo member) => member.DeclaringType is { } type && Known.Contains(type.Assembly);

			private static bool IsRandom(MethodInfo method)
				=> method.DeclaringType == typeof(Random)
					|| (method.DeclaringType == typeof(Guid) && method.Name is nameof(Guid.NewGuid) or nameof(Guid.CreateVersion7));
		}
	}
}
