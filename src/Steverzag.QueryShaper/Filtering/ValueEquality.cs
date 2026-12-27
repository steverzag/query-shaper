using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A type the database can't compare for equality (<see cref="UnsupportedCondition"/>) can't be compared with <c>==</c> or <c>!=</c> in a
	/// selector either. A comparison with <c>null</c> can: hiding the operators in the preset's policy would refuse it too.
	/// </summary>
	internal static class ValueEquality
	{
		/// <exception cref="SelectorParseException">The selector compares two values the database can't.</exception>
		public static Expression Check(Expression built, string text, IReadOnlySet<UnsupportedCondition> unsupported)
		{
			// Only what the request writes: an app's own function or member can hold an equality too.
			if (unsupported.Count > 0 && (text.Contains("==", StringComparison.Ordinal) || text.Contains("!=", StringComparison.Ordinal)))
				new Finder(unsupported).Visit(built);
			return built;
		}

		private sealed class Finder(IReadOnlySet<UnsupportedCondition> unsupported) : ExpressionVisitor
		{
			protected override Expression VisitBinary(BinaryExpression node)
			{
				if (node.NodeType is ExpressionType.Equal or ExpressionType.NotEqual && !IsNull(node.Left) && !IsNull(node.Right))
				{
					var type = Nullable.GetUnderlyingType(node.Left.Type) ?? node.Left.Type;
					var (condition, symbol) = node.NodeType == ExpressionType.Equal ? (FilterCondition.Equals, "==") : (FilterCondition.NotEquals, "!=");
					if (unsupported.Contains(new(type, condition)))
					{
						throw new SelectorParseException($"'{symbol}' can't compare {TypeDisplay.Name(type)} values in this database, only with null.", symbol)
						{
							Code = SelectorErrorCode.FunctionNotAvailable,
						};
					}
				}
				return base.VisitBinary(node);
			}

			// The app's own query, which a variable over its rows holds: a selector's lambdas aren't quoted.
			protected override Expression VisitUnary(UnaryExpression node) => node.NodeType == ExpressionType.Quote ? node : base.VisitUnary(node);

			private static bool IsNull(Expression value) => value switch
			{
				ConstantExpression constant => constant.Value is null,
				UnaryExpression { NodeType: ExpressionType.Convert } convert => IsNull(convert.Operand),
				_ => false,
			};
		}
	}
}
