using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	// An aggregate of a value that is always null reads nothing: Sum gives 0, Min and Max give null.
	internal static class NullAggregates
	{
		public static SelectorPolicy Settled { get; } = SelectorPolicy.All
			.RewriteBuiltIn(SelectorDefaults.SumAggregateFunction, _ => true, e => Settle(e, zero: true))
			.RewriteBuiltIn(SelectorDefaults.MinAggregateFunction, _ => true, e => Settle(e, zero: false))
			.RewriteBuiltIn(SelectorDefaults.MaxAggregateFunction, _ => true, e => Settle(e, zero: false));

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
