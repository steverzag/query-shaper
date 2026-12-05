using System.ComponentModel;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>
	/// The row of a union (decision 089): every branch projects its source into this class, so the branches share one type
	/// that a database can append with <c>UNION ALL</c>. A request names its columns by alias, and each alias resolves to
	/// one numbered slot of its type; slots no branch sets never reach the SQL.
	/// </summary>
	/// <remarks>It is public because a union is queried through it, and hidden from IntelliSense because code doesn't use it.</remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public sealed class UnionRow
	{
		/// <summary>The slots of each type: 20, the largest <see cref="QueryShaperOptions.MaxUnionColumns"/>.</summary>
		public const int SlotsPerType = 20;

		/// <summary>The key slots of each type, which bound the parts of a source's key: 4.</summary>
		public const int KeySlotsPerType = 4;

		/// <summary>The branch the row comes from, 0-based: the first hidden tie-breaker of a union read row by row.</summary>
		public int Branch { get; init; }

		/// <summary>A text column.</summary>
		public string? S0 { get; init; }
		/// <summary>A text column.</summary>
		public string? S1 { get; init; }
		/// <summary>A text column.</summary>
		public string? S2 { get; init; }
		/// <summary>A text column.</summary>
		public string? S3 { get; init; }
		/// <summary>A text column.</summary>
		public string? S4 { get; init; }
		/// <summary>A text column.</summary>
		public string? S5 { get; init; }
		/// <summary>A text column.</summary>
		public string? S6 { get; init; }
		/// <summary>A text column.</summary>
		public string? S7 { get; init; }
		/// <summary>A text column.</summary>
		public string? S8 { get; init; }
		/// <summary>A text column.</summary>
		public string? S9 { get; init; }
		/// <summary>A text column.</summary>
		public string? S10 { get; init; }
		/// <summary>A text column.</summary>
		public string? S11 { get; init; }
		/// <summary>A text column.</summary>
		public string? S12 { get; init; }
		/// <summary>A text column.</summary>
		public string? S13 { get; init; }
		/// <summary>A text column.</summary>
		public string? S14 { get; init; }
		/// <summary>A text column.</summary>
		public string? S15 { get; init; }
		/// <summary>A text column.</summary>
		public string? S16 { get; init; }
		/// <summary>A text column.</summary>
		public string? S17 { get; init; }
		/// <summary>A text column.</summary>
		public string? S18 { get; init; }
		/// <summary>A text column.</summary>
		public string? S19 { get; init; }

		/// <summary>A integer column.</summary>
		public long? L0 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L1 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L2 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L3 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L4 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L5 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L6 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L7 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L8 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L9 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L10 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L11 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L12 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L13 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L14 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L15 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L16 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L17 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L18 { get; init; }
		/// <summary>A integer column.</summary>
		public long? L19 { get; init; }

		/// <summary>A decimal column.</summary>
		public decimal? M0 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M1 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M2 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M3 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M4 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M5 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M6 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M7 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M8 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M9 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M10 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M11 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M12 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M13 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M14 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M15 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M16 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M17 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M18 { get; init; }
		/// <summary>A decimal column.</summary>
		public decimal? M19 { get; init; }

		/// <summary>A floating-point column.</summary>
		public double? F0 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F1 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F2 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F3 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F4 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F5 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F6 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F7 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F8 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F9 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F10 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F11 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F12 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F13 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F14 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F15 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F16 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F17 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F18 { get; init; }
		/// <summary>A floating-point column.</summary>
		public double? F19 { get; init; }

		/// <summary>A Boolean column.</summary>
		public bool? B0 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B1 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B2 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B3 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B4 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B5 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B6 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B7 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B8 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B9 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B10 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B11 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B12 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B13 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B14 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B15 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B16 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B17 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B18 { get; init; }
		/// <summary>A Boolean column.</summary>
		public bool? B19 { get; init; }

		/// <summary>A DateTime column.</summary>
		public DateTime? D0 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D1 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D2 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D3 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D4 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D5 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D6 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D7 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D8 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D9 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D10 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D11 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D12 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D13 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D14 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D15 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D16 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D17 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D18 { get; init; }
		/// <summary>A DateTime column.</summary>
		public DateTime? D19 { get; init; }

		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O0 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O1 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O2 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O3 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O4 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O5 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O6 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O7 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O8 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O9 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O10 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O11 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O12 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O13 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O14 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O15 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O16 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O17 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O18 { get; init; }
		/// <summary>A DateTimeOffset column.</summary>
		public DateTimeOffset? O19 { get; init; }

		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day0 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day1 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day2 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day3 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day4 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day5 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day6 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day7 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day8 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day9 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day10 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day11 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day12 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day13 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day14 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day15 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day16 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day17 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day18 { get; init; }
		/// <summary>A DateOnly column.</summary>
		public DateOnly? Day19 { get; init; }

		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time0 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time1 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time2 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time3 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time4 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time5 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time6 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time7 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time8 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time9 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time10 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time11 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time12 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time13 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time14 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time15 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time16 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time17 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time18 { get; init; }
		/// <summary>A TimeOnly column.</summary>
		public TimeOnly? Time19 { get; init; }

		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur0 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur1 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur2 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur3 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur4 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur5 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur6 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur7 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur8 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur9 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur10 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur11 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur12 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur13 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur14 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur15 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur16 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur17 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur18 { get; init; }
		/// <summary>A TimeSpan column.</summary>
		public TimeSpan? Dur19 { get; init; }

		/// <summary>A Guid column.</summary>
		public Guid? G0 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G1 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G2 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G3 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G4 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G5 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G6 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G7 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G8 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G9 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G10 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G11 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G12 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G13 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G14 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G15 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G16 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G17 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G18 { get; init; }
		/// <summary>A Guid column.</summary>
		public Guid? G19 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public string? KeyS0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public string? KeyS1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public string? KeyS2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public string? KeyS3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public long? KeyL0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public long? KeyL1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public long? KeyL2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public long? KeyL3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public decimal? KeyM0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public decimal? KeyM1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public decimal? KeyM2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public decimal? KeyM3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public double? KeyF0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public double? KeyF1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public double? KeyF2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public double? KeyF3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public bool? KeyB0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public bool? KeyB1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public bool? KeyB2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public bool? KeyB3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTime? KeyD0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTime? KeyD1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTime? KeyD2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTime? KeyD3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTimeOffset? KeyO0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTimeOffset? KeyO1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTimeOffset? KeyO2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateTimeOffset? KeyO3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateOnly? KeyDay0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateOnly? KeyDay1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateOnly? KeyDay2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public DateOnly? KeyDay3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeOnly? KeyTime0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeOnly? KeyTime1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeOnly? KeyTime2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeOnly? KeyTime3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeSpan? KeyDur0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeSpan? KeyDur1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeSpan? KeyDur2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public TimeSpan? KeyDur3 { get; init; }

		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public Guid? KeyG0 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public Guid? KeyG1 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public Guid? KeyG2 { get; init; }
		/// <summary>A part of the source's key, a hidden tie-breaker.</summary>
		public Guid? KeyG3 { get; init; }
	}
}
