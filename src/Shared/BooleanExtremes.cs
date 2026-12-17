using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	// Max and Min of a bool, for a database with no such aggregate: of 1 and 0, cast back.
	internal static class BooleanExtremes
	{
		private static readonly MethodInfo ToBoolean = typeof(Convert).GetMethod(nameof(Convert.ToBoolean), [typeof(int)])!;

		public static Expression Rewrite(Expression built)
		{
			if (built.Type != typeof(bool?)
				|| built is not MethodCallExpression { Arguments: [MethodCallExpression { Method.Name: nameof(Enumerable.Select), Arguments: [var rows, LambdaExpression value] }] } aggregate)
				return built;

			var numbers = Expression.Call(typeof(Enumerable), nameof(Enumerable.Select), [value.Parameters[0].Type, typeof(int?)],
				rows, Expression.Lambda(AsNumber(value.Body), value.Parameters));
			var extreme = Expression.Call(typeof(Enumerable).GetMethod(aggregate.Method.Name, [typeof(IEnumerable<int?>)])!, numbers);
			return Expression.Convert(Expression.Call(ToBoolean, Expression.Property(extreme, nameof(Nullable<int>.Value))), typeof(bool?));
		}

		private static Expression AsNumber(Expression value)
		{
			Expression one = Expression.Constant(1, typeof(int?)), zero = Expression.Constant(0, typeof(int?));
			if (value is UnaryExpression { NodeType: ExpressionType.Convert, Operand: var operand } && operand.Type == typeof(bool))
				return Expression.Condition(operand, one, zero);

			return Expression.Condition(Expression.Equal(value, Expression.Constant(null, typeof(bool?))), Expression.Constant(null, typeof(int?)),
				Expression.Condition(Expression.Equal(value, Expression.Constant(true, typeof(bool?))), one, zero));
		}
	}
}
