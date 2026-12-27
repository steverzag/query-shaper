using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// <c>.Date</c> under a function that reads or changes the time. EF Core writes it as <c>CONVERT(date, …)</c>, and SQL Server can't cast a
	/// <c>date</c> to a <c>time</c>, or add an hour to one. Under those functions it's a <c>datetime2</c> at midnight instead.
	/// </summary>
	internal sealed class MidnightDates : ExpressionVisitor
	{
		private static readonly MidnightDates Instance = new();

		// ToTimeOnly is PropertySelectors 1.3.0's: by name, so the preset also works with 1.2.0.
		private static readonly string[] Functions =
		[
			"ToTimeOnly",
			SelectorDefaults.DateAddHours, SelectorDefaults.DateAddMinutes, SelectorDefaults.DateAddSeconds, SelectorDefaults.DateAddMilliseconds,
			SelectorDefaults.DateDiffDays, SelectorDefaults.DateDiffHours, SelectorDefaults.DateDiffMinutes, SelectorDefaults.DateDiffSeconds,
			SelectorDefaults.DateDiffWeeks, SelectorDefaults.DateDiffMonths, SelectorDefaults.DateDiffYears,
		];

		private static readonly MethodInfo FromParts = typeof(SqlServerDbFunctionsExtensions).GetMethod(nameof(SqlServerDbFunctionsExtensions.DateTime2FromParts),
			[typeof(DbFunctions), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int)])!;

		public static SelectorPolicy AsDateTimes(SelectorPolicy policy)
			=> Functions.Aggregate(policy, (current, name) => current.RewriteBuiltIn(name, _ => true, Instance.Visit));

		protected override Expression VisitMember(MemberExpression node)
		{
			var visited = (MemberExpression)base.VisitMember(node);
			if (visited is not { Member.Name: nameof(DateTime.Date), Expression: { } date } || (date.Type != typeof(DateTime) && date.Type != typeof(DateTimeOffset)))
				return visited;

			var zero = Expression.Constant(0);
			return Expression.Call(FromParts, Expression.Property(null, typeof(EF), nameof(EF.Functions)),
				Expression.Property(date, nameof(DateTime.Year)), Expression.Property(date, nameof(DateTime.Month)), Expression.Property(date, nameof(DateTime.Day)),
				zero, zero, zero, zero, Expression.Constant(7));
		}
	}
}
