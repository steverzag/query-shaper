using System.Linq.Expressions;

namespace Steverzag.QueryShaper
{
	// Whole numbers that overflow are an error, as in a database; C# wraps them around.
	internal sealed class CheckedArithmetic : ExpressionVisitor
	{
		public static readonly CheckedArithmetic Instance = new();

		public static Expression Of(BinaryExpression node) => !IsWhole(node.Type) ? node : node.NodeType switch
		{
			ExpressionType.Add => Expression.AddChecked(node.Left, node.Right),
			ExpressionType.Subtract => Expression.SubtractChecked(node.Left, node.Right),
			ExpressionType.Multiply => Expression.MultiplyChecked(node.Left, node.Right),
			_ => node,
		};

		public static Expression Of(UnaryExpression node)
			=> node.NodeType == ExpressionType.Negate && IsWhole(node.Type) ? Expression.NegateChecked(node.Operand) : node;

		protected override Expression VisitExtension(Expression node) => node;

		protected override Expression VisitBinary(BinaryExpression node) => base.VisitBinary(node) is BinaryExpression visited ? Of(visited) : node;

		protected override Expression VisitUnary(UnaryExpression node) => base.VisitUnary(node) is UnaryExpression visited ? Of(visited) : node;

		private static bool IsWhole(Type type) => Type.GetTypeCode(Nullable.GetUnderlyingType(type) ?? type)
			is TypeCode.Int32 or TypeCode.Int64 or TypeCode.UInt32 or TypeCode.UInt64 && !(Nullable.GetUnderlyingType(type) ?? type).IsEnum;
	}
}
