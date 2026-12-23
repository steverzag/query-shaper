using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal static class Sortability
	{
		internal static bool IsSortable(Type type, IReadOnlySet<Type> unsortable) => Problem(type, unsortable, "") is null;

		internal static string? Problem(Type type, IReadOnlySet<Type> unsortable, string field)
		{
			if (type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(type, out var element) && element is not null)
				return $"it's a collection of {TypeDisplay.Name(element)} values. Order by one value per row, such as '{field}|Count()'.";
			if (WholeRows.Problem(type) is { } problem)
				return problem;

			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			if (!underlying.IsValueType && underlying != typeof(string) && underlying != typeof(byte[]))
				return $"it's an object ({TypeDisplay.Name(underlying)}). Order by one of its members.";

			return unsortable.Contains(underlying) ? $"the database can't sort {TypeDisplay.Name(underlying)} values." : null;
		}
	}
}
