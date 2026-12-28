using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// <c>.DateTime</c> of a <see cref="DateTimeOffset"/> inside an aggregate, <c>First()</c> or <c>Last()</c>. EF sends it as a <c>timestamp</c> and casts it back
	/// to a <c>timestamptz</c> there, in the session's time zone, so it becomes another moment. The rows give a UTC one instead, and the result is a
	/// <c>timestamp</c> again, like every other <c>.DateTime</c>: adding months to a <c>timestamptz</c> depends on the session too.
	/// </summary>
	internal static class UtcClocks
	{
		private static readonly string[] Functions =
			[SelectorDefaults.MaxAggregateFunction, SelectorDefaults.MinAggregateFunction, SelectorDefaults.ElementFirst, SelectorDefaults.ElementLast];

		public static SelectorPolicy Read(SelectorPolicy policy)
			=> Functions.Aggregate(policy, (current, name) => current.RewriteBuiltIn(name, _ => true, Rewrite));

		private static Expression Rewrite(Expression built)
		{
			if (!SpecifiedKind.IsDateTime(built.Type))
				return built;
			var values = new Values();
			var rewritten = values.Visit(built);
			return values.HasClock && !values.HasColumn ? SpecifiedKind.As(DateTimeKind.Unspecified, rewritten) : built;
		}

		// Only the dates that reach the result: the test of a condition, or of a Where, can compare others.
		private sealed class Values : ExpressionVisitor
		{
			public bool HasClock { get; private set; }

			// A DateTime column can be a timestamp or a timestamptz: it's left as it's written.
			public bool HasColumn { get; private set; }

			protected override Expression VisitMember(MemberExpression node)
			{
				if (!SpecifiedKind.IsDateTime(node.Type) || node.Expression is null)
					return node;
				if (SpecifiedKind.Sent(node) is { } sent)
					return sent.Kind == DateTimeKind.Utc ? node : SentInUtc(sent, node);
				if (node.Member.DeclaringType == typeof(DateTimeOffset))
				{
					if (node.Member.Name != nameof(DateTimeOffset.DateTime))
						return node.Member.Name == nameof(DateTimeOffset.UtcDateTime) ? node : SpecifiedKind.As(DateTimeKind.Utc, node);
					HasClock = true;
					return Expression.Property(node.Expression, nameof(DateTimeOffset.UtcDateTime));
				}
				if (node.Member.DeclaringType == typeof(DateTime))
					return OnClock(node, node.Expression);
				if (node.Member.DeclaringType is { } declaring && Nullable.GetUnderlyingType(declaring) is not null)
					return base.VisitMember(node);
				HasColumn = true;
				return node;
			}

			private static MemberExpression SentInUtc(DateTime sent, MemberExpression node)
			{
				var holder = Activator.CreateInstance(node.Member.DeclaringType!, [DateTime.SpecifyKind(sent, DateTimeKind.Utc)])!;
				return Expression.Property(Expression.Constant(holder), node.Member.Name);
			}

			// AddMonths and the like, and .Date, on the date as it's written: only their result is made UTC.
			private Expression OnClock(Expression node, Expression date)
			{
				Visit(date);
				return new Clocks().In(date) ? SpecifiedKind.As(DateTimeKind.Utc, node) : node;
			}

			protected override Expression VisitConditional(ConditionalExpression node) => node.Update(node.Test, Visit(node.IfTrue), Visit(node.IfFalse));

			protected override Expression VisitConstant(ConstantExpression node)
				=> node.Value is DateTime { Kind: DateTimeKind.Unspecified } date ? Expression.Constant(DateTime.SpecifyKind(date, DateTimeKind.Utc), node.Type) : node;

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				if (SpecifiedKind.Of(node) is { } kind)
				{
					// An aggregate already rewritten, inside this one.
					HasClock |= kind == DateTimeKind.Unspecified;
					return kind == DateTimeKind.Unspecified ? node.Arguments[0] : node;
				}
				if (node.Method.DeclaringType == typeof(DateTime) && node.Object is { } date)
					return OnClock(node, date);
				if (node.Method.DeclaringType != typeof(Enumerable) || node.Arguments.Count == 0)
					return node;

				// The dates come from the source, unless a lambda reads them from its rows.
				var arguments = node.Arguments.ToArray();
				if (node.Method.Name is nameof(Enumerable.Select) or nameof(Enumerable.Max) or nameof(Enumerable.Min) && arguments is [_, LambdaExpression value])
					arguments[1] = Expression.Lambda(value.Type, Visit(value.Body), value.Parameters);
				if (node.Arguments[0].Type is { } source && SelectorExpressions.TryGetEnumerableElementType(source, out var element) && SpecifiedKind.IsDateTime(element!))
					arguments[0] = Visit(arguments[0]);
				return node.Update(null, arguments);
			}
		}

		// Whether a date is read with .DateTime, or .Date, and so is a timestamp.
		private sealed class Clocks : ExpressionVisitor
		{
			private bool _found;

			public bool In(Expression date)
			{
				Visit(date);
				return _found;
			}

			protected override Expression VisitMember(MemberExpression node)
			{
				_found |= node.Member.DeclaringType == typeof(DateTimeOffset) && node.Member.Name is nameof(DateTimeOffset.DateTime) or nameof(DateTimeOffset.Date);
				return base.VisitMember(node);
			}
		}
	}
}
