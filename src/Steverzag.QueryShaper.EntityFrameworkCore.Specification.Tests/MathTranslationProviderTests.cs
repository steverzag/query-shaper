using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;
using Xunit.Abstractions;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// Which math functions translate, per provider and operand type, and what <c>UseDoubleRoundingAsDecimal</c> changes
	/// (Shapely Shop finding 2). The expected failures are pinned, so a provider update that changes them shows up here.
	/// </summary>
	public abstract class MathTranslationProviderTests<TFixture>(TFixture fixture, ITestOutputHelper output) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		public static readonly string[] Functions =
		[
			"Ceiling()", "Floor()", "Round()", "Round(2)", "Truncate()", "Sign()",
			"Pow(2)", "Sqrt()", "Exp()", "Log()", "Log10()",
			"Sin()", "Cos()", "Tan()", "Asin()", "Acos()", "Atan()", "Atan2(1)",
			"Greatest(1)", "Least(1)",
		];

		// double, float, decimal and int columns of Scalar.
		public static readonly string[] Columns = [nameof(Scalar.Real), nameof(Scalar.Single), nameof(Scalar.Amount), nameof(Scalar.Number)];

		private static readonly string[] DecimalRounding = ["Ceiling()", "Floor()", "Round()", "Round(2)", "Truncate()"];

		// What fails without any fallback: measured on EF Core 9 with SQLite, SQL Server 2022 and PostgreSQL 17.
		private HashSet<string> ExpectedFailures() => [.. DecimalFailures(), .. DoubleRoundingFailures()];

		// Math.Round(decimal, …) and friends: covered by UseDecimalMathAsDouble.
		private HashSet<string> DecimalFailures()
			=> fixture.RoundsDecimals ? [] : [.. DecimalRounding.Select(f => $"{nameof(Scalar.Amount)}|{f}")];

		// Math.Round(double, int), where the database has no round(double precision, int). Covered by UseDoubleRoundingAsDecimal.
		private HashSet<string> DoubleRoundingFailures()
			=> fixture.RoundsDoublesToDigits ? [] : [$"{nameof(Scalar.Real)}|Round(2)", $"{nameof(Scalar.Single)}|Round(2)", $"{nameof(Scalar.Number)}|Round(2)"];

		private static IEnumerable<string> AllSelectors() => from c in Columns from f in Functions select $"{c}|{f}";

		private static IQueryable<Scalar> Where(MomentContext context, string selector, FilterCondition condition, FilterValue value)
			=> context.Scalars.Where([new ConditionNode { Field = selector, Condition = condition, Value = value }]);

		private static string? TranslationError(MomentContext context, string selector)
		{
			try
			{
				_ = Where(context, selector, FilterCondition.GreaterThan, -1_000_000).ToQueryString();
				return null;
			}
			catch (InvalidOperationException ex)
			{
				return ex.Message.Split('\n')[0];
			}
		}

		private MomentContext WithRounding() => fixture.CreateContext(o => o.UseDoubleRoundingAsDecimal());

		[Fact]
		public void WithoutAFallback_ExactlyTheMeasuredFunctionsFail()
		{
			using var context = fixture.CreateContext();
			var failing = AllSelectors().Where(s => TranslationError(context, s) is not null).ToHashSet();

			Assert.True(failing.SetEquals(ExpectedFailures()), $"Failing: {string.Join(", ", failing.Order())}");
		}

		[Fact]
		public void WithDoubleRounding_OnlySqlitesDecimalRoundingStillFails()
		{
			using var context = WithRounding();
			var failing = AllSelectors().Where(s => TranslationError(context, s) is not null).ToHashSet();
			var expected = DecimalFailures();

			Assert.True(failing.SetEquals(expected), $"Failing: {string.Join(", ", failing.Order())}");
		}

		[Fact]
		public void WithDoubleRounding_PostgreSqlRoundsInNumeric_OtherProvidersAreUnchanged()
		{
			const string selector = "Real|Round(1)";
			using var plain = fixture.CreateContext();
			using var rounding = WithRounding();

			var sql = Where(rounding, selector, FilterCondition.GreaterThan, 0).ToQueryString();
			if (!fixture.RoundsDoublesToDigits)
				Assert.Contains("::numeric", sql);
			else
				Assert.Equal(Where(plain, selector, FilterCondition.GreaterThan, 0).ToQueryString(), sql);
		}

		[Fact]
		public void WithDoubleRounding_TheRoundedValueIsRight()
		{
			using var context = WithRounding();

			// Row 1: Real = 10.25, Number = 10. Rows 2 and 3: 9.5 and -3.
			Assert.Equal([1], Where(context, "Real|Round(1)", FilterCondition.Equals, 10.3).Select(s => s.Id).ToList());
			Assert.Equal([1], Where(context, "Number|Round(2)", FilterCondition.Equals, 10.0).Select(s => s.Id).ToList());
			Assert.Equal([1, 2], Where(context, "Real|Round(0)", FilterCondition.Equals, 10.0).Select(s => s.Id).Order().ToList());
		}

		[Fact]
		public void Report()
		{
			using var context = fixture.CreateContext();
			foreach (var selector in AllSelectors())
			{
				var error = TranslationError(context, selector);
				output.WriteLine($"MATH|{fixture.Name}|{selector}|{(error is null ? "ok" : "FAILS")}|{error}");
			}
		}
	}
}
