using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>An order on a selector already parsed against <typeparamref name="T"/>, for orders built in code.</summary>
	/// <typeparam name="T">The type the selector starts from.</typeparam>
	public sealed record OrderParameters<T> : OrderParameters
	{
		/// <summary>The selector to order by.</summary>
		public new PropertySelector<T> Field { get; init; }

		/// <summary>Creates an order on a parsed selector.</summary>
		/// <param name="field">The selector to order by.</param>
		/// <param name="direction">The direction. Ascending by default.</param>
		public OrderParameters(PropertySelector<T> field, OrderDirection direction = OrderDirection.Ascending)
			: base(field?.ToString()!, direction)
		{
			Field = field!;
		}
	}
}
