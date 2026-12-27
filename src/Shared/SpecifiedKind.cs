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
		public static Expression As(DateTimeKind kind, Expression date) => OnEach(date, d => Expression.Call(SpecifyKind, d, Expression.Constant(kind)));

		// On each date the value can be, with what's added to it, since Npgsql can't tell the type of a CASE. A null stays null.
		private static Expression OnEach(Expression date, Func<Expression, Expression> change) => date switch
		{
			ConstantExpression { Value: null } => date,
			UnaryExpression { NodeType: ExpressionType.Convert } convert when IsDateTime(convert.Operand.Type) => convert.Update(OnEach(convert.Operand, change)),
			ConditionalExpression choice => choice.Update(choice.Test, OnEach(choice.IfTrue, change), OnEach(choice.IfFalse, change)),
			BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => coalesce.Update(OnEach(coalesce.Left, change), coalesce.Conversion, OnEach(coalesce.Right, change)),
			MethodCallExpression { Object: { } start } call when start.Type == typeof(DateTime) => OnEach(start, d => change(call.Update(d, call.Arguments))),
			MemberExpression { Expression: { } start } member when start.Type == typeof(DateTime) => OnEach(start, d => change(member.Update(d))),
			// Only read where it isn't null, so the date in its null guard will do.
			MemberExpression { Expression: { } maybe } when maybe.Type == typeof(DateTime?) && OnlyDate(maybe) is { } only => OnEach(only, change),
			MemberExpression { Expression: ConditionalExpression or BinaryExpression } value when value.Expression.Type == typeof(DateTime?) => value.Update(OnEach(value.Expression, change)),
			_ when date.Type == typeof(DateTime) => change(date),
			_ => Expression.Convert(change(Expression.Property(date, nameof(Nullable<DateTime>.Value))), date.Type),
		};

		private static Expression? OnlyDate(Expression maybe) => maybe switch
		{
			UnaryExpression { NodeType: ExpressionType.Convert } convert when convert.Operand.Type == typeof(DateTime) => convert.Operand,
			ConditionalExpression { IfTrue: ConstantExpression { Value: null } } guarded => OnlyDate(guarded.IfFalse),
			ConditionalExpression { IfFalse: ConstantExpression { Value: null } } guarded => OnlyDate(guarded.IfTrue),
			_ => null,
		};

		public static bool IsDateTime(Type type) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(DateTime);
	}
}
