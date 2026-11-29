using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	// A reference navigation (an entity, not a collection) supports IsEmpty / IsNotEmpty only: "is there one?".
	public class ReferenceFilterConditionTests(SqliteDatabaseFixture database) : FilterTestBase(database)
	{
		private const string Parent = "Category.Parent";

		[Fact]
		public void IsEmpty_MatchesAMissingNavigation()
		{
			// Tools has no parent: products 1 and 3.
			Assert.Equal([1, 3], FilterIds(Parent, FilterCondition.IsEmpty));
		}

		[Fact]
		public void IsNotEmpty_MatchesAPresentNavigation()
		{
			Assert.Equal([2, 4], FilterIds(Parent, FilterCondition.IsNotEmpty));
		}

		[Fact]
		public void IsEmpty_TranslatesToAnIsNullCheck()
		{
			using var context = Database.CreateContext();
			var sql = context.Products.ApplyLogicsFilter([new ConditionNode { Field = Parent, Condition = FilterCondition.IsEmpty }]).ToQueryString();

			Assert.Contains("IS NULL", sql);
		}

		[Fact]
		public void IsEmpty_OnARequiredNavigation_MatchesNothing()
		{
			Assert.Empty(FilterIds(nameof(Product.Category), FilterCondition.IsEmpty));
			Assert.Equal([1, 2, 3, 4], FilterIds(nameof(Product.Category), FilterCondition.IsNotEmpty));
		}

		[Theory]
		[InlineData(FilterCondition.Equals)]
		[InlineData(FilterCondition.GreaterThan)]
		[InlineData(FilterCondition.Contains)]
		public void OtherConditions_AreNotSupported(FilterCondition condition)
		{
			var exception = Assert.Throws<FilterNotSupportedException>(() => FilterIds(Parent, condition, 1));
			Assert.Equal($"Filter condition '{condition}' is not supported for type 'Category'.", exception.Message);
		}
	}
}
