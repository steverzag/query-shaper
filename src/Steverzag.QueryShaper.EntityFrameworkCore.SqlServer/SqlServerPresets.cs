using System.Data.SqlTypes;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>The presets for EF Core's SQL Server provider, for <see cref="QueryShaperOptions.QueryPreset"/>.</summary>
	/// <remarks>Measured on EF Core 10 with SQL Server 2022; the tables are in <c>docs/query-shaper/reference/providers.md</c>.</remarks>
	public static class SqlServerPresets
	{
		/// <summary>The collation <see cref="Default"/> folds accents with: <c>Latin1_General_100_CS_AI</c>.</summary>
		public const string AccentInsensitiveCollation = "Latin1_General_100_CS_AI";

		private static readonly HashSet<Type> DateTimeTypes = [typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan)];

		private static readonly string[] DateDifferences =
		[
			SelectorDefaults.DateDiffDays, SelectorDefaults.DateDiffHours, SelectorDefaults.DateDiffMinutes, SelectorDefaults.DateDiffSeconds,
			SelectorDefaults.DateDiffWeeks, SelectorDefaults.DateDiffMonths, SelectorDefaults.DateDiffYears,
		];

		// PropertySelectors 1.3.0's; by name, so the preset also works with 1.2.0, which doesn't have it.
		private const string TimeSpanLiteral = "TimeSpan";

		private const string DateTimeOffsetLiteral = "DateTimeOffset";

		private static readonly Expression EfFunctions = Expression.Property(null, typeof(EF), nameof(EF.Functions));

		private static readonly MethodInfo Collate = typeof(RelationalDbFunctionsExtensions)
			.GetMethod(nameof(RelationalDbFunctionsExtensions.Collate))!.MakeGenericMethod(typeof(string));

		// One date or time member deep; the members of Guid and decimal, which no provider translates, hidden, and so is the built-in
		// DistinctBy, which EF Core 10 translates on none of them.
		private static SelectorPolicy OneDateTimeMemberDeep { get; } = SelectorPolicy.All
			.InlineValuesOf(typeof(decimal))
			.Except(context => context.SourceType is { } source && DateTimeTypes.Contains(source) && DateTimeTypes.Contains(context.Type))
			.Except((type, _) => type == typeof(Guid) || type == typeof(decimal))
			.ExceptFunctions(f => f.IsBuiltIn && f.Name == SelectorDefaults.FilterDistinctBy);

		/// <summary>
		/// The SQL Server preset. Members: one date or time member deep, members of all five date and time types. It sorts
		/// every type and runs every condition. <c>Diff…</c> runs through <c>DATEDIFF</c> (whole minutes, then the rest in
		/// microseconds), and on a <see cref="DateTimeOffset"/> <c>DiffMonths</c> / <c>DiffYears</c> read its parts
		/// <c>AT TIME ZONE 'UTC'</c>. <c>Max</c> and <c>Min</c> of a <see cref="bool"/> run over 1 and 0. Accents are folded with the <see cref="AccentInsensitiveCollation"/> collation. Decimal
		/// values are written into the query (<see cref="SelectorPolicy.InlineValuesOf"/>): SQL Server would round a decimal
		/// parameter to the scale EF gives it, such as <c>decimal(18,2)</c>. A <see cref="TimeSpan"/> is stored as <c>time</c>, so a
		/// literal below zero or of 24 hours or more is refused. The text of a <see cref="Guid"/> is in lowercase, as in .NET.
		/// </summary>
		public static QueryPreset Default { get; } = new()
		{
			Policy = DateDifferences.Aggregate(
				MidnightDates.AsDateTimes(GuidText.InLowercase(CommonRewrites.Add(OneDateTimeMemberDeep)))
					.RewriteBuiltIn(TimeSpanLiteral, _ => true, WithinOneDay)
					.RewriteBuiltIn(DateTimeOffsetLiteral, _ => true, KeepOffset)
					.RewriteBuiltIn(SelectorDefaults.FilterTake, _ => true, TakeAfterSkip)
					.Only<DateTime>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute, d => d.Second, d => d.Millisecond,
						d => d.Microsecond, d => d.Nanosecond, d => d.Date, d => d.DayOfYear, d => d.TimeOfDay)
					.Only<DateTimeOffset>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute, d => d.Second, d => d.Millisecond,
						d => d.Microsecond, d => d.Nanosecond, d => d.Date, d => d.DayOfYear, d => d.TimeOfDay)
					.Only<DateOnly>(d => d.Year, d => d.Month, d => d.Day, d => d.DayOfYear, d => d.DayNumber)
					.Only<TimeOnly>(t => t.Hour, t => t.Minute, t => t.Second, t => t.Millisecond, t => t.Microsecond, t => t.Nanosecond)
					.Only<TimeSpan>(t => t.Hours, t => t.Minutes, t => t.Seconds, t => t.Milliseconds, t => t.Microseconds, t => t.Nanoseconds),
				(policy, name) => policy.RewriteBuiltIn(name, _ => true, DateDifference.Instance.Visit))
				.RewriteBuiltIn(SelectorDefaults.MaxAggregateFunction, _ => true, BooleanExtremes.Rewrite)
				.RewriteBuiltIn(SelectorDefaults.MinAggregateFunction, _ => true, BooleanExtremes.Rewrite),
			FoldAccents = text => Expression.Call(Collate, EfFunctions, text, Expression.Constant(AccentInsensitiveCollation)),
			FullDateTime = MidnightDates.AsDateTime,
			RecognizeDataError = DataErrorOf,
		};

		private static DataError? DataErrorOf(Exception exception) => exception switch
		{
			SqlException { Number: 8115 or 232 or 220 } => DataError.Overflow,
			SqlException { Number: 517 } => DataError.DateOutOfRange,
			SqlException { Number: 536 or 537 or 3623 or 8134 } => DataError.InvalidArgument,
			// An aggregate inside another, in a WHERE, in TOP or OFFSET, across an APPLY, or beside a column that isn't grouped.
			SqlException { Number: 130 or 147 or 162 or 4101 or 8120 } => DataError.NestedAggregate,
			// An aggregate of a row's collection whose value reads the element and the row.
			SqlException { Number: 8124 } => DataError.AggregateReadsRoot,
			// A decimal(38) the server computed and .NET's decimal can't hold.
			SqlTypeException when !exception.Message.Contains(nameof(SqlDateTime), StringComparison.Ordinal) => DataError.Overflow,
			_ => null,
		};

		// A TimeSpan is a time column. A literal past a day fails as a parameter, and as a constant EF Core writes it without its days or its sign.
		private static Expression WithinOneDay(Expression built)
			=> WrittenValue(built) is TimeSpan value && (value < TimeSpan.Zero || value >= TimeSpan.FromDays(1))
				? throw new SelectorParseException($"'{TimeSpanLiteral}(\"{value:c}\")' is out of range: this database holds durations from 00:00:00 to under 24 hours.", TimeSpanLiteral)
				: built;

		// EF Core takes two constants of the same instant as equal, so a query cached for one would give the other its offset. A parameter is sent each time.
		private static Expression KeepOffset(Expression built)
			=> built is ConstantExpression { Value: DateTimeOffset { Offset.Ticks: not 0 } value } ? Sent.AsParameter(value, built.Type) : built;

		private sealed class Sent<T>(T value)
		{
			public T Value { get; } = value;
		}

		private static class Sent
		{
			// EF Core sends a member of an object as a parameter.
			public static Expression AsParameter<T>(T value, Type type)
			{
				var sent = Expression.Property(Expression.Constant(new Sent<T>(value)), nameof(Sent<T>.Value));
				return type == typeof(T) ? sent : Expression.Convert(sent, type);
			}
		}

		// A literal is a constant, or a member of one when it's sent as a parameter.
		private static object? WrittenValue(Expression literal) => literal switch
		{
			ConstantExpression constant => constant.Value,
			MemberExpression { Expression: ConstantExpression { Value: { } holder }, Member: FieldInfo field } => field.GetValue(holder),
			MemberExpression { Expression: ConstantExpression { Value: { } holder }, Member: PropertyInfo property } => property.GetValue(holder),
			_ => null,
		};

		// Take after Skip is a FETCH, which SQL Server refuses for zero rows. The condition puts the Skip in a subquery, so the Take is a TOP.
		private static Expression TakeAfterSkip(Expression built)
		{
			if (built is not MethodCallExpression { Arguments: [var rows, var count] } call || count is ConstantExpression || !HasSkip(rows))
				return built;

			var element = call.Method.GetGenericArguments();
			var any = Expression.Lambda(Expression.GreaterThan(count, Expression.Constant(0)), Expression.Parameter(element[0], "x"));
			return call.Update(call.Object, [Expression.Call(typeof(Enumerable), nameof(Enumerable.Where), element, rows, any), count]);
		}

		private static bool HasSkip(Expression rows)
		{
			while (rows is MethodCallExpression { Arguments: [var source, ..] } call && call.Method.DeclaringType == typeof(Enumerable))
			{
				if (call.Method.Name == nameof(Enumerable.Skip))
					return true;
				rows = source;
			}
			return false;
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

			private static readonly MethodInfo AtTimeZone = typeof(SqlServerDbFunctionsExtensions)
				.GetMethod(nameof(SqlServerDbFunctionsExtensions.AtTimeZone), [typeof(DbFunctions), typeof(DateTimeOffset), typeof(string)])!;

			private static Expression DateDiff(string name, Type type, Expression start, Expression end)
				=> Expression.Call(typeof(SqlServerDbFunctionsExtensions).GetMethod(name, [typeof(DbFunctions), type, type])!, EfFunctions, start, end);

			// EF Core gives a constant in DATEADD the type datetime, which has no offset, rounds the milliseconds and starts in 1753.
			private static Expression Typed(Expression start) => WorkedOut(start) switch
			{
				DateTime date => Sent.AsParameter(date, start.Type),
				DateTimeOffset date => Sent.AsParameter(date, start.Type),
				_ => InnerStarts.Instance.Visit(start),
			};

			// EF Core makes a constant of a literal with a function on it too, such as AddDays(1).
			private static object? WorkedOut(Expression start)
			{
				if (start is ConstantExpression constant)
					return constant.Value;
				if (!Literals.Only(start))
					return null;
				try
				{
					return Expression.Lambda<Func<object?>>(Expression.Convert(start, typeof(object))).Compile(preferInterpretation: true)();
				}
				catch (ArgumentOutOfRangeException)
				{
					return null;
				}
			}

			// The literal that a function with a value of the row adds to: AddDays(Id).
			private sealed class InnerStarts : ExpressionVisitor
			{
				public static readonly InnerStarts Instance = new();

				protected override Expression VisitMethodCall(MethodCallExpression node)
					=> node.Object is { } date && DateTimeTypes.Contains(date.Type) ? node.Update(Typed(date), node.Arguments) : base.VisitMethodCall(node);
			}

			// Literals, also one held as a parameter, and the functions of a date: not the clock, a row or an app's function.
			private sealed class Literals : ExpressionVisitor
			{
				private bool _others;

				public static bool Only(Expression value)
				{
					var literals = new Literals();
					literals.Visit(value);
					return !literals._others;
				}

				public override Expression? Visit(Expression? node)
				{
					_others |= node switch
					{
						null or ConstantExpression or UnaryExpression or BinaryExpression or ConditionalExpression => false,
						MemberExpression { Expression: ConstantExpression } => false,
						MemberExpression { Expression: { } date } => !DateTimeTypes.Contains(date.Type),
						MethodCallExpression { Object: { } date } => !DateTimeTypes.Contains(date.Type),
						_ => true,
					};
					return _others ? node : base.Visit(node);
				}
			}

			protected override Expression VisitMember(MemberExpression node)
			{
				// DiffMonths and DiffYears read a DateTimeOffset's parts in UTC; SQL Server has no UtcDateTime, but AT TIME ZONE 'UTC'.
				if (node is { Member: PropertyInfo part, Expression: MemberExpression { Member: PropertyInfo { Name: nameof(DateTimeOffset.UtcDateTime) } utc, Expression: { } offset } }
					&& utc.DeclaringType == typeof(DateTimeOffset)
					&& typeof(DateTimeOffset).GetProperty(part.Name) is { } offsetPart)
				{
					var inUtc = Expression.Call(AtTimeZone, EfFunctions, Visit(offset), Expression.Constant("UTC"));
					return Expression.Property(inUtc, offsetPart);
				}

				var visited = (MemberExpression)base.VisitMember(node);
				if (visited.Member.DeclaringType != typeof(TimeSpan) || !SecondsPerUnit.TryGetValue(visited.Member.Name, out var perUnit)
					|| visited.Expression is not BinaryExpression { NodeType: ExpressionType.Subtract } subtraction
					|| subtraction.Left.Type != subtraction.Right.Type
					|| (subtraction.Left.Type != typeof(DateTime) && subtraction.Left.Type != typeof(DateTimeOffset)))
					return visited;

				var type = subtraction.Left.Type;
				var (end, start) = (subtraction.Left, subtraction.Right);

				// Whole minutes, then the remainder in microseconds: exact, and DATEDIFF's int doesn't overflow for about 4,000 years.
				var minutes = DateDiff(nameof(SqlServerDbFunctionsExtensions.DateDiffMinute), type, start, end);
				var shifted = Expression.Call(Typed(start), type.GetMethod(nameof(DateTime.AddMinutes), [typeof(double)])!, Expression.Convert(minutes, typeof(double)));
				var microseconds = DateDiff(nameof(SqlServerDbFunctionsExtensions.DateDiffMicrosecond), type, shifted, end);
				var seconds = Expression.Add(
					Expression.Multiply(Expression.Convert(minutes, typeof(double)), Expression.Constant(60.0)),
					Expression.Divide(Expression.Convert(microseconds, typeof(double)), Expression.Constant(1_000_000.0)));

				return perUnit == 1 ? seconds : Expression.Divide(seconds, Expression.Constant(perUnit));
			}

			protected override Expression VisitBinary(BinaryExpression node)
			{
				var visited = base.VisitBinary(node);
				if (visited is BinaryExpression
					{
						NodeType: ExpressionType.Subtract,
						Left: MemberExpression { Member.Name: nameof(DateOnly.DayNumber), Expression: { } end } left,
						Right: MemberExpression { Member.Name: nameof(DateOnly.DayNumber), Expression: { } start } right,
					}
					&& left.Member.DeclaringType == typeof(DateOnly) && right.Member.DeclaringType == typeof(DateOnly))
				{
					return DateDiff(nameof(SqlServerDbFunctionsExtensions.DateDiffDay), typeof(DateOnly), start, end);
				}

				return visited;
			}
		}
	}
}
