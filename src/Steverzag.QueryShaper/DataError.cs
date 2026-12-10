namespace Steverzag.QueryShaper
{
	/// <summary>What a read that failed on the data ran into. See <see cref="QueryPreset.RecognizeDataError"/>.</summary>
	public enum DataError
	{
		/// <summary>A number doesn't fit its type: a cast, or arithmetic past the type's range.</summary>
		Overflow,

		/// <summary>A date doesn't fit its type: date arithmetic past the earliest or latest date the type holds.</summary>
		DateOutOfRange,
	}
}
