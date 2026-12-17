using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	// A value that is always null is settled here: Sum of one gives 0, Min, Max and Average give null, and so does Substring to one.
	internal static class NullValues
	{
		public static SelectorPolicy Settled { get; } = SelectorPolicy.All
			.RewriteBuiltIn(SelectorDefaults.SumAggregateFunction, _ => true, e => Settle(e, zero: true))
			.RewriteBuiltIn(SelectorDefaults.MinAggregateFunction, _ => true, e => Settle(e, zero: false))
			.RewriteBuiltIn(SelectorDefaults.MaxAggregateFunction, _ => true, e => Settle(e, zero: false))
			.RewriteBuiltIn(SelectorDefaults.AvgAggregateFunction, _ => true, e => Settle(e, zero: false))
			.RewriteBuiltIn(SelectorDefaults.StringSubstring, _ => true, SettleSubstring);

		private static Expression SettleSubstring(Expression substring)
			=> substring is MethodCallExpression call
				&& call.Arguments.Any(a => a is UnaryExpression { NodeType: ExpressionType.Convert, Operand: var given } && ConstantValues.IsAlwaysNull(given))
					? Expression.Constant(null, typeof(string))
					: substring;

		private static Expression Settle(Expression aggregate, bool zero)
		{
			if (aggregate is not MethodCallExpression { Arguments: [MethodCallExpression { Method.Name: nameof(Enumerable.Select), Arguments: [_, var selector] }] })
				return aggregate;
			if ((selector is UnaryExpression { Operand: LambdaExpression quoted } ? quoted : selector) is not LambdaExpression lambda || !ConstantValues.IsAlwaysNull(lambda.Body))
				return aggregate;

			var value = zero && Nullable.GetUnderlyingType(aggregate.Type) is { } number
				? Convert.ChangeType(0, number, System.Globalization.CultureInfo.InvariantCulture)
				: null;
			return Expression.Constant(value, aggregate.Type);
		}
	}
}
