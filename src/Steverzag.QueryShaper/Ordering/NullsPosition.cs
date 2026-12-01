namespace Steverzag.QueryShaper.Ordering
{
	/// <summary>Where an order puts the rows whose value is null, whatever the direction (<see cref="QueryShaperOptions.OrderNulls"/>).</summary>
	public enum NullsPosition
	{
		/// <summary>Nulls before every value.</summary>
		First,
		/// <summary>Nulls after every value.</summary>
		Last
	}
}
