using System.Collections;
using System.Linq.Expressions;

namespace Steverzag.QueryShaper
{
	internal sealed class ParameterHolder<T>(T value)
	{
		public T Value { get; } = value;
	}

	internal static class ParameterHolder
	{
		internal static Expression Lowered(Expression text, System.Reflection.MethodInfo toLowerInvariant)
			=> text is MemberExpression { Expression: ConstantExpression { Value: ParameterHolder<string> holder } }
				? Parameter(holder.Value?.ToLowerInvariant(), typeof(string))
				: Expression.Call(text, toLowerInvariant);

		private static readonly HashSet<Type> InlinedListElementTypes = [typeof(TimeOnly), typeof(DateTimeOffset)];

		private static readonly HashSet<Type> ScalarParameterListElementTypes = [typeof(TimeSpan)];

		[ThreadStatic]
		private static IReadOnlySet<Type>? _inlined;

		[ThreadStatic]
		private static Func<Expression, DateTimeKind?>? _dateTimeKindOf;

		[ThreadStatic]
		private static Func<Expression, Expression>? _comparableDateTime;

		[ThreadStatic]
		private static Func<Expression, Expression>? _fullDateTime;

		[ThreadStatic]
		private static UnionDates? _unionDates;

		internal static T Using<T>(IReadOnlySet<Type> inlined, QueryPreset? preset, Func<T> build)
		{
			var (previous, previousKindOf, previousComparable, previousFull) = (_inlined, _dateTimeKindOf, _comparableDateTime, _fullDateTime);
			_inlined = inlined.Count == 0 ? null : inlined;
			(_dateTimeKindOf, _comparableDateTime, _fullDateTime) = (_unionDates?.Read(preset?.DateTimeKindOf) ?? preset?.DateTimeKindOf, preset?.ComparableDateTime, preset?.FullDateTime);
			try
			{
				return build();
			}
			finally
			{
				(_inlined, _dateTimeKindOf, _comparableDateTime, _fullDateTime) = (previous, previousKindOf, previousComparable, previousFull);
			}
		}

		internal static T UsingUnion<T>(UnionDates dates, Func<T> build)
		{
			var previous = _unionDates;
			_unionDates = dates;
			try
			{
				return build();
			}
			finally
			{
				_unionDates = previous;
			}
		}

		internal static bool ReadsKinds => _dateTimeKindOf is not null;

		internal static DateTimeKind? KindOf(Expression field) => _dateTimeKindOf?.Invoke(field);

		internal static Expression Comparable(Expression field)
		{
			var value = WithDateKinds(field);
			return _comparableDateTime is { } comparable && IsDateTime(value) ? comparable(value) : value;
		}

		internal static Expression WithDateKinds(Expression value) => _dateTimeKindOf is null && _fullDateTime is null ? value : new DateKinds(_dateTimeKindOf, _fullDateTime).Visit(value);

		internal static Expression ForUnion(Expression value, DateTimeKind? kind)
		{
			var read = Comparable(value);
			if (kind is { } known)
				read = DateKinds.WithKind(read, known, KindOf(read));
			return _fullDateTime is { } full && IsDateTime(read) ? full(read) : read;
		}

		// A date worked out already, such as a literal with AddDays, as the literal it is.
		internal static Expression DateLiteral(Expression value) => value is MemberExpression { Expression: ConstantExpression { Value: var holder } }
			? holder switch
			{
				ParameterHolder<DateTime> date => Expression.Constant(date.Value, value.Type),
				ParameterHolder<DateTime?> date => Expression.Constant(date.Value, value.Type),
				_ => value,
			}
			: value;

		private static bool IsDateTime(Expression value) => (Nullable.GetUnderlyingType(value.Type) ?? value.Type) == typeof(DateTime);

		// The value for a comparison with the field, as the kind the engine takes there. A UTC value keeps its clock time.
		internal static DateTime For(Expression field, DateTime value)
			=> _dateTimeKindOf?.Invoke(field) is { } kind
				? DateTime.SpecifyKind(value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value, kind)
				: value;

		private static bool Inlined(Type type) => _inlined is { } inlined && inlined.Contains(Nullable.GetUnderlyingType(type) ?? type);

		public static bool UsesScalarParameters(Type elementType)
			=> ScalarParameterListElementTypes.Contains(Nullable.GetUnderlyingType(elementType) ?? elementType);

		public static Expression AnyEquals(IList list, Expression value)
		{
			var elementType = list.GetType().GetGenericArguments()[0];
			Expression? any = null;
			foreach (var item in list)
			{
				var equal = Expression.Equal(value, Parameter(item, elementType));
				any = any is null ? equal : Expression.OrElse(any, equal);
			}
			return any ?? Expression.Constant(false);
		}

		public static Expression Parameter(object? value, Type type)
		{
			if (Inlined(type))
				return Expression.Constant(value, type);

			var holder = Activator.CreateInstance(typeof(ParameterHolder<>).MakeGenericType(type), [value])!;
			return Expression.Property(Expression.Constant(holder), nameof(ParameterHolder<object>.Value));
		}

		public static Expression List(IList list)
		{
			var listType = list.GetType();
			var elementType = listType.GetGenericArguments()[0];
			var underlyingType = Nullable.GetUnderlyingType(elementType) ?? elementType;

			return InlinedListElementTypes.Contains(underlyingType) || Inlined(underlyingType)
				? Expression.Constant(list, listType)
				: Parameter(list, listType);
		}
	}
}
