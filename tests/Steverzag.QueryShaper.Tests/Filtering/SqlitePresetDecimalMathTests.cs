using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	/// <summary>
	/// Decision 097: SQLite stores a decimal as text, so its preset runs the rounding functions on a decimal in double, and
	/// <c>Round</c> as the plain call SQLite rounds away from zero (101).
	/// </summary>
	public class SqlitePresetDecimalMathTests(SqliteDatabaseFixture database) : FilterTestBase(database)
	{
		// Prices: 1 → 19.99, 2 → 0, 3 → 9.99, 4 → 29.99

		[Theory]
		[InlineData("Price|Round(1)", "round(CAST(\"p\".\"Price\" AS REAL), 1)")]
		[InlineData("Price|Ceiling()", "ceiling(CAST(\"p\".\"Price\" AS REAL))")]
		[InlineData("Price|Floor()", "floor(CAST(\"p\".\"Price\" AS REAL))")]
		[InlineData("Price|Truncate()", "trunc(CAST(\"p\".\"Price\" AS REAL))")]
		public void WithThePreset_DecimalRoundingRunsThroughReal(string field, string expected)
		{
			Assert.Contains(expected, PresetSql(field, FilterCondition.Equals, 20));
		}

		[Theory]
		[InlineData("Price|Round(1)")]
		[InlineData("Price|Ceiling()")]
		[InlineData("Score|Round()")]
		public void WithoutThePreset_RoundingFailsLoudly(string field)
		{
			using var context = Database.CreateContext();

			var exception = Assert.Throws<InvalidOperationException>(() =>
				context.Products.Where([Node(field, FilterCondition.Equals, 20)]).ToQueryString());

			Assert.Contains("could not be translated", exception.Message);
		}

		[Fact]
		public void WithThePreset_ComparisonsAreNumeric()
		{
			Assert.Equal([1, 4], PresetFilterIds("Price|Round()", FilterCondition.GreaterThan, 10));
			Assert.Equal([2, 3], PresetFilterIds("Price|Round()", FilterCondition.LessThan, 11));
		}

		[Theory]
		[InlineData("Score|Round(1)", "round(\"p\".\"Score\", 1)")]
		[InlineData("Price|Greatest(1)", "WHEN ef_compare(\"p\".\"Price\", '1.0') >= 0 THEN \"p\".\"Price\"")]
		public void ThePreset_LeavesOtherMathAlone(string field, string expected)
		{
			var sql = PresetSql(field, FilterCondition.Equals, 20);

			Assert.Contains(expected, sql);
			Assert.DoesNotContain("AS TEXT", sql);
		}
	}
}
