using System.Text.Json.Serialization;
using Steverzag.QueryShaper.Serialization;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// One order of a request: a selector and a direction. Several orders apply in sequence, the first as the primary sort.
	/// </summary>
	[JsonConverter(typeof(OrderParametersJsonConverter))]
	public record OrderParameters
	{
		/// <summary>The selector text to order by, such as <c>CreatedAt</c> or <c>Reviews.Stars|Average()</c>.</summary>
		public string Field { get; init; }

		/// <summary>The direction. Ascending by default.</summary>
		public OrderDirection Direction { get; init; }

		/// <summary>Creates an order.</summary>
		/// <param name="field">The selector text to order by.</param>
		/// <param name="direction">The direction. Ascending by default.</param>
		/// <exception cref="ArgumentNullException"><paramref name="field"/> is <see langword="null"/>.</exception>
		public OrderParameters(string field, OrderDirection direction = OrderDirection.Ascending)
		{
			ArgumentNullException.ThrowIfNull(field);
			Field = field;
			Direction = direction;
		}
	}
}
