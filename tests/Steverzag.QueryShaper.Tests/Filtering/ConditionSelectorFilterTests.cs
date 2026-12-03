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
	/// Decision 079 on SQLite: a condition selector is a <c>bool</c> field, filtered with <c>Equals true</c>, with C#'s
	/// null semantics and its literals sent as parameters.
	/// </summary>
	public class ConditionSelectorFilterTests(SqliteDatabaseFixture database) : FilterTestBase(database)
	{
		// 1 Hammer | Quantity 100 | Price 19.99 | NullableQty 100  | DeletedAt null       | Status Active       | OptionalStatus Active       | IsFeatured true  | 2 reviews
		// 2 Shovel | Quantity 0   | Price 0     | NullableQty null | DeletedAt null       | Status Draft        | OptionalStatus null         | IsFeatured null  | 1 review
		// 3 Wrench | Quantity 50  | Price 9.99  | NullableQty 0    | DeletedAt 2024-07-01 | Status Discontinued | OptionalStatus Discontinued | IsFeatured false | no reviews
		// 4 Rake   | Quantity 200 | Price 29.99 | NullableQty 200  | DeletedAt null       | Status Active       | OptionalStatus Draft        | IsFeatured true  | 3 reviews

		private int[] Where(string condition) => FilterIds(condition, FilterCondition.Equals, ToValue(true));

		private string Sql(string condition)
		{
			using var context = Database.CreateContext();
			return context.Products.ApplyLogicsFilter([Node(condition, FilterCondition.Equals, ToValue(true))]).ToQueryString();
		}

		[Theory]
		[InlineData("Quantity > 60", new[] { 1, 4 })]
		[InlineData("Price > 10", new[] { 1, 4 })]
		[InlineData("Price * 10 > Quantity", new[] { 1, 3, 4 })]
		[InlineData("IsActive && Quantity > 60", new[] { 1, 4 })]
		[InlineData("!IsActive || Quantity == 0", new[] { 2, 3 })]
		[InlineData("Name == \"Hammer\" || Reviews|Count() > 2", new[] { 1, 4 })]
		[InlineData("Name != \"Hammer\"", new[] { 2, 3, 4 })]
		[InlineData("CreatedAt < DateTime(\"2024-06-01\")", new[] { 1, 2 })]
		public void Conditions_FilterRows(string condition, int[] expected)
			=> Assert.Equal(expected, Where(condition));

		[Theory]
		[InlineData("DeletedAt == null", new[] { 1, 2, 4 })]
		[InlineData("DeletedAt != null", new[] { 3 })]
		[InlineData("NullableQuantity == null", new[] { 2 })]
		[InlineData("NullableQuantity > 50", new[] { 1, 4 })]
		[InlineData("NullableQuantity < 50", new[] { 3 })]
		[InlineData("NullableQuantity != 0", new[] { 1, 2, 4 })]
		[InlineData("IsFeatured == true", new[] { 1, 4 })]
		[InlineData("IsFeatured != false", new[] { 1, 2, 4 })]
		public void NullableOperands_FollowCSharpSemantics(string condition, int[] expected)
			=> Assert.Equal(expected, Where(condition));

		[Theory]
		[InlineData("Status == \"Active\"", new[] { 1, 4 })]
		[InlineData("Status != \"Active\"", new[] { 2, 3 })]
		[InlineData("Status > \"Draft\"", new[] { 1, 3, 4 })]
		[InlineData("OptionalStatus != \"Active\"", new[] { 2, 3, 4 })]
		[InlineData("OptionalStatus == null", new[] { 2 })]
		public void Enums_CompareWithMemberNames(string condition, int[] expected)
			=> Assert.Equal(expected, Where(condition));

		[Theory]
		[InlineData("Quantity > 987654", "987654")]
		[InlineData("Price * 3 > 98765.4321m", "98765.4321")]
		[InlineData("Name == \"zq-needle\"", "zq-needle")]
		public void Literals_AreParameters(string condition, string literal)
		{
			var sql = Sql(condition);

			Assert.Contains("@__Value_", sql);
			Assert.DoesNotContain(literal, sql.Split('\n').Where(line => !line.StartsWith(".param set")).Aggregate(string.Empty, string.Concat));
		}

		[Fact]
		public void ANullComparison_IsIsNull()
			=> Assert.Contains("\"DeletedAt\" IS NULL", Sql("DeletedAt == null"));

		[Fact]
		public void AFilterThatRejectsTheCondition_ReportsTheField()
		{
			var exception = Assert.ThrowsAny<Exception>(() => Where("IsFeatured && IsActive"));

			Assert.Contains("IsFeatured == true", exception.Message);
		}

		[Fact]
		public void AConditionOrders_TrueFirstWhenDescending()
		{
			using var context = Database.CreateContext();
			var ids = context.Products
				.ApplyOrder((PropertySelector)"Quantity > 60", OrderDirection.Descending)
				.Select(p => p.Id)
				.ToArray();

			Assert.Equal([1, 4], ids[..2].Order());
			Assert.Equal([2, 3], ids[2..].Order());
		}

		[Fact]
		public void AConditionGroups_IntoTwoBuckets()
		{
			using var context = Database.CreateContext();
			var groups = context.Products.ApplyGrouping(["Price > 10"]).ApplySelect(["Key.GroupKey0", "Count()"]).ToList();

			Assert.Equal(2, Assert.Single(groups, g => Equals(g.Values[0].Value, true)).Values[1].Value);
			Assert.Equal(2, Assert.Single(groups, g => Equals(g.Values[0].Value, false)).Values[1].Value);
		}

		public class ProductFlags
		{
			public int Id { get; set; }
			public bool IsBig { get; set; }
			public bool HasNoDeletion { get; set; }
		}

		[Fact]
		public void AConditionFillsABoolColumn()
		{
			var mapper = new Mapper().Register(new MappingConfiguration<Product, ProductFlags>()
				.ForMember(d => d.IsBig, "Quantity > 60 && Status == \"Active\"")
				.ForMember(d => d.HasNoDeletion, "DeletedAt == null"));

			using var context = Database.CreateContext();
			var rows = context.Products.OrderBy(p => p.Id).ApplySelect<Product, ProductFlags>(mapper).ToList();

			Assert.Equal([true, false, false, true], rows.Select(r => r.IsBig));
			Assert.Equal([true, true, false, true], rows.Select(r => r.HasNoDeletion));
		}
	}
}
