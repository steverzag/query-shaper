using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Aggregating;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Aggregating
{
	/// <summary>
	/// <c>ApplyHaving</c>, the trusted-code filter on groups: the same filters <c>having</c> takes in a grouped request,
	/// with no member filter and no caps.
	/// </summary>
	public class HavingTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// 1 Hammer | Tools  | Qty 100 | rating 4 | active   | review stars 5, 4
		// 2 Shovel | Garden | Qty 0   | rating 0 | active   | review stars 3
		// 3 Wrench | Tools  | Qty 50  | rating 2 | inactive | no reviews
		// 4 Rake   | Garden | Qty 200 | rating 5 | active   | review stars 4, 4, 2

		private static ConditionNode Condition(string field, FilterCondition condition, int value)
			=> new() { Field = field, Condition = condition, Value = value };

		private object?[] Keys(string groupBy, params FilterNode[] having)
		{
			using var context = Database.CreateContext();
			return [.. context.Products
				.ApplyGrouping([groupBy])
				.ApplyHaving(having)
				.ApplySelect(["Key.GroupKey0"])
				.ToList()
				.Select(r => r.Values[0].Value)
				.OrderBy(v => v?.ToString())];
		}

		[Fact]
		public void KeepsTheGroupsThatPass()
		{
			Assert.Equal([true], Keys("IsActive", Condition("$FN_AGGR_COUNT", FilterCondition.GreaterThan, 1)));
			Assert.Equal(["Garden"], Keys("Category.Name", Condition("Quantity|$FN_AGGR_SUM", FilterCondition.GreaterThan, 150)));
		}

		[Fact]
		public void TakesAnAggregateOfAPerRowValue()
		{
			Assert.Equal(["Garden"], Keys("Category.Name", Condition("$FN_AGGR_SUM(Quantity * Rating)", FilterCondition.GreaterThan, 999)));
		}

		[Fact]
		public void TakesAnAggregateOverANestedCollection()
		{
			Assert.Equal(["Tools"], Keys("Category.Name", Condition("Reviews.Stars|$FN_AGGR_AVG", FilterCondition.GreaterThan, 4)));
		}

		[Fact]
		public void CombinesLeftToRight_WithGroups()
		{
			var having = new FilterNode[]
			{
				Condition("Quantity|$FN_AGGR_MAX", FilterCondition.LessThan, 150),
				new GroupNode
				{
					Connector = LogicalConnector.Or,
					Filters = [Condition("$FN_AGGR_COUNT", FilterCondition.Equals, 2), Condition("Rating|$FN_AGGR_MIN", FilterCondition.Equals, 0)],
				},
			};

			Assert.Equal(["Garden", "Tools"], Keys("Category.Name", having));
		}

		[Fact]
		public void AnEmptyList_LeavesTheGroupsUnchanged()
		{
			Assert.Equal(["Garden", "Tools"], Keys("Category.Name"));
		}

		[Fact]
		public void ANullList_Throws()
		{
			using var context = Database.CreateContext();

			Assert.Throws<ArgumentNullException>(() => context.Products.ApplyGrouping(["Name"]).ApplyHaving(null!));
		}

		[Theory]
		[InlineData("Quantity", "Filter condition 'GreaterThan' is not supported for type 'IEnumerable<int>'.")]
		[InlineData("Key.GroupKey0", "Filter condition 'GreaterThan' is not supported for type 'object'.")]
		public void ARowPropertyOrAKey_IsNotSupported(string field, string message)
		{
			using var context = Database.CreateContext();

			var ex = Assert.Throws<FilterNotSupportedException>(() =>
				context.Products.ApplyGrouping(["Name"]).ApplyHaving([Condition(field, FilterCondition.GreaterThan, 1)]));

			Assert.Equal(message, ex.Message);
		}

		[Fact]
		public void AFieldThatIsntOnTheGroup_IsAParseError()
		{
			using var context = Database.CreateContext();

			Assert.Throws<SelectorParseException>(() =>
				context.Products.ApplyGrouping(["Name"]).ApplyHaving([Condition("Nme|$FN_AGGR_COUNT", FilterCondition.GreaterThan, 1)]));
		}
	}
}
