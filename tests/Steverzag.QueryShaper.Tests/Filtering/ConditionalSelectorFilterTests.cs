using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Aggregating;
using Steverzag.QueryShaper.Configuration.Mapping;
using Steverzag.QueryShaper.Ordering;
using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	/// <summary>
	/// <c>If()</c> and <c>Switch()</c> on SQLite through QueryShaper: report buckets, a custom sort order, conditional
	/// aggregates and mapped columns.
	/// </summary>
	public class ConditionalSelectorFilterTests(SqliteDatabaseFixture database) : FilterTestBase(database)
	{
		// 1 Hammer | Price 19.99 | Status Active       | reviews 5, 4
		// 2 Shovel | Price 0     | Status Draft        | review 3
		// 3 Wrench | Price 9.99  | Status Discontinued | no reviews
		// 4 Rake   | Price 29.99 | Status Active       | reviews 4, 4, 2

		private const string Tier = "If(Price < 10, \"Cheap\", Price < 20, \"Mid\", \"Premium\")";

		[Theory]
		[InlineData(Tier + " == \"Cheap\"", new[] { 2, 3 })]
		[InlineData("Status|Switch(\"Draft\", 1, \"Active\", 2, 3) >= 2", new[] { 1, 3, 4 })]
		[InlineData("Reviews|Sum(If(Stars >= 4, 1, 0)) == 2", new[] { 1, 4 })]
		public void AConditionalValue_Filters(string condition, int[] expected)
			=> Assert.Equal(expected, FilterIds(condition, FilterCondition.Equals, ToValue(true)));

		[Fact]
		public void ASwitch_GivesACustomSortOrder()
		{
			using var context = Database.CreateContext();
			var ids = context.Products
				.ApplyOrder((PropertySelector)"Status|Switch(\"Draft\", 1, \"Active\", 2, 3)", OrderDirection.Ascending)
				.Select(p => p.Id)
				.ToArray();

			Assert.Equal(2, ids[0]);
			Assert.Equal([1, 4], ids[1..3].Order());
			Assert.Equal(3, ids[3]);
		}

		[Fact]
		public void AnIf_GroupsIntoBuckets()
		{
			using var context = Database.CreateContext();
			var groups = context.Products.ApplyGrouping([Tier]).ApplySelect(["Key.GroupKey0", "Count()"]).ToList();

			Assert.Equal(2, Assert.Single(groups, g => Equals(g.Values[0].Value, "Cheap")).Values[1].Value);
			Assert.Equal(1, Assert.Single(groups, g => Equals(g.Values[0].Value, "Mid")).Values[1].Value);
			Assert.Equal(1, Assert.Single(groups, g => Equals(g.Values[0].Value, "Premium")).Values[1].Value);
		}

		[Fact]
		public void TheSql_IsACase()
		{
			using var context = Database.CreateContext();
			var sql = context.Products.ApplyOrder((PropertySelector)Tier, OrderDirection.Ascending).ToQueryString();

			Assert.Contains("CASE", sql);
		}

		public class ProductTier
		{
			public int Id { get; set; }
			public string Tier { get; set; } = "";
			public int GoodReviews { get; set; }
			public int? Rank { get; set; }
		}

		public class ProductRank
		{
			public int Id { get; set; }
			public int Rank { get; set; }
		}

		[Fact]
		public void ConditionalValuesFillColumns()
		{
			var mapper = new Mapper().Register(new MappingConfiguration<Product, ProductTier>()
				.ForMember(d => d.Tier, Tier)
				.ForMember(d => d.GoodReviews, "Reviews|Sum(If(Stars >= 4, 1, 0))")
				.ForMember(d => d.Rank, "Status|Switch(\"Active\", 1)"));

			using var context = Database.CreateContext();
			var rows = context.Products.OrderBy(p => p.Id).ApplySelect<Product, ProductTier>(mapper).ToList();

			Assert.Equal(["Mid", "Cheap", "Cheap", "Premium"], rows.Select(r => r.Tier));
			Assert.Equal([2, 0, 0, 2], rows.Select(r => r.GoodReviews));
			Assert.Equal([1, null, null, 1], rows.Select(r => r.Rank));
		}

		[Fact]
		public void AValueWithoutAnElse_IsRejectedIntoANonNullableColumn()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => new Mapper().Register(
				new MappingConfiguration<Product, ProductRank>().ForMember(d => d.Rank, "Status|Switch(\"Active\", 1)")));

			Assert.Contains("Rank", exception.Message);
		}
	}
}
