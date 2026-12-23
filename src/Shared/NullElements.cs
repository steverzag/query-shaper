using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class NullElements
	{
		public static SelectorPolicy Fold(SelectorPolicy policy) => new[] { SelectorDefaults.ElementFirst, SelectorDefaults.ElementLast, SelectorDefaults.ElementAtIndex }
			.Aggregate(policy, (result, name) => result.RewriteBuiltIn(name, _ => true, Fold));

		private static Expression Fold(Expression built)
			=> built is MethodCallExpression { Arguments: [var rows, ..] } && AreNull(rows) ? Expression.Constant(null, built.Type) : built;

		private static bool AreNull(Expression rows)
		{
			while (rows is MethodCallExpression { Arguments: [var source, ..] } call && call.Method.DeclaringType == typeof(Enumerable))
			{
				switch (call.Method.Name)
				{
					case nameof(Enumerable.Select):
						return call.Arguments[1] is LambdaExpression { Body: var value } && IsNull(value);
					case nameof(Enumerable.Where) or nameof(Enumerable.Take) or nameof(Enumerable.Skip) or nameof(Enumerable.Distinct)
						or nameof(Enumerable.OrderBy) or nameof(Enumerable.OrderByDescending) or nameof(Enumerable.ThenBy) or nameof(Enumerable.ThenByDescending):
						rows = source;
						break;
					default:
						return false;
				}
			}
			return false;
		}

		private static bool IsNull(Expression value) => value switch
		{
			ConstantExpression { Value: null } => true,
			UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert => CanBeNull(convert.Type) && IsNull(convert.Operand),
			ConditionalExpression condition => Known(condition.Test) switch
			{
				true => IsNull(condition.IfTrue),
				false => IsNull(condition.IfFalse),
				null => IsNull(condition.IfTrue) && IsNull(condition.IfFalse),
			},
			_ => false,
		};

		private static bool CanBeNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

		private static bool? Known(Expression test) => test switch
		{
			BinaryExpression { NodeType: ExpressionType.Equal, Right: ConstantExpression { Value: null } } isNull when IsNull(isNull.Left) => true,
			_ when Written.Only(test) => Expression.Lambda<Func<bool>>(test).Compile(preferInterpretation: true)(),
			_ => null,
		};

		private sealed class Written : ExpressionVisitor
		{
			private bool _other;

			public static bool Only(Expression expression)
			{
				var visitor = new Written();
				visitor.Visit(expression);
				return !visitor._other;
			}

			public override Expression? Visit(Expression? node)
			{
				// A literal sent as a parameter.
				if (node is MemberExpression { Expression: ConstantExpression } parameter && (Nullable.GetUnderlyingType(parameter.Type) ?? parameter.Type).IsAssignableTo(typeof(IConvertible)))
					return node;

				if (node is null or ConstantExpression { Value: null or IConvertible } or UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.Negate }
					or BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual or ExpressionType.LessThan or ExpressionType.LessThanOrEqual
						or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual or ExpressionType.AndAlso or ExpressionType.OrElse
						or ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply })
					return base.Visit(node);

				_other = true;
				return node;
			}
		}
	}
}
