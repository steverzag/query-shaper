using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	// The messages name types the way C# writes them, not by their CLR names ('Nullable`1', 'IEnumerable`1').
	public class FilterNotSupportedMessageTests(SqliteDatabaseFixture database) : FilterTestBase(database)
	{
		[Theory]
		[InlineData(typeof(DateTimeOffset?), "Filtering is not supported for type 'DateTimeOffset?'.")]
		[InlineData(typeof(TimeSpan), "Filtering is not supported for type 'TimeSpan'.")]
		[InlineData(typeof(List<int?>), "Filtering is not supported for type 'List<int?>'.")]
		public void TypeOnly_NamesTheTypeAsCSharpWritesIt(Type type, string expected)
		{
			Assert.Equal(expected, new FilterNotSupportedException(type).Message);
		}

		[Fact]
		public void WithCondition_NamesTheTypeAsCSharpWritesIt()
		{
			Assert.Equal(
				"Filter condition 'StartsWith' is not supported for type 'int?'.",
				new FilterNotSupportedException(FilterCondition.StartsWith, typeof(int?)).Message);
		}

		[Fact]
		public void NullableNumber_WithATextCondition()
		{
			var exception = Assert.Throws<FilterNotSupportedException>(
				() => FilterIds(nameof(Product.NullableQuantity), FilterCondition.StartsWith, 1));

			Assert.Equal("Filter condition 'StartsWith' is not supported for type 'int?'.", exception.Message);
		}

		[Fact]
		public void CollectionOfNumbers_WithContains()
		{
			var exception = Assert.Throws<FilterNotSupportedException>(
				() => FilterIds("Reviews.Stars", FilterCondition.Contains, 4));

			Assert.Equal("Filter condition 'Contains' is not supported for type 'IEnumerable<int>'.", exception.Message);
		}
	}
}
