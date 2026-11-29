namespace Steverzag.ProviderTests.Infrastructure
{
	/// <summary>A start and an end per date type, for the date difference functions.</summary>
	public class Span
	{
		public int Id { get; set; }

		public DateTime Start { get; set; }
		public DateTime End { get; set; }
		public DateTime? MaybeEnd { get; set; }

		public DateTimeOffset StartOffset { get; set; }
		public DateTimeOffset EndOffset { get; set; }
		public DateTimeOffset? MaybeEndOffset { get; set; }

		public DateOnly StartDay { get; set; }
		public DateOnly EndDay { get; set; }
		public DateOnly? MaybeEndDay { get; set; }

		/// <summary>
		/// A few days, a second and a half, a negative span across a leap day, two centuries (past what <c>DATEDIFF(second)</c>
		/// holds in an <c>int</c>), nothing (with the nullable ends null), then the calendar cases: Jan 31 to Feb 28, Feb 29 to
		/// Feb 28 and Mar 1 of the next year, an end an hour short of two months, and a negative span. The ends of the
		/// offset columns are written in another offset than the starts, except on PostgreSQL, which takes only UTC.
		/// </summary>
		public static List<Span> Rows(Provider provider)
		{
			var startOffset = provider == Provider.PostgreSql ? TimeSpan.Zero : TimeSpan.FromHours(5);
			var endOffset = provider == Provider.PostgreSql ? TimeSpan.Zero : TimeSpan.FromHours(-3.5);

			(DateTime Start, DateTime End)[] spans =
			[
				(Utc(2026, 1, 1, 0, 0, 0), Utc(2026, 1, 4, 12, 0, 0)),
				(Utc(2026, 11, 27, 13, 45, 30).AddTicks(1_234_560), Utc(2026, 11, 27, 13, 45, 31).AddTicks(6_234_560)),
				(Utc(2024, 3, 1, 0, 0, 0), Utc(2024, 2, 28, 18, 0, 0)),
				(Utc(1900, 1, 1, 0, 0, 0), Utc(2099, 12, 31, 23, 59, 59)),
				(Utc(2025, 6, 15, 8, 0, 0), Utc(2025, 6, 15, 8, 0, 0)),
				(Utc(2025, 1, 31, 0, 0, 0), Utc(2025, 2, 28, 0, 0, 0)),
				(Utc(2024, 2, 29, 12, 0, 0), Utc(2025, 2, 28, 12, 0, 0)),
				(Utc(2024, 2, 29, 12, 0, 0), Utc(2025, 3, 1, 12, 0, 0)),
				(Utc(2025, 1, 15, 10, 0, 0), Utc(2025, 3, 15, 9, 0, 0)),
				(Utc(2025, 3, 20, 8, 0, 0), Utc(2025, 1, 10, 0, 0, 0)),
			];

			return [.. spans.Select((span, i) =>
			{
				var noEnd = i == 4;
				var endAtOffset = new DateTimeOffset(span.End).ToOffset(endOffset);
				return new Span
				{
					Id = i + 1,
					Start = span.Start,
					End = span.End,
					MaybeEnd = noEnd ? null : span.End,
					StartOffset = new DateTimeOffset(span.Start).ToOffset(startOffset),
					EndOffset = endAtOffset,
					MaybeEndOffset = noEnd ? null : endAtOffset,
					StartDay = DateOnly.FromDateTime(span.Start),
					EndDay = DateOnly.FromDateTime(span.End),
					MaybeEndDay = noEnd ? null : DateOnly.FromDateTime(span.End),
				};
			})];
		}

		private static DateTime Utc(int year, int month, int day, int hour, int minute, int second) => new(year, month, day, hour, minute, second, DateTimeKind.Utc);
	}
}
