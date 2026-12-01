using System.Linq.Expressions;

namespace Steverzag.QueryShaper.Ordering
{
	internal static class OrderKeys
	{
		public static IEnumerable<(Expression Key, bool Descending)> For(Expression value, OrderDirection direction, NullsPosition? nulls)
		{
			if (nulls is { } position && (!value.Type.IsValueType || Nullable.GetUnderlyingType(value.Type) is not null))
			{
				yield return (Expression.Equal(value, Expression.Constant(null, value.Type)), position == NullsPosition.First);
			}
			yield return (value, direction == OrderDirection.Descending);
		}
	}
}
