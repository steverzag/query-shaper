using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal sealed class DateDifferenceInterceptor : IQueryExpressionInterceptor
	{
		public static DateDifferenceInterceptor Instance { get; } = new();

		private DateDifferenceInterceptor() { }

		public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
			=> eventData.Context?.Database.ProviderName switch
			{
				ProviderNames.SqlServer => SqlServerRewriter.Instance.Visit(queryExpression),
				ProviderNames.Sqlite => SqliteRewriter.Instance.Visit(queryExpression),
				_ => queryExpression,
			};

		private static readonly Dictionary<string, double> SecondsPerUnit = new()
		{
			[nameof(TimeSpan.TotalDays)] = 86_400,
			[nameof(TimeSpan.TotalHours)] = 3_600,
			[nameof(TimeSpan.TotalMinutes)] = 60,
			[nameof(TimeSpan.TotalSeconds)] = 1,
		};

		private static bool IsTotalOfDateSubtraction(MemberExpression node, out BinaryExpression subtraction, out string unit)
		{
			subtraction = null!;
			unit = node.Member.Name;
			if (node.Member.DeclaringType != typeof(TimeSpan) || !SecondsPerUnit.ContainsKey(unit)
				|| node.Expression is not BinaryExpression { NodeType: ExpressionType.Subtract } binary)
				return false;

			subtraction = binary;
			return binary.Left.Type == binary.Right.Type && (binary.Left.Type == typeof(DateTime) || binary.Left.Type == typeof(DateTimeOffset));
		}

		private sealed class SqlServerRewriter : ExpressionVisitor
		{
			public static readonly SqlServerRewriter Instance = new();

			private static readonly Lazy<Type> Functions = new(() =>
				Type.GetType("Microsoft.EntityFrameworkCore.SqlServerDbFunctionsExtensions, Microsoft.EntityFrameworkCore.SqlServer")
				?? throw new InvalidOperationException("UseDateDifferenceTranslation found the SQL Server provider, but not its EF.Functions extensions."));

			// A constant, as EF's parameter extraction, which has already run, would have left it.
			private static readonly Expression EfFunctions = Expression.Constant(EF.Functions, typeof(DbFunctions));

			private static Expression Call(string name, Type type, Expression start, Expression end)
			{
				var method = Functions.Value.GetMethod(name, [typeof(DbFunctions), type, type])
					?? throw new InvalidOperationException($"EF.Functions.{name}({type.Name}, {type.Name}) wasn't found in the SQL Server provider.");
				return Expression.Call(method, EfFunctions, start, end);
			}

			private static readonly Lazy<MethodInfo> AtTimeZone = new(() =>
				Functions.Value.GetMethod("AtTimeZone", [typeof(DbFunctions), typeof(DateTimeOffset), typeof(string)])
				?? throw new InvalidOperationException("EF.Functions.AtTimeZone(DateTimeOffset, string) wasn't found in the SQL Server provider."));

			protected override Expression VisitMember(MemberExpression node)
			{
				// DT_DIFFMONTHS and DT_DIFFYEARS read a DateTimeOffset's parts in UTC; SQL Server has no UtcDateTime, but AT TIME ZONE 'UTC'.
				if (node is { Member: PropertyInfo part, Expression: MemberExpression { Member: PropertyInfo { Name: nameof(DateTimeOffset.UtcDateTime) } utc, Expression: { } offset } }
					&& utc.DeclaringType == typeof(DateTimeOffset)
					&& typeof(DateTimeOffset).GetProperty(part.Name) is { } offsetPart)
				{
					var inUtc = Expression.Call(AtTimeZone.Value, EfFunctions, Visit(offset), Expression.Constant("UTC"));
					return Expression.Property(inUtc, offsetPart);
				}

				var visited = (MemberExpression)base.VisitMember(node);
				if (!IsTotalOfDateSubtraction(visited, out var subtraction, out var unit))
					return visited;

				var type = subtraction.Left.Type;
				var (end, start) = (subtraction.Left, subtraction.Right);

				// Whole minutes, then the remainder in microseconds: exact, and DATEDIFF's int doesn't overflow for about 4,000 years.
				var minutes = Call("DateDiffMinute", type, start, end);
				var shifted = Expression.Call(start, type.GetMethod("AddMinutes", [typeof(double)])!, Expression.Convert(minutes, typeof(double)));
				var microseconds = Call("DateDiffMicrosecond", type, shifted, end);
				var seconds = Expression.Add(
					Expression.Multiply(Expression.Convert(minutes, typeof(double)), Expression.Constant(60.0)),
					Expression.Divide(Expression.Convert(microseconds, typeof(double)), Expression.Constant(1_000_000.0)));

				var perUnit = SecondsPerUnit[unit];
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
					return Call("DateDiffDay", typeof(DateOnly), start, end);
				}

				return visited;
			}
		}

		private sealed class SqliteRewriter : ExpressionVisitor
		{
			public static readonly SqliteRewriter Instance = new();

			protected override Expression VisitMember(MemberExpression node)
			{
				var visited = (MemberExpression)base.VisitMember(node);
				if (!IsTotalOfDateSubtraction(visited, out var subtraction, out var unit) || subtraction.Left.Type != typeof(DateTime))
					return visited;

				// EF's SQLite provider reads DateTime.Ticks through julianday(), so this is accurate to about a millisecond.
				var difference = Expression.Subtract(Ticks(subtraction.Left), Ticks(subtraction.Right));
				return Expression.Divide(Expression.Convert(difference, typeof(double)), Expression.Constant(SecondsPerUnit[unit] * TimeSpan.TicksPerSecond));
			}

			// DT_DIFFMONTHS and DT_DIFFYEARS compare two times of day, which SQLite doesn't translate; ticks since midnight do.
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

			private static readonly PropertyInfo TicksProperty = typeof(DateTime).GetProperty(nameof(DateTime.Ticks))!;
			private static readonly PropertyInfo DateProperty = typeof(DateTime).GetProperty(nameof(DateTime.Date))!;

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
