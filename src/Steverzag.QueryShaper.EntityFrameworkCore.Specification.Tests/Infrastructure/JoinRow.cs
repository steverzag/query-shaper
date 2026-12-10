namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	/// <summary>
	/// The typed pair decision 091 proposes for a join, as a test-only stand-in. Built with member initializers, not a
	/// constructor, so EF can read its members after the projection (090's probe pitfall). A struct, so selectors don't
	/// guard a nested pair against null (076): EF can't translate <c>new JoinRow { … } == null</c> in a filter or an order.
	/// </summary>
	public struct JoinRow<TLeft, TRight>
	{
		public TLeft Left { get; init; }
		public TRight Right { get; init; }
	}
}
