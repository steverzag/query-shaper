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
			SelectorDefaults.DateDiffMonths, SelectorDefaults.DateDiffYears,
		];

		private static readonly string[] Differences =
		[
			SelectorDefaults.DateDiffDays, SelectorDefaults.DateDiffHours, SelectorDefaults.DateDiffMinutes, SelectorDefaults.DateDiffSeconds, SelectorDefaults.DateDiffWeeks,
		];

		private static readonly MethodInfo FromParts = typeof(SqlServerDbFunctionsExtensions).GetMethod(nameof(SqlServerDbFunctionsExtensions.DateTime2FromParts),
			[typeof(DbFunctions), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int)])!;

		public static SelectorPolicy AsDateTimes(SelectorPolicy policy)
			=> Differences.Aggregate(
				Functions.Aggregate(policy, (current, name) => current.RewriteBuiltIn(name, _ => true, Instance.Visit)),
				(current, name) => current.RewriteBuiltIn(name, _ => true, StartOfDifference.Instance.Visit));

		// A union gives its column the type of its branches, and a function on that column can't see it was a .Date.
		public static Expression AsDateTime(Expression value) => Instance.Visit(value);

		// SqlServerPresets adds the whole minutes to the start, so only the start needs a time. DATEDIFF takes a date as the end, and that's faster.
		private sealed class StartOfDifference : ExpressionVisitor
		{
			public static readonly StartOfDifference Instance = new();

			protected override Expression VisitBinary(BinaryExpression node)
				=> node.NodeType == ExpressionType.Subtract ? node.Update(node.Left, node.Conversion, MidnightDates.Instance.Visit(node.Right)) : base.VisitBinary(node);
		}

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
