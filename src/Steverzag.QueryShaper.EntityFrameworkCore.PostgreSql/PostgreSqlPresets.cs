using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>The presets for Npgsql's PostgreSQL provider, for <see cref="QueryShaperOptions.QueryPreset"/>.</summary>
	/// <remarks>Measured on EF Core 10 with PostgreSQL 17; the tables are in <c>docs/query-shaper/reference/providers.md</c>.</remarks>
	public static class PostgreSqlPresets
	{
		private static readonly HashSet<Type> DateTimeTypes = [typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan)];

		// PropertySelectors 1.3.0's; by name, so the preset also works with 1.2.0, which doesn't have it.
		private const string ToTimeOnly = "ToTimeOnly";

		private static readonly MethodInfo Unaccent = typeof(NpgsqlFullTextSearchDbFunctionsExtensions)
			.GetMethod(nameof(NpgsqlFullTextSearchDbFunctionsExtensions.Unaccent), [typeof(DbFunctions), typeof(string)])!;

		// One date or time member deep; the members of Guid and decimal, which no provider translates, hidden, and so is the built-in
		// DistinctBy, which EF Core 10 translates on none of them.
		private static SelectorPolicy OneDateTimeMemberDeep { get; } = SelectorPolicy.All
			.Except(context => context.SourceType is { } source && DateTimeTypes.Contains(source) && DateTimeTypes.Contains(context.Type))
			.Except((type, _) => type == typeof(Guid) || type == typeof(decimal))
			.ExceptFunctions(f => f.IsBuiltIn && f.Name == SelectorDefaults.FilterDistinctBy)
			// PostgreSQL has a date's day of the week as a number, so its text would be "5", not "Friday".
			.ExceptFunctions(f => f.IsBuiltIn && f.Name == SelectorDefaults.ToText && f.PipedType == typeof(DayOfWeek));

		/// <summary>
		/// The PostgreSQL preset. Members: one date or time member deep, members of all five date and time types. It sorts
		/// every type and runs every condition. <c>Round</c> on a <see cref="double"/> runs in <c>numeric</c>, which has
		/// <c>round(numeric, int)</c>; like every database's <c>ROUND</c>, it rounds a half away from zero. <c>Max</c> and <c>Min</c> of a <see cref="bool"/> run over 1 and 0, and of a
		/// <see cref="Guid"/> are a request error. <c>ToText</c> on a <see cref="DayOfWeek"/> is hidden: it would give the number. Accents are folded with <c>unaccent()</c>, so the database needs the
		/// <c>unaccent</c> extension for a search that ignores accents. A <see cref="DateTime"/> filter value is sent as the kind its
		/// field needs (<see cref="QueryPreset.DateTimeKindOf"/>); for a column, <c>MappedOnly</c> reads which from the model. A date past the year 9999, which PostgreSQL holds and .NET can't
		/// read, is a <see cref="DataError.DateOutOfRange"/>.
		/// </summary>
		public static QueryPreset Default { get; } = new()
		{
			Policy = UtcClocks.Read(UnorderedAggregates.DropOrder(CommonRewrites.Add(OneDateTimeMemberDeep)))
				.Only<DateTime>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute,
					d => d.Date, d => d.DayOfWeek, d => d.DayOfYear, d => d.TimeOfDay)
				.Only<DateTimeOffset>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute,
					d => d.Date, d => d.DayOfWeek, d => d.DayOfYear, d => d.TimeOfDay, d => d.DateTime, d => d.UtcDateTime)
				.Only<DateOnly>(d => d.Year, d => d.Month, d => d.Day, d => d.DayOfWeek, d => d.DayOfYear, d => d.DayNumber)
				.Only<TimeOnly>(t => t.Hour, t => t.Minute)
				.Only<TimeSpan>(t => t.Days, t => t.Hours, t => t.Minutes, t => t.Milliseconds,
					t => t.TotalDays, t => t.TotalHours, t => t.TotalSeconds, t => t.TotalMilliseconds)
				.RewriteBuiltIn(SelectorDefaults.ToDateOnly, _ => true, NullableDates.IntoBranches)
				.RewriteBuiltIn(ToTimeOnly, _ => true, NullableDates.IntoBranches)
				.RewriteBuiltIn(SelectorDefaults.MathRound, _ => true, RoundInNumeric.Instance.Visit)
				.RewriteBuiltIn(SelectorDefaults.ToInt, IsFractional, TruncateFirst)
				.RewriteBuiltIn(SelectorDefaults.ToLong, IsFractional, TruncateFirst)
				.RewriteBuiltIn(SelectorDefaults.MaxAggregateFunction, _ => true, built => Extreme(SelectorDefaults.MaxAggregateFunction, built))
				.RewriteBuiltIn(SelectorDefaults.MinAggregateFunction, _ => true, built => Extreme(SelectorDefaults.MinAggregateFunction, built)),
			FoldAccents = text => Expression.Call(Unaccent, Expression.Property(null, typeof(EF), nameof(EF.Functions)), text),
			DateTimeKindOf = TimestampKinds.NoModel.Of,
			ComparableDateTime = TimestampKinds.NoModel.Comparable,
			RecognizeDataError = DataErrorOf,
		};

		private static DataError? DataErrorOf(Exception exception) => exception switch
		{
			// A date PostgreSQL holds and .NET can't: Npgsql fails to read it.
			InvalidCastException { InnerException: ArgumentOutOfRangeException { ParamName: "ticks" } } => DataError.DateOutOfRange,
			// grouping_error: an aggregate inside another, or in a FILTER, WHERE, LIMIT or OFFSET.
			DbException { SqlState: "42803" } => DataError.NestedAggregate,
			_ => null,
		};

		private static Expression Extreme(string function, Expression built) => built.Type == typeof(Guid?)
			? throw new SelectorParseException($"'{function}' isn't available for a Guid value.", function)
			: BooleanExtremes.Rewrite(built);

		private static bool IsFractional(Type? type) => type == typeof(double) || type == typeof(float) || type == typeof(decimal);

		// PostgreSQL's cast rounds (2.7::int is 3); C#'s truncates.
		private static Expression TruncateFirst(Expression built)
		{
			if (built is not UnaryExpression { NodeType: ExpressionType.ConvertChecked or ExpressionType.Convert } cast)
				return built;

			var value = cast.Operand.Type == typeof(float) ? Expression.Convert(cast.Operand, typeof(double)) : cast.Operand;
			var truncate = Expression.Call(typeof(Math).GetMethod(nameof(Math.Truncate), [value.Type])!, value);
			return Expression.MakeUnary(cast.NodeType, truncate, cast.Type);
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

		private sealed class RoundInNumeric : ExpressionVisitor
		{
			public static readonly RoundInNumeric Instance = new();

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				var visited = (MethodCallExpression)base.VisitMethodCall(node);
				if (visited.Method.DeclaringType != typeof(Math) || visited.Method.Name != nameof(Math.Round)
					|| visited.Arguments[0].Type == typeof(decimal) || !RowRead.In(visited))
					return visited;

				var value = visited.Arguments[0];
				List<Expression> arguments = [ToNumeric(value), .. visited.Arguments.Skip(1)];
				var round = Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), [.. arguments.Select(a => a.Type)])!, arguments);
				return Expression.Convert(round, value.Type);
			}

			// x::text::numeric: float8::numeric keeps only 15 significant digits.
			private static MethodCallExpression ToNumeric(Expression value)
			{
				var number = Nullable.GetUnderlyingType(value.Type) is { } underlying ? Expression.Convert(value, underlying) : value;
				var text = Expression.Call(number, number.Type.GetMethod(nameof(ToString), Type.EmptyTypes)!);
				return Expression.Call(typeof(Convert).GetMethod(nameof(Convert.ToDecimal), [typeof(string)])!, text);
			}
		}
	}
}
