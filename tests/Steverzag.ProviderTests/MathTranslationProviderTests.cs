using Microsoft.EntityFrameworkCore;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Filtering;
using Xunit.Abstractions;

namespace Steverzag.ProviderTests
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
			"$FN_MATH_CEILING", "$FN_MATH_FLOOR", "$FN_MATH_ROUND", "$FN_MATH_ROUND(2)", "$FN_MATH_TRUNCATE", "$FN_MATH_SIGN",
			"$FN_MATH_POW(2)", "$FN_MATH_SQRT", "$FN_MATH_EXP", "$FN_MATH_LOG", "$FN_MATH_LOG10",
			"$FN_MATH_SIN", "$FN_MATH_COS", "$FN_MATH_TAN", "$FN_MATH_ASIN", "$FN_MATH_ACOS", "$FN_MATH_ATAN", "$FN_MATH_ATAN2(1)",
			"$FN_MATH_MAX(1)", "$FN_MATH_MIN(1)",
		];

		// double, float, decimal and int columns of Scalar.
		public static readonly string[] Columns = [nameof(Scalar.Real), nameof(Scalar.Single), nameof(Scalar.Amount), nameof(Scalar.Number)];

		private static readonly string[] DecimalRounding = ["$FN_MATH_CEILING", "$FN_MATH_FLOOR", "$FN_MATH_ROUND", "$FN_MATH_ROUND(2)", "$FN_MATH_TRUNCATE"];

		// What fails without any fallback: measured on EF Core 9 with SQLite, SQL Server 2022 and PostgreSQL 17.
		private HashSet<string> ExpectedFailures() => fixture.Provider switch
		{
			// Math.Round(decimal, …) and friends: covered by UseDecimalMathAsDouble.
			Provider.Sqlite => [.. DecimalRounding.Select(f => $"{nameof(Scalar.Amount)}|{f}")],
			// Math.Round(double, int): PostgreSQL has no round(double precision, int). Covered by UseDoubleRoundingAsDecimal.
			Provider.PostgreSql => [$"{nameof(Scalar.Real)}|$FN_MATH_ROUND(2)", $"{nameof(Scalar.Single)}|$FN_MATH_ROUND(2)", $"{nameof(Scalar.Number)}|$FN_MATH_ROUND(2)"],
			_ => [],
		};

		private static IEnumerable<string> AllSelectors() => from c in Columns from f in Functions select $"{c}|{f}";

		private static IQueryable<Scalar> Where(MomentContext context, string selector, FilterCondition condition, FilterValue value)
			=> context.Scalars.ApplyLogicsFilter([new ConditionNode { Field = selector, Condition = condition, Value = value }]);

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
			var expected = fixture.Provider == Provider.Sqlite ? ExpectedFailures() : [];

			Assert.True(failing.SetEquals(expected), $"Failing: {string.Join(", ", failing.Order())}");
		}

		[Fact]
		public void WithDoubleRounding_PostgreSqlRoundsInNumeric_OtherProvidersAreUnchanged()
		{
			const string selector = "Real|$FN_MATH_ROUND(1)";
			using var plain = fixture.CreateContext();
			using var rounding = WithRounding();

			var sql = Where(rounding, selector, FilterCondition.GreaterThan, 0).ToQueryString();
			if (fixture.Provider == Provider.PostgreSql)
				Assert.Contains("::numeric", sql);
			else
				Assert.Equal(Where(plain, selector, FilterCondition.GreaterThan, 0).ToQueryString(), sql);
		}

		[Fact]
		public void WithDoubleRounding_TheRoundedValueIsRight()
		{
			using var context = WithRounding();

			// Row 1: Real = 10.25, Number = 10. Rows 2 and 3: 9.5 and -3.
			Assert.Equal([1], Where(context, "Real|$FN_MATH_ROUND(1)", FilterCondition.Equals, 10.3).Select(s => s.Id).ToList());
			Assert.Equal([1], Where(context, "Number|$FN_MATH_ROUND(2)", FilterCondition.Equals, 10.0).Select(s => s.Id).ToList());
			Assert.Equal([1, 2], Where(context, "Real|$FN_MATH_ROUND(0)", FilterCondition.Equals, 10.0).Select(s => s.Id).Order().ToList());
		}

		[Fact]
		public void Report()
		{
			using var context = fixture.CreateContext();
			foreach (var selector in AllSelectors())
			{
				var error = TranslationError(context, selector);
				output.WriteLine($"MATH|{fixture.Provider}|{selector}|{(error is null ? "ok" : "FAILS")}|{error}");
			}
		}
	}

	public sealed class SqliteMathTranslationTests(SqliteFixture fixture, ITestOutputHelper output) : MathTranslationProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqlServerMathTranslationTests(SqlServerFixture fixture, ITestOutputHelper output) : MathTranslationProviderTests<SqlServerFixture>(fixture, output);

	public sealed class PostgreSqlMathTranslationTests(PostgreSqlFixture fixture, ITestOutputHelper output) : MathTranslationProviderTests<PostgreSqlFixture>(fixture, output);
}
