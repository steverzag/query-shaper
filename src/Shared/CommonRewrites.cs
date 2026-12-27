using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	// What every preset does to the built-ins, whatever the database.
	internal static class CommonRewrites
	{
		public static SelectorPolicy Add(SelectorPolicy policy)
			=> ElementComparisons.AsConditions(NullElements.Fold(RowCounts.AtLeastZero(OrderedLast.RequireOrder(SingleJoins.AsValue(policy)))));
	}
}
