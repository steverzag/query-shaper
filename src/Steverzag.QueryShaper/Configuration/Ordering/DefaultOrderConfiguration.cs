using System.Collections.Concurrent;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper.Configuration
{
	internal sealed class DefaultOrderConfiguration
	{
		private readonly Dictionary<Type, (IReadOnlyList<OrderParameters> Order, Func<SelectorPolicy, IReadOnlyList<OrderParameters>> Parse)> _orders = [];
		private readonly ConcurrentDictionary<(SelectorPolicy Policy, Type Type), IReadOnlyList<OrderParameters>> _parsed = new();

		public void Configure<T>(IEnumerable<OrderParameters> order, SelectorPolicy functions)
		{
			ArgumentNullException.ThrowIfNull(order);

			var list = new List<OrderParameters>();
			foreach (var item in order)
			{
				if (item is null)
				{
					throw new ArgumentException("A default order can't contain null.", nameof(order));
				}

				try
				{
					PropertySelector<T> selector = item is OrderParameters<T> typed ? typed.Field : functions.IsAll ? item.Field : functions.Parse<T>(item.Field);
					list.Add(new OrderParameters<T>(selector, item.Direction));
				}
				catch (SelectorParseException ex)
				{
					throw new ArgumentException(ex.Message, nameof(order), ex);
				}
			}

			if (list.Count == 0)
			{
				throw new ArgumentException("A default order needs at least one entry.", nameof(order));
			}

			_orders[typeof(T)] = (list, policy => AppOrders.Parse<T>(list, policy, $"The default order of {TypeDisplay.Name(typeof(T))}"));
		}

		public IReadOnlyList<OrderParameters>? For<T>(SelectorPolicy policy) => For(typeof(T), policy);

		public IReadOnlyList<OrderParameters>? For(Type type, SelectorPolicy policy)
		{
			if (!_orders.TryGetValue(type, out var configured))
			{
				return null;
			}
			return policy.IsAll ? configured.Order : _parsed.GetOrAdd((policy, type), key => configured.Parse(key.Policy));
		}

		public IEnumerable<Type> Types => _orders.Keys;
	}
}
