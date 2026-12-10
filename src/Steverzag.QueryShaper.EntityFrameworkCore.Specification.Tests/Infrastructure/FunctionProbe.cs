using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	/// <summary>
	/// Filters with one built-in function on one column, parsed without a preset, and reports whether the database
	/// translates it. It checks translation only; the provider tests check the values through the preset.
	/// </summary>
	public static class FunctionProbe
	{
		public sealed record Probe(string Function, Type PipedType, string Selector, Type Entity);

		private static readonly string[] Math =
		[
			SelectorDefaults.MathRound, SelectorDefaults.MathCeiling, SelectorDefaults.MathFloor, SelectorDefaults.MathTruncate,
			SelectorDefaults.MathSign, SelectorDefaults.MathSqrt, SelectorDefaults.MathExp, SelectorDefaults.MathLog,
		];

		private static readonly string[] DateAdds =
		[
			SelectorDefaults.DateAddYears, SelectorDefaults.DateAddMonths, SelectorDefaults.DateAddDays, SelectorDefaults.DateAddHours,
			SelectorDefaults.DateAddMinutes, SelectorDefaults.DateAddSeconds, SelectorDefaults.DateAddMilliseconds,
		];

		private static readonly string[] DateDifferences =
		[
			SelectorDefaults.DateDiffDays, SelectorDefaults.DateDiffHours, SelectorDefaults.DateDiffMinutes, SelectorDefaults.DateDiffSeconds,
			SelectorDefaults.DateDiffWeeks, SelectorDefaults.DateDiffMonths, SelectorDefaults.DateDiffYears,
		];

		private static readonly (string End, string Start, Type Type)[] Pairs =
		[
			(nameof(Span.End), nameof(Span.Start), typeof(DateTime)),
			(nameof(Span.EndOffset), nameof(Span.StartOffset), typeof(DateTimeOffset)),
			(nameof(Span.EndDay), nameof(Span.StartDay), typeof(DateOnly)),
		];

		private static readonly (string Column, Type Type)[] Numbers =
		[
			(nameof(Scalar.Real), typeof(double)), (nameof(Scalar.Single), typeof(float)),
			(nameof(Scalar.Amount), typeof(decimal)), (nameof(Scalar.Number), typeof(int)),
		];

		public static IEnumerable<Probe> Probes()
		{
			foreach (var function in Math)
			{
				foreach (var (column, type) in Numbers)
					yield return new(function, type, $"{column}|{function}()", typeof(Scalar));
			}
			foreach (var (column, type) in Numbers)
				yield return new(SelectorDefaults.MathRound, type, $"{column}|{SelectorDefaults.MathRound}(1)", typeof(Scalar));

			foreach (var type in new[] { typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly) })
			{
				foreach (var column in MemberProbe.Columns(type).Take(1))
				{
					foreach (var function in DateAdds)
						yield return new(function, type, $"{column}|{function}(1)", typeof(Moment));
				}
			}

			foreach (var function in DateDifferences)
			{
				foreach (var (end, start, type) in Pairs)
					yield return new(function, type, $"{end}|{function}({start})", typeof(Span));
			}
		}

		/// <summary>Whether the database translates the probe, or <see langword="null"/> when the function doesn't take the column.</summary>
		public static ProbeResult? Run(ProviderFixture fixture, Probe probe)
		{
			using var context = fixture.CreateContext();
			return probe.Entity == typeof(Scalar) ? Run(context.Scalars, probe.Selector)
				: probe.Entity == typeof(Span) ? Run(context.Spans, probe.Selector)
				: Run(context.Moments, probe.Selector);
		}

		private static ProbeResult? Run<T>(IQueryable<T> source, string text)
		{
			Expression body;
			var parameter = Expression.Parameter(typeof(T), "x");
			try
			{
				body = SelectorExpressions.CreateMemberAccess(parameter, (PropertySelector<T>)text);
			}
			catch (Exception ex) when (ex is SelectorParseException or InvalidOperationException or ArgumentException)
			{
				return null;
			}

			var type = Nullable.GetUnderlyingType(body.Type) ?? body.Type;
			var value = Expression.Convert(Expression.Constant(Activator.CreateInstance(type)), body.Type);
			var where = Expression.Lambda<Func<T, bool>>(Expression.NotEqual(body, value), parameter);
			try
			{
				_ = source.Where(where).ToQueryString();
				return new(text, ProbeOutcome.Ok);
			}
			catch (InvalidOperationException ex) when (ex.Message.Contains("could not be translated"))
			{
				return new(text, ProbeOutcome.NotTranslated);
			}
			catch (Exception ex)
			{
				return new(text, ProbeOutcome.Error, $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
			}
		}
	}
}
