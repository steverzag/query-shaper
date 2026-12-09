using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// <c>DiffDays()</c> and the other <c>Diff…</c> functions against a real database, with and without <c>UseDateDifferenceTranslation</c> (Shapely Shop
	/// finding 6). Each selector is filtered with <c>&gt;</c> at points between the values it has in memory, so the rows a
	/// database returns are compared without depending on floating-point ties.
	/// </summary>
	public abstract class DateDifferenceProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly string[] Units = [SelectorDefaults.DateDiffDays, SelectorDefaults.DateDiffHours, SelectorDefaults.DateDiffMinutes, SelectorDefaults.DateDiffSeconds, SelectorDefaults.DateDiffWeeks];

		private static readonly string[] CalendarUnits = [SelectorDefaults.DateDiffMonths, SelectorDefaults.DateDiffYears];

		private static readonly (string End, string Start, Type Type)[] Pairs =
		[
			(nameof(Span.End), nameof(Span.Start), typeof(DateTime)),
			(nameof(Span.MaybeEnd), nameof(Span.Start), typeof(DateTime)),
			(nameof(Span.EndOffset), nameof(Span.StartOffset), typeof(DateTimeOffset)),
			(nameof(Span.MaybeEndOffset), nameof(Span.StartOffset), typeof(DateTimeOffset)),
			(nameof(Span.EndDay), nameof(Span.StartDay), typeof(DateOnly)),
			(nameof(Span.MaybeEndDay), nameof(Span.StartDay), typeof(DateOnly)),
		];

		public static TheoryData<string, string> Selectors()
		{
			var data = new TheoryData<string, string>();
			foreach (var unit in Units)
			{
				foreach (var (end, start, type) in Pairs)
				{
					data.Add($"{end}|{unit}({start})", type.Name);
				}

				data.Add($"{unit}({nameof(Span.Start)}, {nameof(Span.End)})", nameof(DateTime));
			}

			return data;
		}

		// Measured on EF Core 10 with SQLite, SQL Server 2022 and PostgreSQL 17.
		private bool TranslatesWithout(string type) => fixture.Provider == Provider.PostgreSql || type == nameof(DateOnly);

		private bool TranslatesWith(string type) => fixture.Provider switch
		{
			Provider.Sqlite => type is nameof(DateTime) or nameof(DateOnly),
			_ => true,
		};

		private MomentContext WithTranslation() => fixture.CreateContext(o => o.UseDateDifferenceTranslation());

		private static IQueryable<Span> Where(MomentContext context, string selector, double value)
			=> context.Spans.Where([new ConditionNode { Field = selector, Condition = FilterCondition.GreaterThan, Value = value }]);

		private Func<Span, double?> InMemory(string selector)
		{
			PropertySelector<Span> parsed = selector;
			var parameter = Expression.Parameter(typeof(Span), "s");
			var body = Expression.Convert(SelectorExpressions.CreateMemberAccess(parameter, parsed), typeof(double?));
			return Expression.Lambda<Func<Span, double?>>(body, parameter).Compile();
		}

		// Between the values for a double; the values themselves for an int, which an int filter can take.
		private static IEnumerable<double> Thresholds(IEnumerable<double?> values, bool whole)
		{
			var sorted = values.OfType<double>().Distinct().Order().ToList();
			yield return sorted[0] - 1;
			for (var i = 1; i < sorted.Count; i++)
				yield return whole ? sorted[i - 1] : (sorted[i - 1] + sorted[i]) / 2;
		}

		private void AssertMatchesMemory(MomentContext context, string selector, bool whole = false)
		{
			var read = InMemory(selector);
			foreach (var threshold in Thresholds(fixture.Spans.Select(read), whole))
			{
				var expected = fixture.Spans.Where(s => read(s) > threshold).Select(s => s.Id).ToList();
				var actual = Where(context, selector, threshold).OrderBy(s => s.Id).Select(s => s.Id).ToList();
				Assert.True(expected.SequenceEqual(actual), $"{selector} > {threshold}: expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}]");
			}
		}

		[Theory]
		[MemberData(nameof(Selectors))]
		public void WithoutTheFallback_OnlyPostgreSqlTranslates(string selector, string type)
		{
			using var context = fixture.CreateContext();

			if (TranslatesWithout(type))
				AssertMatchesMemory(context, selector);
			else
				Assert.Contains("could not be translated", Assert.Throws<InvalidOperationException>(() => Where(context, selector, 0).ToList()).Message);
		}

		[Theory]
		[MemberData(nameof(Selectors))]
		public void WithTheFallback_EveryProviderButSqliteOffsetsAndDays_Translates(string selector, string type)
		{
			using var context = WithTranslation();

			if (TranslatesWith(type))
				AssertMatchesMemory(context, selector);
			else
				Assert.Contains("could not be translated", Assert.Throws<InvalidOperationException>(() => Where(context, selector, 0).ToList()).Message);
		}

		public static TheoryData<string, string> CalendarSelectors()
		{
			var data = new TheoryData<string, string>();
			foreach (var unit in CalendarUnits)
			{
				foreach (var (end, start, type) in Pairs)
				{
					data.Add($"{end}|{unit}({start})", type.Name);
				}

				data.Add($"{unit}({nameof(Span.Start)}, {nameof(Span.End)})", nameof(DateTime));
			}

			return data;
		}

		// Built from Year, Month, Day and, for DateTime and DateTimeOffset, TimeOfDay, which SQLite translates only through the fallback.
		private bool CalendarTranslatesWithout(string type) => fixture.Provider switch
		{
			Provider.Sqlite => type == nameof(DateOnly),
			// No UtcDateTime on SQL Server; the fallback reads the parts AT TIME ZONE 'UTC'.
			Provider.SqlServer => type != nameof(DateTimeOffset),
			_ => true,
		};

		private bool CalendarTranslatesWith(string type) => fixture.Provider != Provider.Sqlite || type != nameof(DateTimeOffset);

		[Theory]
		[MemberData(nameof(CalendarSelectors))]
		public void CompleteMonthsAndYears_WithoutTheFallback_TranslateExceptOnSqlite(string selector, string type)
		{
			using var context = fixture.CreateContext();

			if (CalendarTranslatesWithout(type))
				AssertMatchesMemory(context, selector, whole: true);
			else
				Assert.Contains("could not be translated", Assert.Throws<InvalidOperationException>(() => Where(context, selector, 0).ToList()).Message);
		}

		[Theory]
		[MemberData(nameof(CalendarSelectors))]
		public void CompleteMonthsAndYears_WithTheFallback_TranslateExceptSqliteOffsets(string selector, string type)
		{
			using var context = WithTranslation();

			if (CalendarTranslatesWith(type))
				AssertMatchesMemory(context, selector, whole: true);
			else
				Assert.Throws<InvalidOperationException>(() => Where(context, selector, 0).ToList());
		}

		[Theory]
		[InlineData(SelectorDefaults.DateDiffMonths, new[] { 0, 0, 0, 2399, 0, 0, 11, 12, 1, -2 })]
		[InlineData(SelectorDefaults.DateDiffYears, new[] { 0, 0, 0, 199, 0, 0, 0, 1, 0, 0 })]
		public void CompleteMonthsAndYears_CountOnceTheDayAndTimeAreReached(string unit, int[] expected)
		{
			var read = InMemory($"{nameof(Span.End)}|{unit}({nameof(Span.Start)})");

			Assert.Equal(expected, fixture.Spans.Select(s => (int)read(s)!.Value));
		}

		[Fact]
		public void TheFallback_ValuesMatchMemory()
		{
			const string selector = $"{nameof(Span.End)}|{SelectorDefaults.DateDiffSeconds}({nameof(Span.Start)})";
			if (!TranslatesWith(nameof(DateTime)))
				return;

			using var context = WithTranslation();
			var read = InMemory(selector);
			// SQLite reads dates through julianday(), so it's within a millisecond; the others are exact to the microsecond.
			var tolerance = fixture.Provider == Provider.Sqlite ? 1e-3 : 1e-6;

			// A final projection would run in memory, so each value is checked with a narrow filter around it instead.
			foreach (var span in fixture.Spans)
			{
				var value = read(span)!.Value;
				var ids = context.Spans.Where(
				[
					new ConditionNode { Field = selector, Condition = FilterCondition.GreaterThan, Value = value - tolerance },
					new ConditionNode { Field = selector, Condition = FilterCondition.LessThan, Value = value + tolerance },
				]).Select(s => s.Id).ToList();

				Assert.Contains(span.Id, ids);
			}
		}

		[Fact]
		public void TheFallback_OnSqlServer_UsesDateDiff()
		{
			if (fixture.Provider != Provider.SqlServer)
				return;

			using var context = WithTranslation();
			var sql = Where(context, $"{nameof(Span.End)}|{SelectorDefaults.DateDiffDays}({nameof(Span.Start)})", 3).ToQueryString();
			var days = Where(context, $"{nameof(Span.EndDay)}|{SelectorDefaults.DateDiffDays}({nameof(Span.StartDay)})", 3).ToQueryString();

			Assert.Contains("DATEDIFF(minute,", sql);
			Assert.Contains("DATEDIFF(microsecond,", sql);
			Assert.Contains("DATEDIFF(day,", days);
		}

		[Fact]
		public void TwoCenturies_IsExact_WithTheFallback()
		{
			if (!TranslatesWith(nameof(DateTime)))
				return;

			using var context = WithTranslation();
			var twoCenturies = (fixture.Spans[3].End - fixture.Spans[3].Start).TotalSeconds;
			var selector = $"{nameof(Span.End)}|{SelectorDefaults.DateDiffSeconds}({nameof(Span.Start)})";

			Assert.Equal([4], Where(context, selector, twoCenturies - 1).Select(s => s.Id).ToList());
			Assert.Empty(Where(context, selector, twoCenturies + 1).ToList());
		}

		[Fact]
		public void OrderByADifference()
		{
			using var context = fixture.Provider == Provider.PostgreSql ? fixture.CreateContext() : WithTranslation();
			var ids = context.Spans
				.OrderBy([new OrderParameters($"{nameof(Span.End)}|{SelectorDefaults.DateDiffHours}({nameof(Span.Start)})", OrderDirection.Descending)])
				.Select(s => s.Id)
				.ToList();

			Assert.Equal([4, 8, 7, 9, 6, 1, 2, 5, 3, 10], ids);
		}

		[Theory]
		[InlineData($"{SelectorDefaults.DateUtcNow}()|{SelectorDefaults.DateDiffDays}({nameof(Span.Start)})", nameof(DateTime))]
		[InlineData($"{SelectorDefaults.DateNow}()|{SelectorDefaults.DateDiffDays}({nameof(Span.Start)})", nameof(DateTime))]
		[InlineData($"{SelectorDefaults.DateUtcNowOffset}()|{SelectorDefaults.DateDiffDays}({nameof(Span.StartOffset)})", nameof(DateTimeOffset))]
		[InlineData($"{SelectorDefaults.DateNowOffset}()|{SelectorDefaults.DateDiffDays}({nameof(Span.StartOffset)})", nameof(DateTimeOffset))]
		public void SinceNow_EveryStartIsInThePast(string selector, string type)
		{
			using var context = fixture.Provider == Provider.PostgreSql ? fixture.CreateContext() : WithTranslation();
			var query = Where(context, selector, 0).OrderBy(s => s.Id).Select(s => s.Id);

			if (fixture.Provider == Provider.PostgreSql && selector.StartsWith(SelectorDefaults.DateNow + "()|"))
			{
				// DateTime.Now is a timestamp without time zone; a UTC DateTime column is timestamptz.
				Assert.Contains("timestamp with time zone' and 'timestamp without time zone'", Assert.Throws<NotSupportedException>(() => query.ToList()).Message);
				return;
			}

			if (fixture.Provider == Provider.PostgreSql && selector.StartsWith(SelectorDefaults.DateNowOffset + "()|"))
			{
				Assert.Contains("Cannot translate DateTimeOffset.Now - use UtcNow.", Assert.Throws<InvalidOperationException>(() => query.ToList()).Message);
				return;
			}

			if (TranslatesWith(type))
				Assert.Equal(fixture.Spans.Select(s => s.Id), query.ToList());
			else
				Assert.Throws<InvalidOperationException>(() => query.ToList());
		}
	}

	public sealed class SqliteDateDifferenceTests(SqliteFixture fixture) : DateDifferenceProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerDateDifferenceTests(SqlServerFixture fixture) : DateDifferenceProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlDateDifferenceTests(PostgreSqlFixture fixture) : DateDifferenceProviderTests<PostgreSqlFixture>(fixture);
}
