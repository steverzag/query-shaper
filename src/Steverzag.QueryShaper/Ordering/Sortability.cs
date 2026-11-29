using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.MetaData;

namespace Steverzag.QueryShaper.Ordering
{
	internal static class Sortability
	{
		internal static bool IsSortable(Type type, ISet<Type> unsortable) => Problem(type, unsortable, "") is null;

		internal static string? Problem(Type type, ISet<Type> unsortable, string field)
		{
			if (type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(type, out var element) && element is not null)
				return $"it's a collection of {TypeDisplay.Name(element)} values. Order by one value per row, such as '{field}|$FN_AGGR_COUNT'.";

			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			if (!underlying.IsValueType && underlying != typeof(string) && underlying != typeof(byte[]))
				return $"it's an object ({TypeDisplay.Name(underlying)}). Order by one of its members.";

			return unsortable.Contains(underlying) ? $"the database can't sort {TypeDisplay.Name(underlying)} values." : null;
		}
	}
}
