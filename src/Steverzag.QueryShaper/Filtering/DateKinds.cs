using System.Linq.Expressions;

namespace Steverzag.QueryShaper
{
	internal sealed class DateKinds(Func<Expression, DateTimeKind?> kindOf) : ExpressionVisitor
	{
		protected override Expression VisitBinary(BinaryExpression node)
		{
			var visited = base.VisitBinary(node);
			if (visited is not BinaryExpression { Method: var method, Left: var left, Right: var right } binary || !SpecifiedKind.IsDateTime(left.Type) || !SpecifiedKind.IsDateTime(right.Type))
				return visited;
			var (first, second) = Pair(left, right);
			return first == left && second == right ? visited : Expression.MakeBinary(binary.NodeType, first, second, binary.IsLiftedToNull, method, binary.Conversion);
		}

		protected override Expression VisitConditional(ConditionalExpression node)
		{
			var visited = (ConditionalExpression)base.VisitConditional(node);
			if (!SpecifiedKind.IsDateTime(visited.Type))
				return visited;
			var (first, second) = Pair(visited.IfTrue, visited.IfFalse);
			return visited.Update(visited.Test, first, second);
		}

		// The app's own query, which a variable over its rows holds: a selector's lambdas aren't quoted.
		protected override Expression VisitUnary(UnaryExpression node) => node.NodeType == ExpressionType.Quote ? node : base.VisitUnary(node);

		private (Expression, Expression) Pair(Expression left, Expression right) => (kindOf(left), kindOf(right)) switch
		{
			(DateTimeKind.Utc, DateTimeKind.Unspecified) => (left, SpecifiedKind.As(DateTimeKind.Utc, right)),
			(DateTimeKind.Unspecified, DateTimeKind.Utc) => (SpecifiedKind.As(DateTimeKind.Utc, left), right),
			var (first, second) => (second is { } kind ? new Literals(kind).Visit(left) : left, first is { } other ? new Literals(other).Visit(right) : right),
		};

		// Only the literals that give the value: another one in it, such as in a condition, already has the kind of what it's compared with.
		private sealed class Literals(DateTimeKind kind) : ExpressionVisitor
		{
			protected override Expression VisitConstant(ConstantExpression node) => node.Value is DateTime date ? Expression.Constant(DateTime.SpecifyKind(date, kind), node.Type) : node;

			protected override Expression VisitConditional(ConditionalExpression node) => node.Update(node.Test, Visit(node.IfTrue), Visit(node.IfFalse));

			protected override Expression VisitBinary(BinaryExpression node)
				=> node.NodeType == ExpressionType.Coalesce ? node.Update(Visit(node.Left), node.Conversion, Visit(node.Right)) : node;

			// AddDays and the like, on the date they add to.
			protected override Expression VisitMethodCall(MethodCallExpression node)
				=> node.Object is { } date && node.Method.DeclaringType == typeof(DateTime) && node.Type == typeof(DateTime) ? node.Update(Visit(date), node.Arguments) : node;

			protected override Expression VisitMember(MemberExpression node)
				=> node.Expression is { } date && SpecifiedKind.IsDateTime(date.Type) && SpecifiedKind.IsDateTime(node.Type) ? node.Update(Visit(date)) : node;

			protected override Expression VisitLambda<T>(Expression<T> node) => node;
		}
	}
}
