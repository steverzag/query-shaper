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

		internal static T Using<T>(IReadOnlySet<Type> inlined, Func<T> build)
		{
			var previous = _inlined;
			_inlined = inlined.Count == 0 ? null : inlined;
			try
			{
				return build();
			}
			finally
			{
				_inlined = previous;
			}
		}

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
