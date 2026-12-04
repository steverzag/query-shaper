using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// Single-value filters on <see cref="DateTimeOffset"/> against a real database. Values compare as instants, whatever
	/// offset the client writes. SQLite stores the value as text and translates only <c>==</c>, so it has no range filters.
	/// </summary>
	public abstract class DateTimeOffsetFilterProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private bool TranslatesComparisons => fixture.Provider != Provider.Sqlite;

		private List<int> Filter(string field, FilterCondition condition, FilterValue? value = null)
		{
			using var context = fixture.CreateContext();
			return [.. context.Moments
				.ApplyLogicsFilter([new ConditionNode { Field = field, Condition = condition, Value = value }])
				.OrderBy(m => m.Id)
				.Select(m => m.Id)];
		}

		private List<int> Expected(Func<Moment, bool> predicate)
			=> [.. fixture.Rows.Where(predicate).Select(m => m.Id)];

		private static readonly DateTimeOffset NewYear2026 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

		[Theory]
		[InlineData("2026-01-01T00:00:00Z")]
		[InlineData("2026-01-01T05:00:00+05:00")]
		[InlineData("2025-12-31T20:30:00-03:30")]
		public void GreaterThanOrEqual_ComparesInstants_WhateverTheOffset(string value)
		{
			if (!TranslatesComparisons)
			{
				Assert.Throws<InvalidOperationException>(() => Filter(nameof(Moment.AtOffset), FilterCondition.GreaterThanOrEqual, value));
				return;
			}

			var ids = Filter(nameof(Moment.AtOffset), FilterCondition.GreaterThanOrEqual, value);

			Assert.Equal(Expected(m => m.AtOffset >= NewYear2026), ids);
			Assert.Equal([2, 3], ids);
		}

		[Fact]
		public void EveryComparison_MatchesTheSameComparisonInMemory()
		{
			if (!TranslatesComparisons)
				return;

			var at = fixture.Rows[1].AtOffset;

			Assert.Equal(Expected(m => m.AtOffset > at), Filter(nameof(Moment.AtOffset), FilterCondition.GreaterThan, at));
			Assert.Equal(Expected(m => m.AtOffset >= at), Filter(nameof(Moment.AtOffset), FilterCondition.GreaterThanOrEqual, at));
			Assert.Equal(Expected(m => m.AtOffset < at), Filter(nameof(Moment.AtOffset), FilterCondition.LessThan, at));
			Assert.Equal(Expected(m => m.AtOffset <= at), Filter(nameof(Moment.AtOffset), FilterCondition.LessThanOrEqual, at));
			Assert.Equal(Expected(m => m.AtOffset == at), Filter(nameof(Moment.AtOffset), FilterCondition.Equals, at));
			Assert.Equal(Expected(m => m.AtOffset != at), Filter(nameof(Moment.AtOffset), FilterCondition.NotEquals, at));
		}

		[Fact]
		public void NullableColumn_RangeFilter_SkipsTheNulls()
		{
			if (!TranslatesComparisons)
				return;

			Assert.Equal([1, 2, 3], Filter(nameof(Moment.MaybeAtOffset), FilterCondition.GreaterThan, "1900-01-01T00:00:00Z"));
		}

		[Fact]
		public void Equals_WithTheSameInstantInAnotherOffset()
		{
			// Row 2 is stored at UTC on every provider. The value is converted to UTC before it's sent, which PostgreSQL
			// requires for timestamptz.
			Assert.Equal([2], Filter(nameof(Moment.AtOffset), FilterCondition.Equals, "2026-01-01T02:00:00+02:00"));
		}

		[Fact]
		public void Equals_OnARowStoredWithANonZeroOffset()
		{
			// Row 1 is stored at +05:00 (at UTC on PostgreSQL). SQLite compares the stored text, so the UTC value
			// doesn't match it there.
			var ids = Filter(nameof(Moment.AtOffset), FilterCondition.Equals, fixture.Rows[0].AtOffset);

			Assert.Equal(fixture.Provider == Provider.Sqlite ? [] : [1], ids);
		}

		[Fact]
		public void IsEmpty_And_IsNotEmpty_OnTheNullableColumn()
		{
			Assert.Equal([4], Filter(nameof(Moment.MaybeAtOffset), FilterCondition.IsEmpty));
			Assert.Equal([1, 2, 3], Filter(nameof(Moment.MaybeAtOffset), FilterCondition.IsNotEmpty));
		}
	}

	public sealed class SqliteDateTimeOffsetFilterTests(SqliteFixture fixture) : DateTimeOffsetFilterProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerDateTimeOffsetFilterTests(SqlServerFixture fixture) : DateTimeOffsetFilterProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlDateTimeOffsetFilterTests(PostgreSqlFixture fixture) : DateTimeOffsetFilterProviderTests<PostgreSqlFixture>(fixture);
}
