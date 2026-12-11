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

		private static readonly MethodInfo Unaccent = typeof(NpgsqlFullTextSearchDbFunctionsExtensions)
			.GetMethod(nameof(NpgsqlFullTextSearchDbFunctionsExtensions.Unaccent), [typeof(DbFunctions), typeof(string)])!;

		// One date or time member deep; the members of Guid and decimal, which no provider translates, hidden.
		private static SelectorPolicy OneDateTimeMemberDeep { get; } = SelectorPolicy.All
			.Except(context => context.SourceType is { } source && DateTimeTypes.Contains(source) && DateTimeTypes.Contains(context.Type))
			.Except((type, _) => type == typeof(Guid) || type == typeof(decimal));

		/// <summary>
		/// The PostgreSQL preset. Members: one date or time member deep, members of all five date and time types. It sorts
		/// every type and runs every condition. <c>Round</c> runs in <c>numeric</c>, which rounds a half away from zero and
		/// has <c>round(numeric, int)</c>. Accents are folded with <c>unaccent()</c>, so the database needs the
		/// <c>unaccent</c> extension for a search that ignores accents.
		/// </summary>
		public static QueryPreset Default { get; } = new()
		{
			Policy = OneDateTimeMemberDeep
				.Only<DateTime>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute,
					d => d.Date, d => d.DayOfWeek, d => d.DayOfYear, d => d.TimeOfDay)
				.Only<DateTimeOffset>(d => d.Year, d => d.Month, d => d.Day, d => d.Hour, d => d.Minute,
					d => d.Date, d => d.DayOfWeek, d => d.DayOfYear, d => d.TimeOfDay, d => d.DateTime, d => d.UtcDateTime)
				.Only<DateOnly>(d => d.Year, d => d.Month, d => d.Day, d => d.DayOfWeek, d => d.DayOfYear, d => d.DayNumber)
				.Only<TimeOnly>(t => t.Hour, t => t.Minute)
				.Only<TimeSpan>(t => t.Days, t => t.Hours, t => t.Minutes, t => t.Milliseconds,
					t => t.TotalDays, t => t.TotalHours, t => t.TotalSeconds, t => t.TotalMilliseconds)
				.RewriteBuiltIn(SelectorDefaults.MathRound, _ => true, RoundInNumeric.Instance.Visit),
			FoldAccents = text => Expression.Call(Unaccent, Expression.Property(null, typeof(EF), nameof(EF.Functions)), text),
		};

		private sealed class RoundInNumeric : ExpressionVisitor
		{
			public static readonly RoundInNumeric Instance = new();

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				var visited = (MethodCallExpression)base.VisitMethodCall(node);
				if (visited.Method.DeclaringType != typeof(Math) || visited.Method.Name != nameof(Math.Round)
					|| visited.Arguments[^1].Type != typeof(MidpointRounding))
					return visited;

				var arguments = visited.Arguments.Take(visited.Arguments.Count - 1).ToList();
				var value = arguments[0];
				arguments[0] = value.Type == typeof(decimal) ? value : Expression.Convert(value, typeof(decimal));
				var round = Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), [.. arguments.Select(a => a.Type)])!, arguments);
				return value.Type == typeof(decimal) ? round : Expression.Convert(round, value.Type);
			}
		}
	}
}
