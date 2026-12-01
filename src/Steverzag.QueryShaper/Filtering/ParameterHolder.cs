using System.Collections;
using System.Linq.Expressions;

namespace Steverzag.QueryShaper.Filtering
{
	internal sealed class ParameterHolder<T>(T value)
	{
		public T Value { get; } = value;
	}

	internal static class ParameterHolder
	{
		private static readonly HashSet<Type> InlinedListElementTypes = [typeof(TimeOnly), typeof(DateTimeOffset)];

		private static readonly HashSet<Type> ScalarParameterListElementTypes = [typeof(TimeSpan)];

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
			var holder = Activator.CreateInstance(typeof(ParameterHolder<>).MakeGenericType(type), [value])!;
			return Expression.Property(Expression.Constant(holder), nameof(ParameterHolder<object>.Value));
		}

		public static Expression List(IList list)
		{
			var listType = list.GetType();
			var elementType = listType.GetGenericArguments()[0];
			var underlyingType = Nullable.GetUnderlyingType(elementType) ?? elementType;

			return InlinedListElementTypes.Contains(underlyingType)
				? Expression.Constant(list, listType)
				: Parameter(list, listType);
		}
	}
}
