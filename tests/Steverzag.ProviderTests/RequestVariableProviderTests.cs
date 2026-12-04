using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// Request variables (decision 083) on each provider: literals as parameters, and aggregates over the filtered rows or
	/// all rows as subqueries, give the same rows as the same request run in memory.
	/// </summary>
	public abstract class RequestVariableProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		// | Id | Flag  | Number | Real  | Amount |   all: Sum(Number) 14, Average(Number) 4.67, Count() 3
		// | 1  | true  | 10     | 10.25 | 10.5   |   Flag: Average(Number) 2.5, Max(Number) 10, Sum(Real) 7.25
		// | 2  | false | 9      | 9.5   | 9.25   |
		// | 3  | true  | -5     | -3    | -0.75  |

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly IQueryShaper Shaper = new ServiceCollection().AddQueryShaper<NoConfiguration>()
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		public static TheoryData<string, int[]> Requests => new()
		{
			{ """{ "let": { "avg": "Average(Number)" }, "filters": [{ "field": "Flag", "condition": "Equals", "value": true }], "order": [{ "field": "Number >= :avg", "direction": "Descending" }, { "field": "Id" }] }""", [1, 3] },
			{ """{ "let": { "avg": { "selector": "Average(Number)", "over": "all" } }, "filters": [{ "field": "Number > :avg", "condition": "Equals", "value": true }], "order": [{ "field": "Id" }] }""", [1, 2] },
			{ """{ "let": { "total": "Sum(Real)" }, "filters": [{ "field": "Flag", "condition": "Equals", "value": true }], "order": [{ "field": "Real / :total", "direction": "Descending" }] }""", [1, 3] },
			{ """{ "let": { "n": { "selector": "Count()", "over": "all" } }, "filters": [{ "field": "Number < :n", "condition": "Equals", "value": true }], "order": [{ "field": "Id" }] }""", [3] },
			{ """{ "let": { "max": "Max(Number)" }, "filters": [{ "field": "Flag", "condition": "Equals", "value": true }], "order": [{ "field": "Number == :max" }, { "field": "Id" }] }""", [3, 1] },
			{ """{ "let": { "limit": "9.3m" }, "filters": [{ "field": "Amount > :limit", "condition": "Equals", "value": true }], "order": [{ "field": "Id" }] }""", [1] },
			{ """{ "let": { "total": "Sum(Number)", "grand": { "selector": "Sum(Number)", "over": "all" } }, "filters": [{ "field": "Id > 1", "condition": "Equals", "value": true }], "order": [{ "field": "Number * :grand > :total * 10" }, { "field": "Id" }] }""", [3, 2] },
		};

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task TheDatabase_AgreesWithMemory(string json, int[] expected)
		{
			var request = JsonSerializer.Deserialize<QueryRequest>(json, Web)!;
			await using var context = fixture.CreateContext();

			var database = await Shaper.Query(context.Scalars, request).Select(s => s.Id).ToListAsync();
			var memory = Shaper.Query((await context.Scalars.AsNoTracking().ToListAsync()).AsQueryable(), request).Select(s => s.Id).ToList();

			Assert.Equal(expected, database);
			Assert.Equal(expected, memory);
		}
	}

	public sealed class SqliteRequestVariableTests(SqliteFixture fixture) : RequestVariableProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerRequestVariableTests(SqlServerFixture fixture) : RequestVariableProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlRequestVariableTests(PostgreSqlFixture fixture) : RequestVariableProviderTests<PostgreSqlFixture>(fixture);
}
