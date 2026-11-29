using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Pagination;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// A grouped request (Shapely Shop finding 13, decision 064) runs its order, filters on the groups, count and page in
	/// the database, and gives what LINQ to objects gives over the same rows.
	/// </summary>
	public abstract class GroupedRequestProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		public static readonly TheoryData<string> Requests =
		[
			"""{ "groupBy": ["Flag"], "aggregates": ["$FN_AGGR_COUNT", "Number|$FN_AGGR_SUM", "Real|$FN_AGGR_AVG"] }""",
			"""{ "groupBy": ["Level"], "aggregates": ["Number|$FN_AGGR_SUM"], "order": [{ "column": 1, "direction": "Descending" }] }""",
			"""{ "groupBy": ["Flag", "Level"], "aggregates": ["Big|$FN_AGGR_MAX"], "order": [{ "column": 2 }], "page": { "index": 2, "size": 1 } }""",
			"""{ "groupBy": ["Text"], "aggregates": ["$FN_AGGR_SUM(Number * Real)"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "size": 2 } }""",
			"""{ "groupBy": ["Flag"], "aggregates": ["$FN_AGGR_COUNT"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "size": 1 } }""",
			"""{ "groupBy": ["Level"], "aggregates": ["Number|$FN_AGGR_MIN"], "having": [{ "field": "Number|$FN_AGGR_SUM", "condition": "GreaterThan", "value": 0 }] }""",
			"""{ "filters": [{ "field": "Number", "condition": "GreaterThan", "value": 0 }], "groupBy": ["Flag"], "aggregates": ["$FN_AGGR_COUNT"], "having": [{ "field": "$FN_AGGR_COUNT", "condition": "GreaterThanOrEqual", "value": 1 }] }""",
			"""{ "groupBy": ["Letter", "Code"], "aggregates": ["Single|$FN_AGGR_SUM"], "order": [{ "column": 0, "direction": "Descending" }] }""",
		];

		private IQueryShaper Shaper()
		{
			using var context = fixture.CreateContext();
			var unsortable = ProviderUnsortableTypes.For(context);
			return new ServiceCollection()
				.AddQueryShaper<NoConfiguration>(o => o.UnsortableTypes.UnionWith(unsortable))
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
		}

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task MatchesLinqToObjects(string json)
		{
			var request = JsonSerializer.Deserialize<GroupRequest>(json, Web)!;
			var shaper = Shaper();
			await using var context = fixture.CreateContext();

			var database = await shaper.ApplyGroupedPagedAsync(context.Scalars, request);
			var memory = shaper.ApplyGroupedPaged(fixture.Scalars.AsQueryable(), request);

			Assert.Equal(memory.Columns, database.Columns);
			Assert.Equal(memory.TotalCount, database.TotalCount);
			Assert.Equal(Normalize(memory.Rows), Normalize(database.Rows));
		}

		private static object?[][] Normalize(IReadOnlyList<object?[]> rows)
			=> [.. rows.Select(row => row.Select(v => v is double d ? Math.Round(d, 6) : v is float f ? Math.Round(f, 3) : v).ToArray())];
	}

	public sealed class SqliteGroupedRequestTests(SqliteFixture fixture) : GroupedRequestProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerGroupedRequestTests(SqlServerFixture fixture) : GroupedRequestProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlGroupedRequestTests(PostgreSqlFixture fixture) : GroupedRequestProviderTests<PostgreSqlFixture>(fixture);
}
