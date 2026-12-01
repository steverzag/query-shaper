using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Ordering;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// Where nulls go in an order is the database's choice (Shapely Shop finding N5). <c>QueryShaperOptions.OrderNulls</c>
	/// (decision 073) and a coalesced order field put them in the same place everywhere.
	/// </summary>
	public abstract class NullOrderProviderTests<TFixture>(TFixture fixture, bool nullsSortHigh) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		// MaybeAt: 1 2024-02-29, 2 2026-01-01, 3 2026-11-27, 4 null
		private static IQueryShaper Shaper(NullsPosition? nulls) => new ServiceCollection()
			.AddQueryShaper<NoConfiguration>(o => o.OrderNulls = nulls)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		private async Task<int[]> Ids(string field, OrderDirection direction, NullsPosition? nulls = null)
		{
			await using var context = fixture.CreateContext();
			var request = new QueryRequest { Order = [new OrderParameters(field, direction)] };
			return [.. await Shaper(nulls).Apply(context.Moments, request).Select(m => m.Id).ToListAsync()];
		}

		[Theory]
		[InlineData(nameof(Moment.MaybeAt), OrderDirection.Descending, NullsPosition.Last, new[] { 3, 2, 1, 4 })]
		[InlineData(nameof(Moment.MaybeAt), OrderDirection.Descending, NullsPosition.First, new[] { 4, 3, 2, 1 })]
		[InlineData(nameof(Moment.MaybeAt), OrderDirection.Ascending, NullsPosition.Last, new[] { 1, 2, 3, 4 })]
		[InlineData(nameof(Moment.MaybeAt), OrderDirection.Ascending, NullsPosition.First, new[] { 4, 1, 2, 3 })]
		[InlineData(nameof(Moment.MaybeAtOffset), OrderDirection.Descending, NullsPosition.Last, new[] { 3, 2, 1, 4 })]
		[InlineData(nameof(Moment.MaybeAtOffset), OrderDirection.Ascending, NullsPosition.First, new[] { 4, 1, 2, 3 })]
		[InlineData("MaybeAt|$FN_DT_ADDDAYS(1)", OrderDirection.Descending, NullsPosition.Last, new[] { 3, 2, 1, 4 })]
		[InlineData("MaybeAt|$FN_DT_ADDDAYS(1)", OrderDirection.Ascending, NullsPosition.First, new[] { 4, 1, 2, 3 })]
		[InlineData("MaybeDay|$FN_DT_ADDMONTHS(1)", OrderDirection.Descending, NullsPosition.Last, new[] { 3, 2, 1, 4 })]
		public async Task OrderNulls_PutsNullsInTheSamePlace_OnEveryProvider(string field, OrderDirection direction, NullsPosition nulls, int[] expected)
		{
			if (field.StartsWith(nameof(Moment.MaybeAtOffset)) && fixture.Provider == Provider.Sqlite)
			{
				return; // SQLite can't order a DateTimeOffset at all (ProviderUnsortableTypes.Sqlite).
			}
			Assert.Equal(expected, await Ids(field, direction, nulls));
		}

		[Fact]
		public async Task Descending_PutsNullsWhereTheDatabaseSortsThem()
		{
			var ids = await Ids(nameof(Moment.MaybeAt), OrderDirection.Descending);
			Assert.Equal(nullsSortHigh ? [4, 3, 2, 1] : [3, 2, 1, 4], ids);
		}

		[Fact]
		public async Task Ascending_PutsNullsWhereTheDatabaseSortsThem()
		{
			var ids = await Ids(nameof(Moment.MaybeAt), OrderDirection.Ascending);
			Assert.Equal(nullsSortHigh ? [1, 2, 3, 4] : [4, 1, 2, 3], ids);
		}

		[Fact]
		public async Task ACoalescedField_PutsNullsLastInADescendingOrder_OnEveryProvider()
		{
			var ids = await Ids("MaybeAt|$FN_COALESCE($FN_DT_DATETIME(\"0001-01-01T00:00:00Z\"))", OrderDirection.Descending);
			Assert.Equal([3, 2, 1, 4], ids);
		}

		[Fact]
		public async Task ACoalescedField_PutsNullsLastInAnAscendingOrder_OnEveryProvider()
		{
			var ids = await Ids("MaybeAt|$FN_COALESCE($FN_DT_DATETIME(\"9999-12-31T00:00:00Z\"))", OrderDirection.Ascending);
			Assert.Equal([1, 2, 3, 4], ids);
		}
	}

	public sealed class SqliteNullOrderTests(SqliteFixture fixture) : NullOrderProviderTests<SqliteFixture>(fixture, nullsSortHigh: false);

	public sealed class SqlServerNullOrderTests(SqlServerFixture fixture) : NullOrderProviderTests<SqlServerFixture>(fixture, nullsSortHigh: false);

	public sealed class PostgreSqlNullOrderTests(PostgreSqlFixture fixture) : NullOrderProviderTests<PostgreSqlFixture>(fixture, nullsSortHigh: true);
}
