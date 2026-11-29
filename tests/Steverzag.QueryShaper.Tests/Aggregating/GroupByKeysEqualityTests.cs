using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Aggregating;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Aggregating
{
	/// <summary>
	/// <see cref="GroupByKeys"/> compares by value, so <c>ApplyGrouping</c> over objects in memory makes the same groups
	/// as the database.
	/// </summary>
	public class GroupByKeysEqualityTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		[Fact]
		public void KeysWithEqualSlots_AreEqual_AndHashAlike()
		{
			var a = new GroupByKeys { GroupKey0 = "Tools", GroupKey1 = 3, GroupKey20 = true };
			var b = new GroupByKeys { GroupKey0 = "Tools", GroupKey1 = 3, GroupKey20 = true };

			Assert.True(a.Equals(b));
			Assert.True(a.Equals((object)b));
			Assert.True(a == b);
			Assert.Equal(a.GetHashCode(), b.GetHashCode());
		}

		[Theory]
		[InlineData(0)]
		[InlineData(1)]
		[InlineData(20)]
		public void ADifferenceInAnySlot_MakesThemDifferent(int slot)
		{
			var a = new GroupByKeys { GroupKey0 = "Tools", GroupKey1 = 3, GroupKey20 = true };
			var b = slot switch
			{
				0 => new GroupByKeys { GroupKey0 = "Garden", GroupKey1 = 3, GroupKey20 = true },
				1 => new GroupByKeys { GroupKey0 = "Tools", GroupKey1 = 4, GroupKey20 = true },
				_ => new GroupByKeys { GroupKey0 = "Tools", GroupKey1 = 3, GroupKey20 = null },
			};

			Assert.False(a.Equals(b));
			Assert.True(a != b);
			Assert.False(a.Equals(null));
		}

		[Fact]
		public void InMemory_GroupsLikeTheDatabase()
		{
			List<PropertySelector<Product>> keys = ["Category.Name", nameof(Product.IsActive)];
			List<string> select = ["Key.GroupKey0", "Key.GroupKey1", SelectorDefaults.CountAggregateFunction, "$FN_AGGR_SUM(Quantity * Score)"];

			using var context = Database.CreateContext();
			var rows = context.Products.Include(p => p.Category).ToList();

			var inMemory = Flatten(rows.AsQueryable().ApplyGrouping(keys).ApplySelect(select).ToList());
			var inDatabase = Flatten(context.Products.ApplyGrouping(keys).ApplySelect(select).ToList());

			Assert.Equal(3, inMemory.Count);
			Assert.Equal(inDatabase, inMemory);
		}

		private static List<string> Flatten(List<SelectResult> results)
			=> [.. results.Select(r => string.Join(" | ", r.Values.Select(v => v.Value))).Order()];
	}
}
