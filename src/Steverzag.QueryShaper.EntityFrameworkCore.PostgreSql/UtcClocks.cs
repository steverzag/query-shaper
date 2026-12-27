using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// <c>.DateTime</c> and <c>.Date</c> of a <see cref="DateTimeOffset"/> inside the functions that pass a date on. EF sends it as a <c>timestamp</c>, and an aggregate or a
	/// <c>First()</c> of it casts that back to a <c>timestamptz</c> in the session's time zone, so the date after it can be another day. <c>UtcDateTime</c> is
	/// the same moment, always a <c>timestamptz</c>. It stays next to a <see cref="DateTime"/> column, which can be a <c>timestamp</c>: Npgsql refuses to mix them.
	/// </summary>
	internal static class UtcClocks
	{
		// ToTimeOnly is PropertySelectors 1.3.0's: by name, so the preset also works with 1.2.0.
		private static readonly string[] Functions =
		[
			SelectorDefaults.MaxAggregateFunction, SelectorDefaults.MinAggregateFunction, SelectorDefaults.ElementFirst, SelectorDefaults.ElementLast,
			SelectorDefaults.ToDateOnly, "ToTimeOnly", SelectorDefaults.In,
			SelectorDefaults.DateDiffDays, SelectorDefaults.DateDiffHours, SelectorDefaults.DateDiffMinutes, SelectorDefaults.DateDiffSeconds,
			SelectorDefaults.DateDiffWeeks, SelectorDefaults.DateDiffMonths, SelectorDefaults.DateDiffYears,
		];

		public static SelectorPolicy Read(SelectorPolicy policy)
			=> Functions.Aggregate(policy, (current, name) => current.RewriteBuiltIn(name, _ => true, Rewrite));

		private static Expression Rewrite(Expression built)
		{
			var values = new Values();
			var rewritten = values.Visit(built);
			return values.HasClock && !values.HasColumn ? rewritten : built;
		}

		// Only the dates that reach the result: the test of a condition, or of a Where, can compare others.
		private sealed class Values : ExpressionVisitor
		{
			public bool HasClock { get; private set; }

			public bool HasColumn { get; private set; }

			protected override Expression VisitMember(MemberExpression node)
			{
				if (node.Member.DeclaringType == typeof(DateTimeOffset))
				{
					if (node.Type != typeof(DateTime))
						return node;
					HasClock = true;
					var utc = Expression.Property(node.Expression!, nameof(DateTimeOffset.UtcDateTime));
					return node.Member.Name == nameof(DateTimeOffset.Date) ? Expression.Property(utc, nameof(DateTime.Date)) : utc;
				}
				if (node.Member.DeclaringType is { } declaring && (Nullable.GetUnderlyingType(declaring) is not null || declaring == typeof(DateTime) || declaring == typeof(TimeSpan)))
					return base.VisitMember(node);
				HasColumn |= (Nullable.GetUnderlyingType(node.Type) ?? node.Type) == typeof(DateTime);
				return node;
			}

			protected override Expression VisitConditional(ConditionalExpression node) => node.Update(node.Test, Visit(node.IfTrue), Visit(node.IfFalse));

			// Read on the same clock.
			protected override Expression VisitConstant(ConstantExpression node)
				=> node.Value is DateTime { Kind: DateTimeKind.Unspecified } date ? Expression.Constant(DateTime.SpecifyKind(date, DateTimeKind.Utc), node.Type) : node;

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				if (node.Method.DeclaringType != typeof(Enumerable) || node.Arguments.Count == 0)
					return base.VisitMethodCall(node);

				var rest = node.Arguments.Skip(1);
				switch (node.Method.Name)
				{
					case nameof(Enumerable.Select) or nameof(Enumerable.Max) or nameof(Enumerable.Min) when node.Arguments is [_, LambdaExpression value]:
						return node.Update(null, [node.Arguments[0], Visit(value)]);
					case nameof(Enumerable.Contains):
						return base.VisitMethodCall(node);
					default:
						return node.Update(null, [Visit(node.Arguments[0]), .. rest]);
				}
			}
		}
	}
}
