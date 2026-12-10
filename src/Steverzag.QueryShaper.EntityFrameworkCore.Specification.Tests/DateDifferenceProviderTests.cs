using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// <c>DiffDays()</c> and the other <c>Diff…</c> functions against a real database, through the provider's preset
	/// (Shapely Shop finding 6, decision 097). Each selector is filtered with <c>&gt;</c> at points between the values it
	/// has in memory, so the rows a database returns are compared without depending on floating-point ties.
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

		private bool IsRefused(string selector)
		{
			try
			{
				using var context = fixture.CreateContext();
				_ = fixture.Shaper.Filter(context.Spans, [Node(selector, FilterCondition.GreaterThan, 0)]);
				return false;
			}
			catch (QueryRequestException ex) when (ex.Detail.Contains("isn't available for"))
			{
				return true;
			}
		}

		private static ConditionNode Node(string selector, FilterCondition condition, double value)
			=> new() { Field = selector, Condition = condition, Value = value };

		private IQueryable<Span> Where(MomentContext context, string selector, double value)
			=> fixture.Shaper.Filter(context.Spans, [Node(selector, FilterCondition.GreaterThan, value)]);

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

		private void AssertMatchesMemory(string selector, bool whole = false)
		{
			using var context = fixture.CreateContext();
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
		public void ThroughThePreset_ADifferenceMatchesMemory_OrIsRefused(string selector, string type)
		{
			_ = type;
			if (!IsRefused(selector))
				AssertMatchesMemory(selector);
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

		[Theory]
		[MemberData(nameof(CalendarSelectors))]
		public void ThroughThePreset_CompleteMonthsAndYearsMatchMemory_OrAreRefused(string selector, string type)
		{
			_ = type;
			if (!IsRefused(selector))
				AssertMatchesMemory(selector, whole: true);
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
		public void ThePreset_ValuesMatchMemory()
		{
			const string selector = $"{nameof(Span.End)}|{SelectorDefaults.DateDiffSeconds}({nameof(Span.Start)})";
			using var context = fixture.CreateContext();
			var read = InMemory(selector);
			// SQLite reads dates through julianday(), so it's within a millisecond; the others are exact to the microsecond.
			var tolerance = fixture.DateDifferenceTolerance;

			// A final projection would run in memory, so each value is checked with a narrow filter around it instead.
			foreach (var span in fixture.Spans)
			{
				var value = read(span)!.Value;
				var ids = fixture.Shaper.Filter(context.Spans,
				[
					Node(selector, FilterCondition.GreaterThan, value - tolerance),
					Node(selector, FilterCondition.LessThan, value + tolerance),
				]).Select(s => s.Id).ToList();

				Assert.Contains(span.Id, ids);
			}
		}

		[Fact]
		public void ThePreset_WritesTheProvidersSql()
		{
			if (fixture.DateDifferenceSql.Count == 0)
				return;

			using var context = fixture.CreateContext();
			var sql = Where(context, $"{nameof(Span.End)}|{SelectorDefaults.DateDiffDays}({nameof(Span.Start)})", 3).ToQueryString()
				+ Where(context, $"{nameof(Span.EndDay)}|{SelectorDefaults.DateDiffDays}({nameof(Span.StartDay)})", 3).ToQueryString();

			foreach (var fragment in fixture.DateDifferenceSql)
				Assert.Contains(fragment, sql);
		}

		[Fact]
		public void TwoCenturies_IsExact()
		{
			using var context = fixture.CreateContext();
			var twoCenturies = (fixture.Spans[3].End - fixture.Spans[3].Start).TotalSeconds;
			var selector = $"{nameof(Span.End)}|{SelectorDefaults.DateDiffSeconds}({nameof(Span.Start)})";

			Assert.Equal([4], Where(context, selector, twoCenturies - 1).Select(s => s.Id).ToList());
			Assert.Empty(Where(context, selector, twoCenturies + 1).ToList());
		}

		[Fact]
		public void OrderByADifference()
		{
			using var context = fixture.CreateContext();
			var ids = fixture.Shaper.Order(context.Spans, [new OrderParameters($"{nameof(Span.End)}|{SelectorDefaults.DateDiffHours}({nameof(Span.Start)})", OrderDirection.Descending)])
				.Select(s => s.Id)
				.ToList();

			Assert.Equal([4, 8, 7, 9, 6, 1, 2, 5, 3, 10], ids);
		}

		[Theory]
		[InlineData($"{SelectorDefaults.DateUtcNow}()|{SelectorDefaults.DateDiffDays}({nameof(Span.Start)})")]
		[InlineData($"{SelectorDefaults.DateNow}()|{SelectorDefaults.DateDiffDays}({nameof(Span.Start)})")]
		[InlineData($"{SelectorDefaults.DateUtcNowOffset}()|{SelectorDefaults.DateDiffDays}({nameof(Span.StartOffset)})")]
		[InlineData($"{SelectorDefaults.DateNowOffset}()|{SelectorDefaults.DateDiffDays}({nameof(Span.StartOffset)})")]
		public void SinceNow_EveryStartIsInThePast(string selector)
		{
			if (IsRefused(selector))
				return;

			using var context = fixture.CreateContext();
			var query = Where(context, selector, 0).OrderBy(s => s.Id).Select(s => s.Id);

			if (fixture.UtcOnlyTimestamps && selector.StartsWith(SelectorDefaults.DateNow + "()|"))
			{
				// DateTime.Now is a timestamp without time zone; a UTC DateTime column is timestamptz.
				Assert.Contains("timestamp with time zone' and 'timestamp without time zone'", Assert.Throws<NotSupportedException>(() => query.ToList()).Message);
				return;
			}

			if (fixture.UtcOnlyTimestamps && selector.StartsWith(SelectorDefaults.DateNowOffset + "()|"))
			{
				Assert.Contains("Cannot translate DateTimeOffset.Now - use UtcNow.", Assert.Throws<InvalidOperationException>(() => query.ToList()).Message);
				return;
			}

			Assert.Equal(fixture.Spans.Select(s => s.Id), query.ToList());
		}
	}
}
