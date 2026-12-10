using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>The presets for EF Core's SQL Server provider, for <see cref="QueryShaperOptions.QueryPreset"/>.</summary>
	/// <remarks>Measured on EF Core 10 with SQL Server 2022; the table is in <c>docs/query-shaper.md</c>.</remarks>
	public static class SqlServerPresets
	{
		private static readonly HashSet<Type> DateTimeTypes = [typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan)];

		// One date or time member deep; the members of Guid and decimal, which no provider translates, hidden.
		private static SelectorPolicy OneDateTimeMemberDeep { get; } = SelectorPolicy.All
			.Except(context => context.SourceType is { } source && DateTimeTypes.Contains(source) && DateTimeTypes.Contains(context.Type))
			.Except((type, _) => type == typeof(Guid) || type == typeof(decimal));

		/// <summary>
		/// The SQL Server preset. Members: one date or time member deep, members of all five date and time types. It sorts
		/// every type and runs every condition.
		/// </summary>
		public static QueryPreset Default { get; } = new()
		{
			Policy = OneDateTimeMemberDeep
				.Only<DateTime>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute, d => d.Second, d => d.Millisecond,
					d => d.Microsecond, d => d.Nanosecond, d => d.Date, d => d.DayOfYear, d => d.TimeOfDay)
				.Only<DateTimeOffset>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute, d => d.Second, d => d.Millisecond,
					d => d.Microsecond, d => d.Nanosecond, d => d.Date, d => d.DayOfYear, d => d.TimeOfDay)
				.Only<DateOnly>(d => d.Year, d => d.Month, d => d.Day, d => d.DayOfYear, d => d.DayNumber)
				.Only<TimeOnly>(t => t.Hour, t => t.Minute, t => t.Second, t => t.Millisecond, t => t.Microsecond, t => t.Nanosecond)
				.Only<TimeSpan>(t => t.Hours, t => t.Minutes, t => t.Seconds, t => t.Milliseconds, t => t.Microseconds, t => t.Nanoseconds),
		};
	}
}
