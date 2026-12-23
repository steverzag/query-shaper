using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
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
			"""{ "groupBy": ["1 > 0"], "columns": ["Count()"] }""",
			"""{ "groupBy": ["1 > 0"] }""",
			"""{ "let": { "x": "5" }, "groupBy": [":x"], "columns": ["Count()", "Number|Sum()"] }""",
			"""{ "let": { "n": "Count()" }, "groupBy": [":n"], "columns": ["Count()"] }""",
			"""{ "let": { "d": "DateOnly(\"2000-01-01\")" }, "groupBy": [":d"], "columns": ["Count()"], "order": [{ "column": 0 }] }""",
			"""{ "groupBy": ["DateOnly(\"2000-01-01\")|AddDays(1)"], "columns": ["Count()"] }""",
			"""{ "groupBy": ["DateTime(\"2000-01-01\")|Year"], "columns": ["Count()"] }""",
			"""{ "let": { "x": "5" }, "groupBy": ["1 > 0", ":x", "2.5|Round(0)"], "columns": ["Count()"], "order": [{ "column": 1 }, { "column": 2 }] }""",
			"""{ "groupBy": ["1 > 0", "Flag"], "columns": ["Count()"], "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 0 }] }""",
			"""{ "let": { "x": "5" }, "groupBy": [":x + 1"], "columns": ["Count()"], "order": [{ "field": "Count()" }] }""",
			"""{ "groupBy": ["If(1 > 0, \"a\", \"b\")"], "columns": ["Count()"] }""",
			"""{ "columns": ["Id / 0"] }""",
			"""{ "let": { "z": "0" }, "columns": ["Id / :z", "1"] }""",
			"""{ "columns": ["(Id / 0)|Coalesce(0)", "-(Id / 0)"], "page": { "index": 2, "size": 2 } }""",
			"""{ "columns": ["If(1 > 0, 1, Id)", "Flag || 1 > 0", "Flag && 1 < 0"] }""",
			"""{ "columns": ["Id", "Id / 0"], "order": [{ "column": 1 }, { "column": 0, "direction": "Descending" }] }""",
			"""{ "columns": ["Id"], "order": [{ "field": "Id / 0 > Number" }, { "field": "Id / 0" }] }""",
			"""{ "groupBy": ["Id / 0"], "columns": ["Count()"] }""",
			"""{ "let": { "z": "0" }, "groupBy": ["Flag", "Id / :z"], "columns": ["Count()"], "order": [{ "column": 1 }, { "column": 0 }] }""",
			"""{ "groupBy": ["Id / 0 == 1"], "columns": ["Count()"] }""",
			"""{ "groupBy": ["If(1 > 0, 1, Id)"], "columns": ["Count() / 0", "Count()"], "order": [{ "column": 1 }, { "field": "Count() / 0" }] }""",
			"""{ "groupBy": ["Flag"], "columns": ["Sum(Id / 0)", "Min(Id / 0)", "Max(1 / 0)", "Sum(Real / 0)", "Sum(Id / 0) + Count()", "Average(Id / 0)"] }""",
			"""{ "let": { "z": "0" }, "groupBy": ["Flag"], "columns": ["Sum(Id / :z)", "Max(If(1 > 0, Id / 0, Id))"] }""",
			"""{ "groupBy": ["Flag"], "columns": ["Count()"], "order": [{ "field": "Sum(Id / 0)" }, { "field": "Max(Id / 0)" }, { "column": 0, "direction": "Descending" }] }""",
			"""{ "groupBy": ["Flag"], "columns": ["Count()"], "having": [{ "field": "Sum(Id / 0)", "condition": "Equals", "value": 0 }, { "field": "Min(Id / 0)", "condition": "IsEmpty" }] }""",
			"""{ "let": { "s": "Sum(Id / 0)", "m": { "selector": "Max(Id / 0)", "over": "all" } }, "columns": ["Id", ":s", ":m"] }""",
			"""{ "let": { "s": "Sum(Id / 0)", "m": { "selector": "Max(Id / 0)", "over": "all" } }, "columns": [":s", ":m"], "order": [{ "field": ":s" }] }""",
			"""{ "groupBy": ["Flag"], "columns": ["Average(Amount / 0)", "Average(Real / 0)", "Average(Single / 0)"] }""",
			"""{ "let": { "a": "Average(Amount / 0)" }, "groupBy": ["Flag"], "columns": ["Count()", ":a"], "order": [{ "field": "Average(Amount / 0)" }, { "column": 0 }], "having": [{ "field": "Average(Real / 0)", "condition": "IsEmpty" }] }""",
		];

		private IQueryShaper Shaper()
		{
			var unsortable = fixture.Preset.UnsortableTypes;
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
			Assert.Equal(memory.TotalCount, (await shaper.TableAsync(context.Scalars, request.PastTheEnd())).TotalCount);
			Assert.NotEmpty(database.Rows);
			Assert.Equal(Normalize(memory.Rows), Normalize(database.Rows));
		}

		/// <summary>Decision 163: with no count, every page has the same rows and knows whether another follows, in one query.</summary>
		[Theory]
		[InlineData("""{ "columns": ["Id", "Number"], "order": [{ "column": 1, "direction": "Descending" }] }""")]
		[InlineData("""{ "columns": ["Id", "Number|Previous()", "Number|Next()"] }""")]
		[InlineData("""{ "groupBy": ["Id"], "columns": ["Number|Sum()"], "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 0 }] }""")]
		public async Task WithNoCount_ThePagesAreTheSame(string json)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
			var shaper = Shaper();
			await using var context = fixture.CreateContext();
			var total = fixture.Scalars.Count;

			for (var index = 1; index <= total + 1; index++)
			{
				var counted = await shaper.TableAsync(context.Scalars, request with { Page = new PageRequest(index, 1) });
				var page = await shaper.TableAsync(context.Scalars, request with { Page = new PageRequest(index, 1) { CountMode = CountMode.None } });

				Assert.True(counted.HasExactCount);
				Assert.Equal(total, counted.TotalCount);
				Assert.Equal(Normalize(counted.Rows), Normalize(page.Rows));
				Assert.Equal(counted.HasNextPage, page.HasNextPage);
				Assert.InRange(page.TotalCount, 0, total);
				Assert.True(!page.HasExactCount || page.TotalCount == total);
			}
		}

		/// <summary>Finding N27: a key that reads no row is computed in .NET, so its page by cursor has the one group too.</summary>
		[Theory]
		[InlineData("1 > 0", true)]
		[InlineData(":x", 5)]
		[InlineData("1", 1)]
		public async Task AConstantKey_PagesByCursor(string key, object value)
		{
			var request = JsonSerializer.Deserialize<TableRequest>($$"""{ "let": { "x": "5" }, "groupBy": ["{{key}}"], "columns": ["Count()"], "page": { "size": 2 } }""", Web)!;
			await using var context = fixture.CreateContext();

			var page = await Shaper().CursorTableAsync(context.Scalars, request);

			Assert.Equal([value, fixture.Scalars.Count], Assert.Single(page.Rows));
		}

		/// <summary>Finding N30: the clock isn't a constant. A key that reads it is read where a column is, in the database.</summary>
		[Theory]
		[InlineData("Now()")]
		[InlineData("UtcNow()")]
		[InlineData("Today()")]
		[InlineData("Now()|Year")]
		[InlineData("Today()|AddDays(1)")]
		public async Task AKeyThatReadsTheClock_IsReadInTheDatabase(string key)
		{
			var request = JsonSerializer.Deserialize<TableRequest>($$"""{ "groupBy": ["{{key}}"], "columns": ["Count()"] }""", Web)!;
			await using var context = fixture.CreateContext();

			var sql = Shaper().QueryTable(context.Scalars, request).Rows.ToQueryString();
			var table = await Shaper().TableAsync(context.Scalars, request);

			Assert.Matches("(?i)now|getdate|getutcdate|sysdatetime|current_timestamp", sql);
			Assert.Equal(fixture.Scalars.Count, Assert.Single(table.Rows)[1]);
		}

		[Fact]
		public async Task AConstantKeyThatCantBeComputed_IsARequestError_AtTheKey()
		{
			var request = JsonSerializer.Deserialize<TableRequest>("""{ "groupBy": ["Flag", "3000000000|ToInt()"], "columns": ["Count()"] }""", Web)!;
			await using var context = fixture.CreateContext();

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Scalars, request));

			Assert.Equal("groupBy[1]", ex.Path);
		}

		private static object?[][] Normalize(IReadOnlyList<object?[]> rows)
			=> [.. rows.Select(row => row.Select(v => v is double d ? Math.Round(d, 6) : v is float f ? Math.Round(f, 3) : v).ToArray())];

		/// <summary>Finding R36: an always-null aggregate of a row's collection is a key by cursor too.</summary>
		[Fact]
		public async Task AnAlwaysNullKey_IsReadByCursor()
		{
			await using var context = fixture.CreateContext();
			var request = new TableRequest { GroupBy = ["Contracts|Max(Amount / 0)", "Id"], Columns = ["Count()"], Page = new PageRequest(Size: 2) };

			var first = await Shaper().CursorTableAsync(context.Leads, request);
			var second = await Shaper().CursorTableAsync(context.Leads, request with { Page = new PageRequest(Size: 2) { After = first.NextCursor } });

			Assert.Equal([[null, 1, 1], [null, 2, 1]], first.Rows);
			Assert.Equal([[null, 3, 1], [null, 4, 1]], second.Rows);
		}
	}
}
