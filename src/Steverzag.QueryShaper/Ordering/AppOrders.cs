using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	internal static class AppOrders
	{
		public static List<OrderParameters> Parse<T>(IReadOnlyList<OrderParameters> order, SelectorPolicy policy, string what)
		{
			var parsed = new List<OrderParameters>(order.Count);
			foreach (var item in order)
			{
				var text = ((OrderParameters)item).Field;
				try
				{
					parsed.Add(new OrderParameters<T>(policy.Parse<T>(text), item.Direction));
				}
				catch (SelectorParseException ex)
				{
					throw new InvalidOperationException($"{what} can't order by '{text}' under the preset: {PresetMessages.Of(ex)}", ex);
				}
			}
			return parsed;
		}

		public static IReadOnlyList<OrderParameters>? Under<T>(IReadOnlyList<OrderParameters>? order, SelectorPolicy policy, string what)
			=> order is not { Count: > 0 } || policy.IsAll ? order : Parse<T>(order, policy, what);
	}
}
