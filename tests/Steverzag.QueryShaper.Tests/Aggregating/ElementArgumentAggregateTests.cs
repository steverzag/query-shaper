using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Aggregating;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Ordering;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Aggregating
{
	/// <summary>An aggregate of a per-row expression, on a group and over a collection navigation, on SQLite (Shapely Shop finding 11).</summary>
	public class ElementArgumentAggregateTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// 1 Hammer | Tools  | Qty 100 | Score 4.5  | review stars 5, 4
		// 2 Shovel | Garden | Qty 0   | Score 0    | review stars 3
		// 3 Wrench | Tools  | Qty 50  | Score 2.25 | no reviews
		// 4 Rake   | Garden | Qty 200 | Score 5    | review stars 4, 4, 2

		private const string Key0 = "Key.GroupKey0";
		private const string Sum = "$FN_AGGR_SUM(Quantity * Score)";
		private const string Avg = "$FN_AGGR_AVG(Quantity * Score)";
		private const string Min = "$FN_AGGR_MIN(Quantity * 2)";
		private const string Max = "$FN_AGGR_MAX(Quantity * 2)";

		private static object? Value(SelectResult result, string label)
			=> Assert.Single(result.Values, v => v.Selector == label).Value;

		[Fact]
		public void OnAGroup_EachAggregateRunsOverThePerRowValue()
		{
			using var context = Database.CreateContext();
			var results = context.Products.ApplyGrouping(["Category.Name"]).ApplySelect([Key0, Sum, Avg, Min, Max]).ToList();

			var tools = Assert.Single(results, r => Equals(Value(r, Key0), "Tools"));
			Assert.Equal(562.5, Value(tools, Sum));
			Assert.Equal(281.25, Value(tools, Avg));
			Assert.Equal(100, Value(tools, Min));
			Assert.Equal(200, Value(tools, Max));

			var garden = Assert.Single(results, r => Equals(Value(r, Key0), "Garden"));
			Assert.Equal(1000.0, Value(garden, Sum));
			Assert.Equal(500.0, Value(garden, Avg));
			Assert.Equal(0, Value(garden, Min));
			Assert.Equal(400, Value(garden, Max));
		}

		[Fact]
		public void OnAGroup_TheResultCanBePipedFurther()
		{
			const string rounded = "$FN_AGGR_SUM(Quantity * Score)|$FN_MATH_ROUND";
			using var context = Database.CreateContext();
			var results = context.Products.ApplyGrouping(["Category.Name"]).ApplySelect([Key0, rounded]).ToList();

			Assert.Equal(563.0, Value(Assert.Single(results, r => Equals(Value(r, Key0), "Tools")), rounded));
		}

		[Fact]
		public void OverANavigation_FiltersOnThePerRowValue()
		{
			using var context = Database.CreateContext();
			var names = context.Products
				.ApplyLogicsFilter([new ConditionNode { Field = "Reviews|$FN_AGGR_SUM(Stars * 10)", Condition = FilterCondition.GreaterThanOrEqual, Value = 90 }])
				.Select(p => p.Name).OrderBy(n => n).ToList();

			Assert.Equal(["Hammer", "Rake"], names);
		}

		[Fact]
		public void OverANavigation_OrdersByThePerRowValue_NoRowsBeingNull()
		{
			using var context = Database.CreateContext();
			var names = context.Products
				.ApplyOrder((PropertySelector)"Reviews|$FN_AGGR_MAX(Stars * 10)", OrderDirection.Descending)
				.Select(p => p.Name).ToList();

			Assert.Equal(["Hammer", "Rake", "Shovel", "Wrench"], names);
		}
	}
}
