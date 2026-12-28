using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper
{
	internal static class SpecifiedKind
	{
		private static readonly MethodInfo SpecifyKind = typeof(DateTime).GetMethod(nameof(DateTime.SpecifyKind))!;

		/// <summary>The kind <c>SpecifyKind</c> gives, or <see langword="null"/> for any other expression.</summary>
		public static DateTimeKind? Of(Expression value)
			=> value is MethodCallExpression { Arguments: [_, ConstantExpression { Value: DateTimeKind kind }] } call && call.Method == SpecifyKind ? kind : null;

		/// <summary>The date with that kind and the same clock time.</summary>
		public static Expression As(DateTimeKind kind, Expression date) => OnEach(date, d => Expression.Call(SpecifyKind, d, Expression.Constant(kind)), typeof(DateTime));

		/// <summary>The change on each date the value can be, since Npgsql can't tell the type of a CASE. A null stays null.</summary>
		public static Expression OnEach(Expression date, Func<Expression, Expression> change, Type result)
		{
			var orNull = typeof(Nullable<>).MakeGenericType(result);
			return Each(date, change);

			Expression Each(Expression date, Func<Expression, Expression> change) => date switch
			{
				ConstantExpression { Value: null } => Expression.Constant(null, orNull),
				UnaryExpression { NodeType: ExpressionType.Convert } convert when IsDateTime(convert.Operand.Type)
					=> Expression.Convert(Each(convert.Operand, change), convert.Type == typeof(DateTime) ? result : orNull),
				ConditionalExpression choice => Expression.Condition(choice.Test, Each(choice.IfTrue, change), Each(choice.IfFalse, change)),
				BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => Expression.Coalesce(Each(coalesce.Left, change), Each(coalesce.Right, change)),
				MethodCallExpression { Object: { } start } call when start.Type == typeof(DateTime) => Each(start, d => change(call.Update(d, call.Arguments))),
				MemberExpression { Expression: { } start } member when start.Type == typeof(DateTime) => Each(start, d => change(member.Update(d))),
				// Only read where it isn't null, so the date in its null guard will do.
				MemberExpression { Expression: { } maybe } when maybe.Type == typeof(DateTime?) && OnlyDate(maybe) is { } only => Each(only, change),
				MemberExpression { Expression: { } maybe } when maybe.Type == typeof(DateTime?) && IsChoice(maybe) => Expression.Property(Each(maybe, change), nameof(Nullable<DateTime>.Value)),
				_ when date.Type == typeof(DateTime) => change(date),
				_ => Expression.Convert(change(Expression.Property(date, nameof(Nullable<DateTime>.Value))), orNull),
			};
		}

		public static bool IsChoice(Expression date) => date switch
		{
			ConditionalExpression or BinaryExpression { NodeType: ExpressionType.Coalesce } => true,
			UnaryExpression { NodeType: ExpressionType.Convert } convert => IsChoice(convert.Operand),
			MethodCallExpression { Object: { } start } when start.Type == typeof(DateTime) => IsChoice(start),
			MemberExpression { Expression: { } start } when IsDateTime(start.Type) => IsChoice(start),
			_ => false,
		};

		private static Expression? OnlyDate(Expression maybe) => maybe switch
		{
			UnaryExpression { NodeType: ExpressionType.Convert } convert when convert.Operand.Type == typeof(DateTime) => convert.Operand,
			ConditionalExpression { IfTrue: ConstantExpression { Value: null } } guarded => OnlyDate(guarded.IfFalse),
			ConditionalExpression { IfFalse: ConstantExpression { Value: null } } guarded => OnlyDate(guarded.IfTrue),
			_ => null,
		};

		public static DateTime? Sent(Expression date)
			=> date is MemberExpression { Expression: ConstantExpression { Value: { } holder }, Member: PropertyInfo value } && IsDateTime(date.Type)
				// QueryShaper's own holder, and PropertySelectors', which is internal.
				&& holder.GetType() is { IsGenericType: true, Name: "ParameterHolder`1" or "ParameterValue`1" }
				&& value.GetValue(holder) is DateTime { Kind: not DateTimeKind.Local } sent
				? sent
				: null;

		public static bool IsDateTime(Type type) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(DateTime);
	}
}
