using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	public sealed record MomentRows(List<Lead> Leads, List<Tour> Tours, List<Contract> Contracts);

	public sealed class DatabaseMomentSources : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.Store((MomentContext db) => db, StorePreset.FromServices, s => s
				.AddSource("Leads", db => db.Leads)
				.AddSource("Tours", db => db.Tours)
				.AddSource("Contracts", db => db.Contracts));
	}

	public sealed class MemoryMomentSources : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Lead>([new(nameof(Lead.Id))])
			.ConfigureDefaultOrder<Tour>([new(nameof(Tour.Id))])
			.ConfigureDefaultOrder<Contract>([new(nameof(Contract.Id))])
			.Store((MomentRows rows) => rows, StorePreset.FromServices, s => s
				.AddSource("Leads", rows => rows.Leads.AsQueryable())
				.AddSource("Tours", rows => rows.Tours.AsQueryable())
				.AddSource("Contracts", rows => rows.Contracts.AsQueryable()));
	}

	/// <summary>
	/// Unions through the request (decision 089): the same table requests over named sources in the database and in
	/// memory give the same rows, on each provider. The database side orders a per-row union by each source's primary key.
	/// </summary>
	public abstract class UnionRequestProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private const string Activity = """
			"dataSource": { "union": [
			  { "dataSource": { "source": "Leads" },     "columns": { "Kind": "\"Leads\"",     "At": "CreatedAt", "Rep": "RepId", "Money": null,     "Label": "Status" } },
			  { "dataSource": { "source": "Tours" },     "columns": { "Kind": "\"Tours\"",     "At": "Date",      "Rep": "RepId", "Money": "Fee",    "Label": null } },
			  { "dataSource": { "source": "Contracts" }, "columns": { "Kind": "\"Contracts\"", "At": "SignedAt",  "Rep": "RepId", "Money": "Amount", "Label": null } }
			] }
			""";

		public static readonly TheoryData<string> Requests =
		[
			"""
			{ "dataSource": { "union": [
			    { "dataSource": { "source": "Leads" },     "columns": { "Kind": "\"Leads\"",     "At": "CreatedAt" },
			      "filters": [{ "field": "Status", "condition": "Equals", "value": "Won" }] },
			    { "dataSource": { "source": "Tours" },     "columns": { "Kind": "\"Tours\"",     "At": "Date" } },
			    { "dataSource": { "source": "Contracts" }, "columns": { "Kind": "\"Contracts\"", "At": "SignedAt" } } ] },
			  "filters": [{ "field": "At", "condition": "GreaterThanOrEqual", "value": "2026-06-01T00:00:00Z" }],
			  "groupBy": ["Kind"], "columns": ["Count()"] }
			""",
			$$"""{ {{Activity}}, "groupBy": ["Kind", "Rep"], "columns": ["Count()", "Money|Sum()"], "order": [{ "column": 0 }, { "column": 1 }] }""",
			$$"""{ {{Activity}}, "filters": [{ "field": "At", "condition": "IsNotEmpty" }], "columns": ["Kind", "At", "Rep", "Money", "Label"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "index": 2, "size": 4 } }""",
			$$"""{ {{Activity}}, "columns": ["Kind", "Rep", "Money * 2"], "page": { "size": 20 } }""",
			$$"""{ {{Activity}}, "filters": [{ "field": "Label", "condition": "IsNotEmpty" }], "groupBy": ["Label"], "columns": ["Count()", "Rep|Max()"] }""",
			$$"""{ {{Activity}}, "filters": [{ "field": "At", "condition": "IsNotEmpty" }], "columns": ["Kind", "At", "Rep|Previous()"], "order": [{ "column": 1 }], "page": { "size": 5 } }""",
			$$"""{ {{Activity}}, "groupBy": ["Kind"], "columns": ["Sum($.Rep)", "Count($.Rep > 1)", "$root.Rep|Max()", "Where(Rep > 1)|Rep|Sum()", "$root|Where($.Rep > 1)|Count()"], "order": [{ "column": 0 }] }""",
			$$"""{ {{Activity}}, "filters": [{ "field": "At", "condition": "IsNotEmpty" }], "groupBy": ["Kind"], "columns": ["OrderBy(At)|First()|Rep", "OrderBy(At)|Last()|At", "OrderBy(At)|ElementAt(1)|Rep", "Where(Rep > 9999)|First()|Rep"], "order": [{ "column": 0 }] }""",
			$$"""{ {{Activity}}, "filters": [{ "field": "$root.Rep", "condition": "GreaterThan", "value": 1 }], "columns": ["Kind", "Rep + $root.Rep"], "page": { "size": 20 } }""",
			$$"""{ {{Activity}}, "let": { "all": "Count()" }, "groupBy": ["Kind"], "columns": ["Count() * 100 / :all"] }""",
			"""
			{ "dataSource": { "union": [
			    { "dataSource": { "source": "Tours" },     "columns": { "Kind": "\"Tours\"" } },
			    { "dataSource": { "source": "Contracts" }, "columns": { "Kind": "\"Contracts\"" } } ] },
			  "groupBy": ["Kind"], "columns": ["Count()"] }
			""",
		];

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task AUnionRequest_MatchesLinqToObjects(string json)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
			await using var context = fixture.CreateContext();
			var memoryRows = new MomentRows(await context.Leads.ToListAsync(), await context.Tours.ToListAsync(), await context.Contracts.ToListAsync());

			var database = await Shaper<DatabaseMomentSources>(context).WithContext(context).TableAsync(request);
			var memory = await Shaper<MemoryMomentSources>(context).WithContext(memoryRows).TableAsync(request);

			Assert.Equal(memory.Columns, database.Columns);
			Assert.Equal(memory.TotalCount, database.TotalCount);
			Assert.Equal(memory.TotalCount, (await Shaper<DatabaseMomentSources>(context).WithContext(context).TableAsync(request.PastTheEnd())).TotalCount);
			Assert.NotEmpty(database.Rows);
			var unordered = request.Order.Count == 0 && request.GroupBy.Count > 0;
			Assert.Equal(Normalize(memory.Rows, unordered), Normalize(database.Rows, unordered));
		}

		private const string Since = """
			"dataSource": { "union": [
			  { "dataSource": { "source": "Leads" }, "columns": { "Kind": "\"Leads\"", "Since": "DateTimeOffset(\"2026-06-01T02:00:00+02:00\")" } },
			  { "dataSource": { "source": "Tours" }, "columns": { "Kind": "\"Tours\"", "Since": "DateTimeOffset(\"2026-06-01T00:00:00Z\")" } }
			] }
			""";

		public static readonly TheoryData<string> OffsetRequests =
		[
			$$"""{ {{Since}}, "columns": ["Kind", "Since"], "page": { "size": 20 } }""",
			$$"""{ {{Since}}, "groupBy": ["Since"], "columns": ["Count()"] }""",
			$$"""{ {{Since}}, "filters": [{ "field": "Since", "condition": "Equals", "value": "2026-06-01T00:00:00Z" }], "groupBy": ["Kind"], "columns": ["Count()"] }""",
		];

		[Theory]
		[MemberData(nameof(OffsetRequests))]
		public async Task ADateTimeOffsetSlotWithAnOffset_MatchesLinqToObjects(string json) => await AUnionRequest_MatchesLinqToObjects(json);

		[Fact]
		public async Task ADateTimeOffsetSlot_IsTheSameInstant_AtUtc()
		{
			var request = JsonSerializer.Deserialize<TableRequest>($$"""{ {{Since}}, "columns": ["Since"], "page": { "size": 20 } }""", Web)!;
			await using var context = fixture.CreateContext();

			var page = await Shaper<DatabaseMomentSources>(context).WithContext(context).TableAsync(request);

			Assert.Equal(9, page.Rows.Count);
			Assert.All(page.Rows, row =>
			{
				var value = Assert.IsType<DateTimeOffset>(row[0]);
				Assert.Equal(TimeSpan.Zero, value.Offset);
				Assert.Equal(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), value);
			});
		}

		[Fact]
		public async Task ADateTimeSlotWithoutZ_IsRejectedByNpgsql()
		{
			var request = JsonSerializer.Deserialize<TableRequest>("""
				{ "dataSource": { "union": [
				    { "dataSource": { "source": "Leads" }, "columns": { "At": "CreatedAt" } },
				    { "dataSource": { "source": "Tours" }, "columns": { "At": "DateTime(\"2026-06-01T00:00:00\")" } } ] },
				  "columns": ["At"], "page": { "size": 20 } }
				""", Web)!;
			await using var context = fixture.CreateContext();
			var shaper = Shaper<DatabaseMomentSources>(context).WithContext(context);

			if (fixture.UtcOnlyTimestamps)
			{
				var exception = await Assert.ThrowsAnyAsync<Exception>(() => shaper.TableAsync(request));
				Assert.Contains("UTC", exception.Message);
				return;
			}

			Assert.Equal(9, (await shaper.TableAsync(request)).Rows.Count);
		}

		[Fact]
		public async Task TheKindColumn_IsAParameter_AndUnreadSlotsStayOutOfTheSql()
		{
			var request = JsonSerializer.Deserialize<TableRequest>($$"""{ {{Activity}}, "groupBy": ["Kind"], "columns": ["Count()"] }""", Web)!;
			await using var context = fixture.CreateContext();

			var sql = (await Shaper<DatabaseMomentSources>(context).WithContext(context).QueryTableAsync(request)).Rows.ToQueryString();
			var body = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];

			Assert.DoesNotContain("Leads'", body);
			Assert.DoesNotContain("Amount", body);
			Assert.DoesNotContain("SignedAt", body);
		}

		private IQueryShaper Shaper<TConfiguration>(MomentContext context)
			where TConfiguration : QueryShaperConfiguration, new()
		{
			var unsortable = fixture.Preset.UnsortableTypes;
			return new ServiceCollection()
				.AddSingleton(new StorePreset(new() { UnsortableTypes = unsortable }))
				.AddQueryShaper<TConfiguration>()
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
		}

		private static string[] Normalize(IReadOnlyList<object?[]> rows, bool unordered)
		{
			var lines = rows.Select(row => string.Join("|", row.Select(v => v switch
			{
				DateTime d => d.ToString("O")[..19],
				decimal m => m.ToString("0.00", CultureInfo.InvariantCulture),
				_ => Convert.ToString(v, CultureInfo.InvariantCulture),
			})));
			return unordered ? [.. lines.Order(StringComparer.Ordinal)] : [.. lines];
		}
	}
}
