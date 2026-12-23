using System.Collections.Frozen;
using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>The presets for EF Core's SQLite provider, for <see cref="QueryShaperOptions.QueryPreset"/>.</summary>
	/// <remarks>Measured on EF Core 10; the tables are in <c>docs/query-shaper/reference/providers.md</c>.</remarks>
	public static class SqlitePresets
	{
		private static readonly HashSet<Type> DateTimeTypes = [typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan)];

		private static readonly HashSet<string> DateDifferences =
		[
			SelectorDefaults.DateDiffDays, SelectorDefaults.DateDiffHours, SelectorDefaults.DateDiffMinutes, SelectorDefaults.DateDiffSeconds,
			SelectorDefaults.DateDiffWeeks, SelectorDefaults.DateDiffMonths, SelectorDefaults.DateDiffYears,
		];

		private static readonly HashSet<string> DateAdds =
		[
			SelectorDefaults.DateAddYears, SelectorDefaults.DateAddMonths, SelectorDefaults.DateAddDays, SelectorDefaults.DateAddHours,
			SelectorDefaults.DateAddMinutes, SelectorDefaults.DateAddSeconds, SelectorDefaults.DateAddMilliseconds,
		];

		private static readonly string[] DecimalMath =
		[
			SelectorDefaults.MathRound, SelectorDefaults.MathCeiling, SelectorDefaults.MathFloor, SelectorDefaults.MathTruncate,
			SelectorDefaults.ToInt, SelectorDefaults.ToLong,
		];

		// One date or time member deep; the members of Guid and decimal, which no provider translates, hidden, and so is the built-in
		// DistinctBy, which EF Core 10 translates on none of them.
		private static SelectorPolicy OneDateTimeMemberDeep { get; } = SelectorPolicy.All
			.Except(context => context.SourceType is { } source && DateTimeTypes.Contains(source) && DateTimeTypes.Contains(context.Type))
			.Except((type, _) => type == typeof(Guid) || type == typeof(decimal))
			.ExceptFunctions(f => f.IsBuiltIn && f.Name == SelectorDefaults.FilterDistinctBy);

		/// <summary>
		/// The SQLite preset. Members: one date or time member deep, more <see cref="DateTime"/> and <see cref="DateOnly"/>
		/// members than the other providers, and none of <see cref="DateTimeOffset"/>, <see cref="TimeOnly"/> or
		/// <see cref="TimeSpan"/>. It can't sort <see cref="ulong"/>, <see cref="DateTimeOffset"/> or <see cref="TimeSpan"/>.
		/// On <see cref="DateTimeOffset"/>, stored as text, the four comparisons don't translate and
		/// <see cref="FilterCondition.Equals"/> / <see cref="FilterCondition.NotEquals"/> compare the text, missing the same
		/// instant stored at another offset, so all six are refused, as are <c>Diff…</c> and the <c>Add…</c> functions.
		/// <c>Diff…</c> on a <see cref="DateTime"/> runs on ticks read through <c>julianday()</c>, accurate to about a
		/// millisecond. <c>Round</c>, <c>Ceiling</c>, <c>Floor</c>, <c>Truncate</c> and the casts to an integer on a
		/// <see cref="decimal"/>, stored as text, run in <see cref="double"/>. It can't fold accents, so a shaper with a search
		/// that ignores them fails to start. <c>Take</c> and <c>Skip</c> refuse a count read from the row.
		/// </summary>
		public static QueryPreset Default { get; } = new()
		{
			Policy = Rewrite(OrderedLast.RequireOrder(OneDateTimeMemberDeep)
				.Only<DateTime>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute, d => d.Second, d => d.Millisecond,
					d => d.Date, d => d.DayOfWeek, d => d.DayOfYear)
				.Only<DateOnly>(d => d.Year, d => d.Month, d => d.Day, d => d.DayOfWeek, d => d.DayOfYear, d => d.DayNumber)
				.Except((type, _) => type == typeof(DateTimeOffset) || type == typeof(TimeOnly) || type == typeof(TimeSpan))
				.ExceptFunctions(f => f.IsBuiltIn && f.PipedType == typeof(DateTimeOffset) && (DateDifferences.Contains(f.Name) || DateAdds.Contains(f.Name)))),
			UnsortableTypes = new[] { typeof(ulong), typeof(DateTimeOffset), typeof(TimeSpan) }.ToFrozenSet(),
			UnsupportedConditions = new UnsupportedCondition[]
			{
				new(typeof(DateTimeOffset), FilterCondition.Equals),
				new(typeof(DateTimeOffset), FilterCondition.NotEquals),
				new(typeof(DateTimeOffset), FilterCondition.GreaterThan),
				new(typeof(DateTimeOffset), FilterCondition.GreaterThanOrEqual),
				new(typeof(DateTimeOffset), FilterCondition.LessThan),
				new(typeof(DateTimeOffset), FilterCondition.LessThanOrEqual),
			}.ToFrozenSet(),
			FoldAccents = null,
			RecognizeDataError = DataErrorOf,
		};

		// SQLite reports these with its general error code, so only the message tells them apart.
		private static DataError? DataErrorOf(Exception exception) => exception is not Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 1 } ? null
			// EF Core's own decimal functions on the connection.
			: exception.Message.Contains("too large or too small for a Decimal", StringComparison.Ordinal) ? DataError.Overflow
			: exception.Message.Contains("misuse of aggregate", StringComparison.Ordinal) ? DataError.NestedAggregate
			: null;

		private static SelectorPolicy Rewrite(SelectorPolicy policy)
		{
			foreach (var name in new[] { SelectorDefaults.FilterTake, SelectorDefaults.FilterSkip })
				policy = policy.RewriteBuiltIn(name, _ => true, built => RowCount.In(built)
					? throw new SelectorParseException($"'{name}' can't read its count from the row in this database. Write a number, or name a value over all the rows in 'let' and use it as ':name'.", name)
					: built);
			foreach (var name in DecimalMath)
				policy = policy.RewriteBuiltIn(name, _ => true, DecimalMathAsDouble.Instance.Visit);
			foreach (var name in DateDifferences)
				policy = policy.RewriteBuiltIn(name, type => type == typeof(DateTime), DateDifference.Instance.Visit);
			return policy;
		}

		// Whether a Take or Skip has a count that reads the row: SQLite's LIMIT and OFFSET can't name a column.
		private sealed class RowCount : ExpressionVisitor
		{
			private bool _found;

			public static bool In(Expression built)
			{
				var visitor = new RowCount();
				visitor.Visit(built);
				return visitor._found;
			}

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				if (node.Method.Name is nameof(Enumerable.Take) or nameof(Enumerable.Skip)
					&& (node.Method.DeclaringType == typeof(Enumerable) || node.Method.DeclaringType == typeof(Queryable)))
					_found |= OuterParameter.In(node.Arguments[1]);
				return base.VisitMethodCall(node);
			}
		}

		private sealed class OuterParameter : ExpressionVisitor
		{
			private readonly HashSet<ParameterExpression> _own = [];
			private bool _found;

			public static bool In(Expression expression)
			{
				var visitor = new OuterParameter();
				visitor.Visit(expression);
				return visitor._found;
			}

			protected override Expression VisitLambda<T>(Expression<T> node)
			{
				_own.UnionWith(node.Parameters);
				return base.VisitLambda(node);
			}

			protected override Expression VisitParameter(ParameterExpression node)
			{
				_found |= !_own.Contains(node);
				return node;
			}
		}

		private sealed class RowRead : ExpressionVisitor
		{
			private bool _found;

			public static bool In(Expression expression)
			{
				var visitor = new RowRead();
				visitor.Visit(expression);
				return visitor._found;
			}

			protected override Expression VisitParameter(ParameterExpression node)
			{
				_found = true;
				return node;
			}
		}

		private sealed class DecimalMathAsDouble : ExpressionVisitor
		{
			public static readonly DecimalMathAsDouble Instance = new();

			private static readonly HashSet<string> Rewritten = [nameof(Math.Round), nameof(Math.Ceiling), nameof(Math.Floor), nameof(Math.Truncate)];

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				var visited = (MethodCallExpression)base.VisitMethodCall(node);
				if (visited.Method.DeclaringType != typeof(Math) || !Rewritten.Contains(visited.Method.Name) || !RowRead.In(visited))
					return visited;

				var arguments = visited.Arguments.Where(a => a.Type != typeof(MidpointRounding)).ToList();
				var isDecimal = visited.Method.ReturnType == typeof(decimal);
				if (isDecimal)
					arguments[0] = Expression.Convert(arguments[0], typeof(double));
				if (!isDecimal && arguments.Count == visited.Arguments.Count)
					return visited;

				var call = Expression.Call(typeof(Math).GetMethod(visited.Method.Name, [.. arguments.Select(a => a.Type)])!, arguments);
				return isDecimal ? Expression.Convert(call, typeof(decimal)) : call;
			}
		}

		private sealed class DateDifference : ExpressionVisitor
		{
			public static readonly DateDifference Instance = new();

			private static readonly Dictionary<string, double> SecondsPerUnit = new()
			{
				[nameof(TimeSpan.TotalDays)] = 86_400,
				[nameof(TimeSpan.TotalHours)] = 3_600,
				[nameof(TimeSpan.TotalMinutes)] = 60,
				[nameof(TimeSpan.TotalSeconds)] = 1,
			};

			private static readonly PropertyInfo TicksProperty = typeof(DateTime).GetProperty(nameof(DateTime.Ticks))!;
			private static readonly PropertyInfo DateProperty = typeof(DateTime).GetProperty(nameof(DateTime.Date))!;

			protected override Expression VisitMember(MemberExpression node)
			{
				var visited = (MemberExpression)base.VisitMember(node);
				if (visited.Member.DeclaringType != typeof(TimeSpan) || !SecondsPerUnit.TryGetValue(visited.Member.Name, out var perUnit)
					|| visited.Expression is not BinaryExpression { NodeType: ExpressionType.Subtract } subtraction
					|| subtraction.Left.Type != typeof(DateTime) || subtraction.Right.Type != typeof(DateTime))
					return visited;

				var difference = Expression.Subtract(Ticks(subtraction.Left), Ticks(subtraction.Right));
				return Expression.Divide(Expression.Convert(difference, typeof(double)), Expression.Constant(perUnit * TimeSpan.TicksPerSecond));
			}

			protected override Expression VisitBinary(BinaryExpression node)
			{
				var visited = base.VisitBinary(node);
				if (visited is BinaryExpression { NodeType: ExpressionType.LessThan or ExpressionType.LessThanOrEqual or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual or ExpressionType.Equal or ExpressionType.NotEqual } binary
					&& TimeOfDayOf(binary.Left) is { } left && TimeOfDayOf(binary.Right) is { } right)
				{
					return Expression.MakeBinary(binary.NodeType, SinceMidnight(left), SinceMidnight(right));
				}

				return visited;
			}

			private static Expression Ticks(Expression date) => Expression.Property(date, TicksProperty);

			private static Expression SinceMidnight(Expression date) => Expression.Subtract(Ticks(date), Ticks(Expression.Property(date, DateProperty)));

			private static Expression? TimeOfDayOf(Expression expression) =>
				expression is MemberExpression { Member: PropertyInfo { Name: nameof(DateTime.TimeOfDay) } property, Expression: { } date }
					&& property.DeclaringType == typeof(DateTime)
					? date
					: null;
		}
	}
}
