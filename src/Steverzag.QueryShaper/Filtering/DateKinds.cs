using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	internal sealed class DateKinds(Func<Expression, DateTimeKind?>? kindOf, Func<Expression, Expression>? full) : ExpressionVisitor
	{
		public static SelectorPolicy LiteralsInUtc { get; } = SelectorPolicy.All.RewriteBuiltIn(SelectorDefaults.DateTimeLiteral, _ => true,
			built => built is ConstantExpression { Value: DateTime { Kind: DateTimeKind.Local } date } ? Expression.Constant(date.ToUniversalTime(), built.Type) : built);

		protected override Expression VisitBinary(BinaryExpression node)
		{
			var visited = base.VisitBinary(node);
			if (visited is not BinaryExpression { Method: var method, Left: var left, Right: var right } binary || !SpecifiedKind.IsDateTime(left.Type) || !SpecifiedKind.IsDateTime(right.Type))
				return visited;
			var (first, second) = binary.NodeType == ExpressionType.Coalesce ? Branches(left, right) : Pair(left, right);
			// A difference takes a date and a time as they are.
			if (binary.NodeType != ExpressionType.Subtract)
				(first, second) = (Full(first, right), Full(second, left));
			// EF Core can write it as ISNULL, which takes the type of the first value: a date there would drop the other's time.
			if (full is not null && binary.NodeType == ExpressionType.Coalesce && !HasNoTime(second) && DateOnlyFinder.In(first))
				first = full(first);
			return first == left && second == right ? visited : Expression.MakeBinary(binary.NodeType, first, second, binary.IsLiftedToNull, method, binary.Conversion);
		}

		protected override Expression VisitConditional(ConditionalExpression node)
		{
			var visited = (ConditionalExpression)base.VisitConditional(node);
			if (!SpecifiedKind.IsDateTime(visited.Type))
				return visited;
			if (kindOf is not null && Guarded(visited) is { } value)
				return value;
			var (first, second) = Branches(visited.IfTrue, visited.IfFalse);
			(first, second) = (Full(first, visited.IfFalse), Full(second, visited.IfTrue));
			return visited.Update(visited.Test, first, second);
		}

		// The app's own query, which a variable over its rows holds: a selector's lambdas aren't quoted.
		protected override Expression VisitUnary(UnaryExpression node) => node.NodeType == ExpressionType.Quote ? node : base.VisitUnary(node);

		protected override Expression VisitMember(MemberExpression node)
		{
			var visited = base.VisitMember(node);
			// The difference inside each branch: beside a literal, EF Core can't tell the type of a CASE.
			if (kindOf is not null && visited is MemberExpression { Expression: BinaryExpression { NodeType: ExpressionType.Subtract, Left: var end, Right: var start } } total
				&& SpecifiedKind.IsDateTime(end.Type) && SpecifiedKind.IsDateTime(start.Type))
			{
				if (IsLiteral(start) && SpecifiedKind.IsChoice(end))
					return SpecifiedKind.OnEach(end, d => total.Update(Expression.Subtract(d, start)), total.Type);
				if (IsLiteral(end) && SpecifiedKind.IsChoice(start))
					return SpecifiedKind.OnEach(start, d => total.Update(Expression.Subtract(end, d)), total.Type);
				if (SpecifiedKind.IsChoice(end) && SpecifiedKind.IsChoice(start) && HasLiteral(end) && HasLiteral(start))
					return SpecifiedKind.OnEach(end, e => SpecifiedKind.OnEach(start, s => total.Update(Expression.Subtract(e, s)), total.Type), total.Type);
			}
			return visited is MemberExpression { Member.Name: nameof(Nullable<DateTime>.Value), Expression: UnaryExpression { NodeType: ExpressionType.Convert } convert }
				&& convert.Type == typeof(DateTime?) && convert.Operand.Type == typeof(DateTime)
				? convert.Operand
				: visited;
		}

		// In, over a collection's dates.
		protected override Expression VisitMethodCall(MethodCallExpression node)
		{
			var visited = base.VisitMethodCall(node);
			if (kindOf is not null)
				visited = Aggregated(Compute(visited));
			if (visited is MethodCallExpression { Object: { } start, Method.Name: nameof(DateTime.AddDays) or nameof(DateTime.AddMonths) or nameof(DateTime.AddYears) } add
				&& start.Type == typeof(DateTime) && KindOf(start) == DateTimeKind.Utc)
			{
				// PostgreSQL adds them to a timestamptz in the session's time zone.
				return SpecifiedKind.OnEach(start, d => SpecifiedKind.As(DateTimeKind.Utc, add.Update(SpecifiedKind.As(DateTimeKind.Unspecified, d), add.Arguments)), typeof(DateTime));
			}
			if (visited is not MethodCallExpression { Method.Name: nameof(Enumerable.Contains), Arguments: [var dates, var date] } call || call.Method.DeclaringType != typeof(Enumerable)
				|| !SpecifiedKind.IsDateTime(date.Type))
				return visited;
			return (KindOf(dates), KindOf(date)) switch
			{
				(DateTimeKind.Utc, var kind) => call.Update(null, [dates, WithKind(date, DateTimeKind.Utc, kind)]),
				(DateTimeKind.Unspecified, var kind) => call.Update(null, [AsUtc(dates, date.Type), WithKind(date, DateTimeKind.Utc, kind)]),
				_ => visited,
			};
		}

		// Max and Min of a Coalesce of two .UtcDateTime: EF Core reads it as a DateTimeOffset, unless it's converted.
		private Expression Aggregated(Expression value)
		{
			if (value is not MethodCallExpression { Method.Name: nameof(Enumerable.Max) or nameof(Enumerable.Min) } call || call.Method.DeclaringType != typeof(Enumerable))
				return value;
			return call.Arguments switch
			{
				[var source, LambdaExpression read] => call.Update(null, [source, AsDate(read)]),
				[MethodCallExpression { Method.Name: nameof(Enumerable.Select), Arguments: [var source, LambdaExpression read] } select] => call.Update(null, [select.Update(null, [source, AsDate(read)])]),
				_ => call,
			};

			LambdaExpression AsDate(LambdaExpression read)
				=> read.Body.Type == typeof(DateTime?) && read.Body.NodeType != ExpressionType.Convert && KindOf(read.Body) == DateTimeKind.Utc
					? Expression.Lambda(read.Type, Expression.Convert(Expression.Convert(read.Body, typeof(DateTime)), typeof(DateTime?)), read.Parameters)
					: read;
		}

		// Where the collection reads them: EF Core sends .DateTime there as a timestamptz of the session's time zone.
		private static MethodCallExpression AsUtc(Expression dates, Type type)
		{
			if (dates is MethodCallExpression { Arguments: [var source, ..] } call && call.Method.DeclaringType == typeof(Enumerable))
			{
				if (call is { Method.Name: nameof(Enumerable.Select), Arguments: [_, LambdaExpression { Body: var body } read] })
					return call.Update(null, [source, Expression.Lambda(read.Type, new ClockToUtc().Visit(SpecifiedKind.As(DateTimeKind.Utc, body)), read.Parameters)]);
				if (source is MethodCallExpression)
					return call.Update(null, [AsUtc(source, type), .. call.Arguments.Skip(1)]);
			}
			var date = Expression.Parameter(type, "d");
			return Expression.Call(typeof(Enumerable), nameof(Enumerable.Select), [type, type], dates, Expression.Lambda(SpecifiedKind.As(DateTimeKind.Utc, date), date));
		}

		private sealed class ClockToUtc : ExpressionVisitor
		{
			protected override Expression VisitMethodCall(MethodCallExpression node)
				=> SpecifiedKind.Of(node) == DateTimeKind.Utc && node.Arguments[0] is MemberExpression { Member.Name: nameof(DateTimeOffset.DateTime), Expression: { } instant } && instant.Type == typeof(DateTimeOffset)
					? Expression.Property(instant, nameof(DateTimeOffset.UtcDateTime))
					: base.VisitMethodCall(node);
		}

		private static bool IsLiteral(Expression date) => date is ConstantExpression || SpecifiedKind.Sent(date) is not null;

		public static bool HasLiteral(Expression date)
		{
			var found = false;
			new Literals(d =>
			{
				found = true;
				return d;
			}).Visit(date);
			return found;
		}

		/// <summary>The date with that kind: its literals take it, and one without a time zone is read as UTC.</summary>
		public static Expression WithKind(Expression date, DateTimeKind kind, DateTimeKind? current)
			=> current is null ? new Literals(d => Expression.Constant(DateTime.SpecifyKind((DateTime)d.Value!, kind), d.Type)).Visit(date)
				: current == DateTimeKind.Unspecified && kind == DateTimeKind.Utc ? SpecifiedKind.As(kind, date)
				: date;

		// PaidAt == null ? null : PaidAt.Value.DateTime: in SQL the date is null then anyway, and EF Core can't tell the type of a CASE, so it can read it in the
		// session's time zone.
		private static Expression? Guarded(ConditionalExpression choice)
			=> choice is { Test: BinaryExpression { NodeType: ExpressionType.Equal, Left: var tested, Right: ConstantExpression { Value: null } }, IfTrue: ConstantExpression { Value: null } }
				&& IsReadFrom(choice.IfFalse, WithoutConvert(tested).ToString())
				? choice.IfFalse
				: null;

		private static Expression WithoutConvert(Expression value) => value is UnaryExpression { NodeType: ExpressionType.Convert } convert ? WithoutConvert(convert.Operand) : value;

		private static bool IsReadFrom(Expression? value, string text)
		{
			for (; value is not null; value = value switch
			{
				UnaryExpression { NodeType: ExpressionType.Convert } convert => convert.Operand,
				MemberExpression member => member.Expression,
				MethodCallExpression { Object: { } date } call when call.Method.DeclaringType == typeof(DateTime) => date,
				MethodCallExpression call when SpecifiedKind.Of(call) is not null => call.Arguments[0],
				_ => null,
			})
			{
				if (value.ToString() == text)
					return true;
			}
			return false;
		}

		// .DateTime or .Date of a DateTimeOffset: EF Core can't tell the type of a literal beside one in a CASE.
		private static bool ReadsClock(Expression date)
		{
			var finder = new ClockFinder();
			finder.Visit(date);
			return finder.Found;
		}

		/// <summary>Whether it reads <c>.DateTime</c> of a <see cref="DateTimeOffset"/>.</summary>
		public static bool ReadsDateTime(Expression date)
		{
			var finder = new ClockFinder();
			finder.Visit(date);
			return finder.FoundDateTime;
		}

		private sealed class ClockFinder : ExpressionVisitor
		{
			public bool Found { get; private set; }

			public bool FoundDateTime { get; private set; }

			protected override Expression VisitMember(MemberExpression node)
			{
				FoundDateTime |= node.Member.DeclaringType == typeof(DateTimeOffset) && node.Member.Name == nameof(DateTimeOffset.DateTime);
				Found |= node.Member.DeclaringType == typeof(DateTimeOffset) && node.Type == typeof(DateTime);
				return base.VisitMember(node);
			}
		}

		private DateTimeKind? KindOf(Expression date) => kindOf?.Invoke(date);

		// With a .DateTime in one, EF Core can cast the whole CASE to a timestamptz, in the session's time zone.
		private (Expression, Expression) Branches(Expression left, Expression right)
			=> KindOf(left) == DateTimeKind.Unspecified && KindOf(right) == DateTimeKind.Unspecified && (ReadsDateTime(left) || ReadsDateTime(right))
				? (SpecifiedKind.As(DateTimeKind.Utc, left), SpecifiedKind.As(DateTimeKind.Utc, right))
				: Pair(left, right);

		private (Expression, Expression) Pair(Expression left, Expression right) => (KindOf(left), KindOf(right)) switch
		{
			(DateTimeKind.Utc, DateTimeKind.Unspecified) => (left, SpecifiedKind.As(DateTimeKind.Utc, right)),
			(DateTimeKind.Unspecified, DateTimeKind.Utc) => (SpecifiedKind.As(DateTimeKind.Utc, left), right),
			(DateTimeKind.Unspecified, null) when ReadsClock(left) && HasLiteral(right) => (SpecifiedKind.As(DateTimeKind.Utc, left), WithKind(right, DateTimeKind.Utc, null)),
			(null, DateTimeKind.Unspecified) when ReadsClock(right) && HasLiteral(left) => (WithKind(left, DateTimeKind.Utc, null), SpecifiedKind.As(DateTimeKind.Utc, right)),
			var (first, second) => (second is { } kind ? new Literals(d => Expression.Constant(DateTime.SpecifyKind((DateTime)d.Value!, kind), d.Type)).Visit(left) : left, first is { } other ? new Literals(d => Expression.Constant(DateTime.SpecifyKind((DateTime)d.Value!, other), d.Type)).Visit(right) : right),
		};

		private static bool HasNoTime(Expression date) => date switch
		{
			ConstantExpression constant => constant.Value is null or DateTime { TimeOfDay.Ticks: 0 },
			UnaryExpression { NodeType: ExpressionType.Convert } convert => HasNoTime(convert.Operand),
			ConditionalExpression choice => HasNoTime(choice.IfTrue) && HasNoTime(choice.IfFalse),
			BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => HasNoTime(coalesce.Left) && HasNoTime(coalesce.Right),
			MethodCallExpression { Object: { } start, Method.Name: nameof(DateTime.AddMonths) or nameof(DateTime.AddYears) } => HasNoTime(start),
			MemberExpression { Member.Name: nameof(Nullable<DateTime>.Value), Expression: { } maybe } when maybe.Type == typeof(DateTime?) => HasNoTime(maybe),
			MemberExpression { Member.Name: nameof(DateTime.Date) or nameof(DateTime.Today) } => true,
			_ => false,
		};

		private Expression Full(Expression value, Expression other)
			=> full is not null && WithoutConvert(value) is not ConstantExpression { Value: DateTime { TimeOfDay.Ticks: 0 } } && DateOnlyFinder.In(other) ? new Literals(full).Visit(Compute(value)) : value;

		/// <summary>The date with a function on a literal worked out: an engine can add whole hours only, and EF Core can't always tell its type.</summary>
		public static Expression Compute(Expression date) => new Computed().Visit(date);

		private sealed class Computed : ExpressionVisitor
		{
			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				if (node.Method.DeclaringType != typeof(DateTime) || node.Type != typeof(DateTime) || node.Object is null || Visit(node.Object) is not { } start || !IsLiteral(start) || RowFinder.In(node))
					return node;
				try
				{
					var date = Expression.Lambda<Func<DateTime>>(node.Update(start, node.Arguments)).Compile(preferInterpretation: true)();
					return start is ConstantExpression ? Expression.Constant(date, typeof(DateTime)) : ParameterHolder.Parameter(date, typeof(DateTime));
				}
				// One that can't be worked out here is left as it's written.
				catch (Exception)
				{
					return node;
				}
			}

			protected override Expression VisitLambda<T>(Expression<T> node) => node;
		}

		private sealed class RowFinder : ExpressionVisitor
		{
			private bool _found;

			public static bool In(Expression value)
			{
				var finder = new RowFinder();
				finder.Visit(value);
				return finder._found;
			}

			protected override Expression VisitParameter(ParameterExpression node)
			{
				_found = true;
				return node;
			}
		}

		private sealed class DateOnlyFinder : ExpressionVisitor
		{
			private bool _found;

			public static bool In(Expression value)
			{
				var finder = new DateOnlyFinder();
				finder.Visit(value);
				return finder._found;
			}

			protected override Expression VisitMember(MemberExpression node)
			{
				_found |= node.Member.Name is nameof(DateTime.Date) or nameof(DateTime.Today) && (node.Member.DeclaringType == typeof(DateTime) || node.Member.DeclaringType == typeof(DateTimeOffset));
				return base.VisitMember(node);
			}
		}

		// Only the literals that give the value: another one in it, such as in a condition, already has the kind of what it's compared with.
		private sealed class Literals(Func<ConstantExpression, Expression> change) : ExpressionVisitor
		{
			protected override Expression VisitConstant(ConstantExpression node) => node.Value is DateTime ? change(node) : node;

			protected override Expression VisitConditional(ConditionalExpression node) => node.Update(node.Test, Visit(node.IfTrue), Visit(node.IfFalse));

			protected override Expression VisitBinary(BinaryExpression node)
				=> node.NodeType == ExpressionType.Coalesce ? node.Update(Visit(node.Left), node.Conversion, Visit(node.Right)) : node;

			// AddDays and the like, on the date they add to.
			protected override Expression VisitMethodCall(MethodCallExpression node)
				=> node.Object is { } date && node.Method.DeclaringType == typeof(DateTime) && node.Type == typeof(DateTime) ? node.Update(Visit(date), node.Arguments) : node;

			protected override Expression VisitMember(MemberExpression node)
			{
				// A variable's stays a parameter, so the query is cached once for all its values.
				if (SpecifiedKind.Sent(node) is { } sent)
				{
					return change(Expression.Constant(sent, node.Type)) switch
					{
						ConstantExpression { Value: DateTime same } when same.Kind == sent.Kind => node,
						ConstantExpression { Value: DateTime other } => ParameterHolder.Parameter(other, node.Type),
						_ => node,
					};
				}
				return node.Expression is { } date && SpecifiedKind.IsDateTime(date.Type) && SpecifiedKind.IsDateTime(node.Type) ? node.Update(Visit(date)) : node;
			}

			protected override Expression VisitLambda<T>(Expression<T> node) => node;
		}
	}
}
