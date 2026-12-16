using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;
using Xunit.Abstractions;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// The math functions on each provider, through its preset (decision 097): every one runs, or the preset refuses it, and
	/// <c>Round</c> rounds a half away from zero as it does in memory (101). The report prints what translates without the
	/// preset, for the probes.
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

		private static IEnumerable<string> AllSelectors() => from c in Columns from f in Functions select $"{c}|{f}";

		private static ConditionNode Node(string selector, FilterCondition condition, FilterValue value)
			=> new() { Field = selector, Condition = condition, Value = value };

		private string? PresetError(MomentContext context, string selector)
		{
			try
			{
				_ = fixture.Shaper.Filter(context.Scalars, [Node(selector, FilterCondition.GreaterThan, -1_000_000)]).ToQueryString();
				return null;
			}
			catch (QueryRequestException ex) when (ex.Detail.Contains("isn't available for"))
			{
				return null;
			}
			catch (InvalidOperationException ex)
			{
				return ex.Message.Split('\n')[0];
			}
		}

		private static string? PlainError(MomentContext context, string selector)
		{
			try
			{
				_ = context.Scalars.Where([Node(selector, FilterCondition.GreaterThan, -1_000_000)]).ToQueryString();
				return null;
			}
			catch (InvalidOperationException ex)
			{
				return ex.Message.Split('\n')[0];
			}
		}

		[Fact]
		public void ThroughThePreset_EveryFunctionTranslates_OrIsRefused()
		{
			using var context = fixture.CreateContext();
			var failing = AllSelectors().Select(s => (Selector: s, Error: PresetError(context, s))).Where(r => r.Error is not null).ToList();

			Assert.True(failing.Count == 0, string.Join(Environment.NewLine, failing.Select(f => $"{f.Selector}: {f.Error}")));
		}

		private static readonly SelectorPolicy DatabaseRounding = SelectorPolicy.All.RewriteBuiltIn("Round", _ => true, built =>
		{
			var call = (MethodCallExpression)built;
			var method = typeof(Math).GetMethod(nameof(Math.Round), [.. call.Method.GetParameters().Select(p => p.ParameterType), typeof(MidpointRounding)])!;
			return Expression.Call(method, [.. call.Arguments, Expression.Constant(MidpointRounding.AwayFromZero)]);
		});

		public static TheoryData<string> Rounding =>
		[
			"Real|Round()", "Real|Round(1)", "Single|Round()", "Number|Round(2)",
			"Real|Round(Id)", "Amount|Round(Id)", "Real|Round(Id + 1)", "Real|Round(Big - Big + 1)",
			"Amount|Round()", "Amount|Round(1)", "(Amount * -1)|Round(1)", "Real|Ceiling()", "Amount|Floor()", "Amount|Truncate()",
		];

		[Theory]
		[MemberData(nameof(Rounding))]
		public void ThroughThePreset_RoundingAtMidpoints_IsTheDatabases_HalfAwayFromZero(string selector)
		{
			if (!fixture.ComparesComputedDecimals && selector.Contains(nameof(Scalar.Amount)))
				return;

			var parameter = Expression.Parameter(typeof(Scalar), "s");
			var body = Expression.Convert(SelectorExpressions.CreateMemberAccess(parameter, DatabaseRounding.Parse<Scalar>(selector)), typeof(object));
			var read = Expression.Lambda<Func<Scalar, object>>(body, parameter).Compile();
			using var context = fixture.CreateContext();

			// Rows 1 and 2 hold midpoints: Real 10.25 and 9.5, Single 2.5, Amount 10.5 and 9.25. Round is C#'s (half to even)
			// in memory; the databases' ROUND rounds a half away from zero (decision 138), so that's the expected value.
			foreach (var row in fixture.Scalars)
			{
				FilterValue value = read(row) switch { double d => d, float f => f, decimal m => m, int i => i, var other => throw new InvalidOperationException($"No filter value for {other}.") };
				var ids = fixture.Shaper.Filter(context.Scalars, [Node(selector, FilterCondition.Equals, value)]).Select(s => s.Id).ToList();
				Assert.True(ids.Contains(row.Id), $"{selector} of row {row.Id} is {read(row)} in memory; the database matched [{string.Join(",", ids)}].");
			}
		}

		[Fact]
		public void ThroughThePreset_TheRoundedValueIsRight()
		{
			using var context = fixture.CreateContext();

			// Row 1: Real = 10.25, Number = 10. Rows 2 and 3: 9.5 and -3.
			Assert.Equal([1], fixture.Shaper.Filter(context.Scalars, [Node("Real|Round(1)", FilterCondition.Equals, 10.3)]).Select(s => s.Id).ToList());
			Assert.Equal([1], fixture.Shaper.Filter(context.Scalars, [Node("Number|Round(2)", FilterCondition.Equals, 10.0)]).Select(s => s.Id).ToList());
			Assert.Equal([1, 2], fixture.Shaper.Filter(context.Scalars, [Node("Real|Round(0)", FilterCondition.Equals, 10.0)]).Select(s => s.Id).Order().ToList());
		}

		[Fact]
		public void Report()
		{
			using var context = fixture.CreateContext();
			foreach (var selector in AllSelectors())
			{
				var plain = PlainError(context, selector);
				var preset = PresetError(context, selector);
				output.WriteLine($"MATH|{fixture.Name}|{selector}|{(plain is null ? "ok" : "FAILS")}|{(preset is null ? "ok" : "FAILS")}|{preset ?? plain}");
			}
		}
	}
}
