using System.Linq.Expressions;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// <c>DateOnly.FromDateTime</c> and <c>TimeOnly.FromDateTime</c> over a value that can be null, such as <c>PaidAt.UtcDateTime</c>. The value is a
	/// condition, <c>PaidAt == null ? null : PaidAt.Value.UtcDateTime</c>, and Npgsql can't tell whether a condition is a <c>timestamp</c> or a
	/// <c>timestamptz</c>, so it throws. Here the function goes inside each branch, where the type is known.
	/// </summary>
	internal static class NullableDates
	{
		public static Expression IntoBranches(Expression built)
		{
			if (built is not MethodCallExpression { Object: null, Arguments: [var date] } call || date.Type != typeof(DateTime))
				return built;

			var result = typeof(Nullable<>).MakeGenericType(call.Type);
			var mapped = Map(date, value => Expression.Convert(call.Update(null, [value]), result), result);
			return mapped is ConditionalExpression ? Expression.Property(mapped, nameof(Nullable<int>.Value)) : built;
		}

		private static Expression Map(Expression date, Func<Expression, Expression> apply, Type result) => date switch
		{
			ConditionalExpression condition => Expression.Condition(condition.Test, Map(condition.IfTrue, apply, result), Map(condition.IfFalse, apply, result), result),
			ConstantExpression { Value: null } or DefaultExpression when Nullable.GetUnderlyingType(date.Type) is not null => Expression.Constant(null, result),
			MemberExpression { Member.Name: nameof(Nullable<int>.Value), Expression: { } nullable } when nullable.Type == typeof(DateTime?) => Map(nullable, apply, result),
			UnaryExpression { NodeType: ExpressionType.Convert, Operand: var operand } when (Nullable.GetUnderlyingType(operand.Type) ?? operand.Type) == typeof(DateTime) => Map(operand, apply, result),
			// AddHours and the like, over a condition of their own.
			MethodCallExpression { Object: { } target } add when target.Type == typeof(DateTime) && add.Type == typeof(DateTime)
				=> Map(target, value => apply(add.Update(value, add.Arguments)), result),
			_ => apply(date.Type == typeof(DateTime) ? date : Expression.Property(date, nameof(Nullable<int>.Value))),
		};
	}
}
