using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace Steverzag.ProviderTests
{
	public sealed class ScalarTableConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Scalar>([new(nameof(Scalar.Id))]);
	}

	/// <summary>
	/// A table request (decision 083.6–7), with and without <c>groupBy</c> and with <c>let</c>, runs its columns, order,
	/// count and page in the database, and gives what LINQ to objects gives over the same rows.
	/// </summary>
	public abstract class TableRequestProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		public static readonly TheoryData<string> Requests =
		[
			"""{ "columns": ["Id", "Text", "Number", "Level"] }""",
			"""{ "let": { "n": "Count()" }, "columns": ["Id", "Number * 100 / :n"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "size": 3 } }""",
			"""{ "let": { "m": { "selector": "Max(Number)", "over": "all" } }, "filters": [{ "field": "Flag", "condition": "Equals", "value": true }], "columns": ["Id", "Number == :m", "Real"], "order": [{ "column": 2 }] }""",
			"""{ "columns": ["Flag", "Big"], "order": [{ "column": 0, "direction": "Descending" }], "page": { "index": 2, "size": 2 } }""",
			"""{ "let": { "n": "Count()" }, "groupBy": ["Flag"], "columns": ["Count() * 100 / :n", "Number|Sum()"] }""",
			"""{ "let": { "avg": { "selector": "Average(Real)", "over": "all" } }, "groupBy": ["Level"], "columns": ["Real|Average()"], "having": [{ "field": "Real|Average() > :avg", "condition": "Equals", "value": true }] }""",
			"""{ "columns": ["Id", "Number|Previous()", "(Number - Number|Previous()) * 100 / Number|Previous()", "Number|Next()"], "page": { "index": 2, "size": 1 } }""",
			"""{ "groupBy": ["Level"], "columns": ["Number|Sum()", "Number|Sum()|Previous()", "Number|Sum()|Next()"] }""",
			"""{ "columns": ["2.7m"] }""",
			"""{ "columns": ["7|ToText()", "2.7m|Round(0)"], "page": { "size": 3 } }""",
			"""{ "let": { "n": "Count()" }, "columns": [":n", "1"] }""",
			"""{ "columns": ["1|Previous()", "2"], "page": { "index": 2, "size": 2 } }""",
			"""{ "columns": ["Id", "DateTime(\"2000-01-01T10:30:00\")", "DateOnly(\"2000-01-01\")", "TimeOnly(\"10:30\")"] }""",
			"""{ "columns": ["DateTimeOffset(\"2000-01-01T00:00:00+02:00\")"], "page": { "size": 3 } }""",
			"""{ "columns": ["Id", "DateOnly(\"2000-01-01\")"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "size": 3 } }""",
			"""{ "let": { "d": "DateTimeOffset(\"2000-01-01T00:00:00+02:00\")" }, "columns": ["Id", ":d"] }""",
			"""{ "groupBy": ["Flag"], "columns": ["Count()", "DateTime(\"2000-01-01T10:30:00\")", "DateTimeOffset(\"2000-01-01T00:00:00+02:00\")"] }""",
			"""{ "groupBy": ["DateTime(\"2000-01-01T10:30:00\")"], "columns": ["Count()", "Number|Sum()"] }""",
			"""{ "groupBy": ["Level", "DateOnly(\"2000-01-01\")", "TimeOnly(\"10:30\")"], "columns": ["Count()"], "order": [{ "column": 1 }, { "column": 0, "direction": "Descending" }] }""",
			"""{ "groupBy": ["DateTimeOffset(\"2000-01-01T00:00:00+02:00\")", "Flag"], "columns": ["Count()"] }""",
			"""{ "groupBy": ["\"All\""], "columns": ["Count()"] }""",
		];

		private IQueryShaper Shaper()
		{
			using var context = fixture.CreateContext();
			var unsortable = TestPresets.For(context).UnsortableTypes;
			return new ServiceCollection()
				.AddQueryShaper<ScalarTableConfiguration>(o => o.QueryPreset = new() { UnsortableTypes = unsortable })
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
		}

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task MatchesLinqToObjects(string json)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
			var shaper = Shaper();
			await using var context = fixture.CreateContext();

			var database = await shaper.TableAsync(context.Scalars, request);
			var memory = shaper.Table(fixture.Scalars.AsQueryable(), request);

			Assert.Equal(memory.Columns, database.Columns);
			Assert.Equal(memory.TotalCount, database.TotalCount);
			Assert.NotEmpty(database.Rows);
			Assert.Equal(Normalize(memory.Rows), Normalize(database.Rows));
		}

		private static object?[][] Normalize(IReadOnlyList<object?[]> rows)
			=> [.. rows.Select(row => row.Select(v => v is double d ? Math.Round(d, 6) : v is float f ? Math.Round(f, 3) : v).ToArray())];
	}

	public sealed class SqliteTableRequestTests(SqliteFixture fixture) : TableRequestProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerTableRequestTests(SqlServerFixture fixture) : TableRequestProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlTableRequestTests(PostgreSqlFixture fixture) : TableRequestProviderTests<PostgreSqlFixture>(fixture);
}
