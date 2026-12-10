using System.Collections.Frozen;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>The presets for EF Core's SQLite provider, for <see cref="QueryShaperOptions.QueryPreset"/>.</summary>
	/// <remarks>Measured on EF Core 10; the table is in <c>docs/query-shaper.md</c>.</remarks>
	public static class SqlitePresets
	{
		private static readonly HashSet<Type> DateTimeTypes = [typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan)];

		// One date or time member deep; the members of Guid and decimal, which no provider translates, hidden.
		private static SelectorPolicy OneDateTimeMemberDeep { get; } = SelectorPolicy.All
			.Except(context => context.SourceType is { } source && DateTimeTypes.Contains(source) && DateTimeTypes.Contains(context.Type))
			.Except((type, _) => type == typeof(Guid) || type == typeof(decimal));

		/// <summary>
		/// The SQLite preset. Members: one date or time member deep, more <see cref="DateTime"/> and <see cref="DateOnly"/>
		/// members than the other providers, and none of <see cref="DateTimeOffset"/>, <see cref="TimeOnly"/> or
		/// <see cref="TimeSpan"/>. It can't sort <see cref="ulong"/>, <see cref="DateTimeOffset"/> or <see cref="TimeSpan"/>.
		/// On <see cref="DateTimeOffset"/>, stored as text, the four comparisons don't translate and
		/// <see cref="FilterCondition.Equals"/> / <see cref="FilterCondition.NotEquals"/> compare the text, missing the same
		/// instant stored at another offset, so all six are refused.
		/// </summary>
		public static QueryPreset Default { get; } = new()
		{
			Policy = OneDateTimeMemberDeep
				.Only<DateTime>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute, d => d.Second, d => d.Millisecond,
					d => d.Date, d => d.DayOfWeek, d => d.DayOfYear)
				.Only<DateOnly>(d => d.Year, d => d.Month, d => d.Day, d => d.DayOfWeek, d => d.DayOfYear, d => d.DayNumber)
				.Except((type, _) => type == typeof(DateTimeOffset) || type == typeof(TimeOnly) || type == typeof(TimeSpan)),
			UnsortableTypes = new[] { typeof(ulong), typeof(DateTimeOffset), typeof(TimeSpan) }.ToFrozenSet(),
			UnsupportedConditions = new UnsupportedCondition[]
			{
				new(typeof(DateTimeOffset), FilterCondition.Equals),
				new(typeof(DateTimeOffset), FilterCondition.NotEquals),
				new(typeof(DateTimeOffset), FilterCondition.GreaterThan),
				new(typeof(DateTimeOffset), FilterCondition.GreaterThanOrEqual),
				new(typeof(DateTimeOffset), FilterCondition.LessThan),
				new(typeof(DateTimeOffset), FilterCondition.LessThanOrEqual),
			}.ToFrozenSet(),
		};
	}
}
