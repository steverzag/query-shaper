using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// <c>.Date</c>, or <c>Today()</c>, under a function that reads or changes the time. EF Core writes it as <c>CONVERT(date, …)</c>, and SQL Server can't cast a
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

		/// <summary>
		/// A <c>.Date</c>, or a literal, as a <c>datetime2</c>. A union gives its column the type of its branches, and a function on that column can't see it was a
		/// <c>.Date</c>. A literal is text, which SQL Server reads as a <c>date</c> next to one, without its time.
		/// </summary>
		public static Expression AsDateTime(Expression value) => value is ConstantExpression { Value: DateTime literal } ? Literal(literal, value.Type) : Instance.Visit(value);

		private static Expression Literal(DateTime literal, Type type)
		{
			int[] parts = [literal.Year, literal.Month, literal.Day, literal.Hour, literal.Minute, literal.Second, (int)(literal.Ticks % TimeSpan.TicksPerSecond), 7];
			var typed = Expression.Call(FromParts, [Expression.Property(null, typeof(EF), nameof(EF.Functions)), .. parts.Select(p => Expression.Constant(p))]);
			return type == typeof(DateTime) ? typed : Expression.Convert(typed, type);
		}

		// SqlServerPresets adds the whole minutes to the start, so only the start needs a time. DATEDIFF takes a date as the end, and that's faster.
		private sealed class StartOfDifference : ExpressionVisitor
		{
			public static readonly StartOfDifference Instance = new();

			protected override Expression VisitBinary(BinaryExpression node)
				=> node.NodeType == ExpressionType.Subtract ? node.Update(node.Left, node.Conversion, MidnightDates.Instance.Visit(node.Right)) : base.VisitBinary(node);
		}

		// A date already rewritten, inside another function.
		protected override Expression VisitUnary(UnaryExpression node)
			=> node is { NodeType: ExpressionType.Convert, Operand: UnaryExpression { NodeType: ExpressionType.Convert } boxed } && node.Type == typeof(DateTime) && boxed.Type == typeof(object)
				? node
				: base.VisitUnary(node);

		protected override Expression VisitMember(MemberExpression node)
		{
			var visited = (MemberExpression)base.VisitMember(node);
			var isToday = visited is { Member.Name: nameof(DateTime.Today), Expression: null } && visited.Member.DeclaringType == typeof(DateTime);
			if (!isToday && (visited is not { Member.Name: nameof(DateTime.Date), Expression: { } date } || (date.Type != typeof(DateTime) && date.Type != typeof(DateTimeOffset))))
				return visited;

			// EF Core writes a cast from object, CAST(CONVERT(date, …) AS datetime2), and drops one from DateTime. DATETIME2FROMPARTS costs twice as much.
			return Expression.Convert(Expression.Convert(visited, typeof(object)), typeof(DateTime));
		}
	}
}
