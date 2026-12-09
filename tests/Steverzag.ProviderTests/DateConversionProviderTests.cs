using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// <c>ToDateOnly()</c> on a <see cref="DateTime"/> returns the rows its compiled form returns in memory, in filters, orders
	/// and group keys, on every provider.
	/// </summary>
	public abstract class DateConversionProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static Expression<Func<Moment, TResult>> Lambda<TResult>(string text)
		{
			var parameter = Expression.Parameter(typeof(Moment), "m");
			var body = SelectorExpressions.CreateMemberAccess(parameter, (PropertySelector<Moment>)text);
			return Expression.Lambda<Func<Moment, TResult>>(body, parameter);
		}

		private List<int> Where(string condition)
		{
			using var context = fixture.CreateContext();
			return [.. context.Moments.Where(Lambda<bool>(condition)).Select(m => m.Id).Order()];
		}

		private List<int> WhereInMemory(string condition)
			=> [.. fixture.Rows.AsQueryable().Where(Lambda<bool>(condition)).Select(m => m.Id).Order()];

		private List<int> OrderedBy<TKey>(string key)
		{
			using var context = fixture.CreateContext();
			return [.. context.Moments.OrderBy(Lambda<TKey>(key)).ThenBy(m => m.Id).Select(m => m.Id)];
		}

		private List<int> OrderedByInMemory<TKey>(string key)
			=> [.. fixture.Rows.AsQueryable().OrderBy(Lambda<TKey>(key)).ThenBy(m => m.Id).Select(m => m.Id)];

		[Theory]
		[InlineData("At|ToDateOnly() > DateOnly(\"2025-01-01\")")]
		[InlineData("At|ToDateOnly() == Day")]
		[InlineData("At|ToDateOnly()|Year == 2026")]
		[InlineData("At|AddHours(12)|ToDateOnly() != Day")]
		[InlineData("MaybeAt|ToDateOnly() == null")]
		[InlineData("MaybeAt|ToDateOnly() >= DateOnly(\"2026-01-01\")")]
		public void ToDateOnly_InAFilter_MatchesMemory(string condition)
		{
			Assert.Equal(WhereInMemory(condition), Where(condition));
		}

		[Fact]
		public void ToDateOnly_AsAnOrder_MatchesMemory()
		{
			Assert.Equal(OrderedByInMemory<DateOnly>("At|ToDateOnly()"), OrderedBy<DateOnly>("At|ToDateOnly()"));
		}

		[Fact]
		public void ToDateOnly_AsAGroupKey_MatchesMemory()
		{
			var key = Lambda<DateOnly>("At|ToDateOnly()");
			using var context = fixture.CreateContext();

			var expected = fixture.Rows.AsQueryable().GroupBy(key).Select(g => new { g.Key, Count = g.Count() }).OrderBy(g => g.Key).ToList();
			var actual = context.Moments.GroupBy(key).Select(g => new { g.Key, Count = g.Count() }).OrderBy(g => g.Key).ToList();

			Assert.Equal(expected, actual);
		}
	}

	public sealed class SqliteDateConversionTests(SqliteFixture fixture) : DateConversionProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerDateConversionTests(SqlServerFixture fixture) : DateConversionProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlDateConversionTests(PostgreSqlFixture fixture) : DateConversionProviderTests<PostgreSqlFixture>(fixture);
}
