namespace Steverzag.QueryShaper
{
	/// <summary>What a read that failed on the data ran into. See <see cref="QueryPreset.RecognizeDataError"/>.</summary>
	public enum DataError
	{
		/// <summary>A number doesn't fit its type: a cast, or arithmetic past the type's range.</summary>
		Overflow,

		/// <summary>A date doesn't fit its type: date arithmetic past the earliest or latest date the type holds.</summary>
		DateOutOfRange,

		/// <summary>
		/// <c>Round</c>'s digits, read from a member or computed, are out of .NET's range: 0 to 28 for a <see cref="decimal"/>,
		/// 0 to 15 for any other number.
		/// </summary>
		DigitsOutOfRange,

		/// <summary>A function got a value it can't take: the square root of a negative number, the logarithm of zero, a negative length.</summary>
		InvalidArgument,
	}
}
