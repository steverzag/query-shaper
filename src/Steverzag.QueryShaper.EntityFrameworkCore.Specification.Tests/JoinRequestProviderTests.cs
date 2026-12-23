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
	public sealed record JoinRows(List<Lead> Leads, List<Visit> Visits, List<Tour> Tours, List<Contract> Contracts, DateTime Since);

	public sealed class DatabaseJoinSources : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => RelationSources.Order(builder)
			.ConfigureDefaultOrder<Contract>([new(nameof(Contract.Id))])
			.Store((RelationScope scope) => scope, StorePreset.FromServices, s => s
				.AddSource("Leads", scope => scope.Db.Leads.Where(l => l.Status != LeadStatus.Lost), out var leads)
				.AddSource("Visits", scope => scope.Db.Visits.Where(v => !v.Bot && v.At >= scope.Since), out var visits)
				.AddSource("Tours", scope => scope.Db.Tours, out var tours)
				.AddSource("Contracts", scope => scope.Db.Contracts)
				.Relate(leads, visits, tours));
	}

	public sealed class MemoryJoinSources : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => RelationSources.Order(builder)
			.ConfigureDefaultOrder<Contract>([new(nameof(Contract.Id))])
			.Store((JoinRows r) => r, StorePreset.FromServices, s => s
				.AddSource("Leads", r => r.Leads.Where(l => l.Status != LeadStatus.Lost).AsQueryable(), out var leads)
				.AddSource("Visits", r => r.Visits.Where(v => !v.Bot && v.At >= r.Since).AsQueryable(), out var visits)
				.AddSource("Tours", r => r.Tours.AsQueryable(), out var tours)
				.AddSource("Contracts", r => r.Contracts.AsQueryable())
				.Relate(leads, visits, tours));
	}

	/// <summary>
	/// Joins in the request (decision 091), the real API: the same table requests with joins give the same rows in the
	/// database and in memory, on each provider. Sources as in <see cref="RelationRequestProviderTests{TFixture}"/>, plus
	/// every contract; leads 1, 4 and 5 have a contract, 2 and 3 none.
	/// </summary>
	public abstract class JoinRequestProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly DateTime Since = Lead.Utc(2026, 1, 1);

		public static readonly TheoryData<string> Requests =
		[
			"""{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] }, "columns": ["Id", "v.Id", "v.Page", "v.At"] }""",
			"""{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v", "kind": "left" }] }, "columns": ["Id", "v.Id", "v.Page"] }""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Contracts", "as": "c", "kind": "left" }] },
			  "columns": ["Id", "c.Amount", "c.SignedAt"], "order": [{ "column": 2, "direction": "Descending" }], "page": { "index": 1, "size": 3 } }
			""",
			"""{ "dataSource": { "source": "Visits", "join": [{ "relation": "Lead", "as": "l", "kind": "left" }] }, "columns": ["Id", "l.Status", "l.RepId"] }""",
			"""{ "dataSource": { "source": "Visits", "join": [{ "relation": "Lead", "as": "l" }] }, "columns": ["Id", "l.CreatedAt"] }""",
			"""{ "dataSource": { "source": "Contracts", "join": [{ "relation": "Lead", "as": "l" }] }, "columns": ["Id", "l.Status", "Amount"] }""",
			"""
			{ "dataSource": { "source": "Leads",
			  "join": [{ "relation": "Visits", "as": "v" }, { "relation": "Contracts", "as": "c", "kind": "left" }] },
			  "columns": ["Id", "v.Page", "c.Amount"] }
			""",
			"""
			{ "dataSource": { "source": "Visits",
			  "join": [{ "relation": "Lead", "as": "l" }, { "relation": "l.Contracts", "as": "c", "kind": "left" }, { "relation": "l.Tours", "as": "t", "kind": "left" }] },
			  "columns": ["Id", "l.Id", "c.Id", "t.Fee"], "page": { "index": 2, "size": 3 } }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v", "kind": "left" }] },
			  "filters": [{ "field": "Status", "condition": "NotEquals", "value": "Won" }],
			  "groupBy": ["RepId"], "columns": ["Count()", "Max(v.At)", "v.Id|Max()"] }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] },
			  "groupBy": ["Id"], "columns": ["Where(v.Id > 2)|Sum(v.Id)", "Where(Id > 1)|Count(v.Id > 2)", "Sum(v.Id % Id)"] }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] },
			  "groupBy": ["Id"], "columns": ["OrderByDescending(v.Id)|Take(1)|Sum(v.Id)"] }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] },
			  "columns": ["Id", "v.Id", "Visits|Count(Id > $root.v.Id)", "Visits|Any(Id == $root.Id)"] }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] },
			  "groupBy": ["Id"], "columns": ["Sum($.v.Id)", "$root|Where($.v.Id > 2)|Sum(v.Id)"] }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }, { "relation": "Contracts", "as": "c", "kind": "left" }] },
			  "groupBy": ["RepId"], "columns": ["OrderBy(v.Id)|First()|v.Page", "OrderBy(v.Id)|Last()|Id", "OrderBy(v.Id)|ElementAt(1)|v.Id + 1", "OrderBy(v.Id)|First()|c.Id",
			    "Where(v.Id > 9999)|First()|v.Id", "Where(v.Id > 9999)|First()|RepId", "OrderBy(v.Id)|First()|v.Lead.RepId", "OrderBy(v.Id)|First()|Contracts|Count()", "OrderBy(v.Id)|First()|Visits|Count()"] }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] },
			  "groupBy": ["v.Page"], "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 1 }],
			  "columns": ["Count()", "Min(Id)"] }
			""",
			"""
			{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] },
			  "filters": [{ "field": "v.At", "condition": "GreaterThan", "value": "2026-02-01T00:00:00Z" }],
			  "columns": ["Id", "v.Id", "Visits|Count()", "v.Lead.RepId"] }
			""",
			"""{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] }, "let": { "all": "Count()" }, "columns": ["v.Id", "v.Id * 100 / :all"] }""",
			"""
			{ "dataSource": { "union": [
			    { "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] }, "columns": { "K": "\"visit\"", "N": "v.Id" } },
			    { "dataSource": { "source": "Leads", "join": [{ "relation": "Contracts", "as": "c", "kind": "left" }] }, "columns": { "K": "\"contract\"", "N": "c.Id" } },
			    { "dataSource": { "source": "Tours" }, "columns": { "K": "\"tour\"", "N": "Fee" } } ] },
			  "columns": ["K", "N"] }
			""",
			"""
			{ "dataSource": { "union": [
			    { "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] }, "columns": { "Rep": "RepId", "N": "v.Id" } },
			    { "dataSource": { "source": "Tours", "join": [{ "relation": "Lead", "as": "l" }] }, "columns": { "Rep": "l.RepId", "N": "Fee" } } ] },
			  "groupBy": ["Rep"], "columns": ["Count()", "Sum(N)"] }
			""",
		];

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task AJoinRequest_MatchesLinqToObjects(string json)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
			await using var context = fixture.CreateContext();
			var memoryRows = new JoinRows(
				await context.Leads.Include(l => l.Contracts).ToListAsync(),
				await context.Visits.ToListAsync(),
				await context.Tours.ToListAsync(),
				await context.Contracts.Include(c => c.Lead).ToListAsync(),
				Since);

			var database = await Shaper<DatabaseJoinSources>(context).WithContext(new RelationScope(context, Since)).TableAsync(request);
			var memory = await Shaper<MemoryJoinSources>(context).WithContext(memoryRows).TableAsync(request);

			Assert.Equal(memory.Columns, database.Columns);
			Assert.Equal(memory.TotalCount, database.TotalCount);
			Assert.Equal(memory.TotalCount, (await Shaper<DatabaseJoinSources>(context).WithContext(new RelationScope(context, Since)).TableAsync(request.PastTheEnd())).TotalCount);
			Assert.NotEmpty(database.Rows);
			var unordered = request.Order.Count == 0 && request.GroupBy.Count > 0;
			Assert.Equal(Normalize(memory.Rows, unordered), Normalize(database.Rows, unordered));
		}

		private const string Joined = """{ "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] }""";
		private const string United = """{ "union": [{ "dataSource": { "source": "Leads" }, "columns": { "Id": "Id", "RepId": "RepId" } }, { "dataSource": { "source": "Visits" }, "columns": { "Id": "Id", "RepId": "2" } }] }""";

		/// <summary>EF Core writes the Distinct into the aggregate, which fails or adds each value once.</summary>
		[Theory]
		[InlineData("Distinct()|Count()")]
		[InlineData("Distinct()|LongCount()")]
		[InlineData("CountDistinct()")]
		[InlineData("Distinct()|Count(Id > 1)")]
		[InlineData("Where(Id > 1)|Distinct()|Count()")]
		[InlineData("Distinct()|Sum(RepId)")]
		[InlineData("Distinct()|Average(RepId)")]
		[InlineData("Distinct()|OrderBy(Id)|Select(RepId)|Sum()")]
		public async Task AnAggregateOfDistinctWholeRows_IsRefused(string column)
		{
			await using var context = fixture.CreateContext();
			foreach (var source in new[] { Joined, United })
			{
				var request = JsonSerializer.Deserialize<TableRequest>($$"""{ "dataSource": {{source}}, "groupBy": ["RepId"], "columns": ["{{column}}"] }""", Web)!;

				var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper<DatabaseJoinSources>(context).WithContext(new RelationScope(context, Since)).TableAsync(request));

				Assert.Equal("columns[0]", error.Path);
				Assert.Contains("distinct whole rows", error.Detail, StringComparison.Ordinal);
			}
		}

		[Theory]
		[InlineData(Joined)]
		[InlineData(United)]
		public Task DistinctRowsReadAnotherWay_MatchLinqToObjects(string source) => AJoinRequest_MatchesLinqToObjects($$"""
			{ "dataSource": {{source}}, "groupBy": ["RepId"], "columns": ["Distinct()|Take(2)|Count()", "OrderBy(Id)|Take(3)|Distinct()|Sum(RepId)", "Distinct()|Max(Id)",
			  "Distinct()|Any(Id > 1)", "Select(RepId)|Distinct()|Count()", "RepId|CountDistinct()"] }
			""");

		[Fact]
		public async Task AJoin_IsAJoinInTheSql_WithTheTargetsRestriction()
		{
			using var context = fixture.CreateContext();
			var request = JsonSerializer.Deserialize<TableRequest>("""{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v", "kind": "left" }] }, "columns": ["Id", "v.Page"] }""", Web)!;

			var sql = (await Shaper<DatabaseJoinSources>(context).WithContext(new RelationScope(context, Since)).QueryTableAsync(request)).Rows.ToQueryString();

			Assert.Contains("LEFT JOIN", sql);
			Assert.Contains("Bot", sql);
		}

		public static readonly TheoryData<string> CursorRequests =
		[
			"""{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] }, "columns": ["Id", "v.Page"], "order": [{ "field": "v.At", "direction": "Descending" }], "page": { "size": 2 } }""",
			"""{ "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v", "kind": "left" }] }, "groupBy": ["RepId"], "columns": ["Count()"], "order": [{ "field": "Max(v.At)" }], "page": { "size": 1 } }""",
			"""{ "dataSource": { "source": "Visits" }, "groupBy": ["Page"], "columns": ["Count()"], "page": { "size": 2 } }""",
		];

		[Theory]
		[MemberData(nameof(CursorRequests))]
		public async Task ACursor_WalksGroupsAndJoins_InTheNumberedTablesOrder(string json)
		{
			await using var context = fixture.CreateContext();
			var shaper = Shaper<DatabaseJoinSources>(context).WithContext(new RelationScope(context, Since));
			var walked = new List<object?[]>();
			string? after = null;
			do
			{
				var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
				var page = await shaper.CursorTableAsync(request with { Page = request.Page! with { After = after } });
				walked.AddRange(page.Rows);
				after = page.NextCursor;
			}
			while (after is not null);

			var numbered = await shaper.TableAsync(JsonSerializer.Deserialize<TableRequest>(json, Web)! with { Page = new PageRequest(1, 100) });
			Assert.NotEmpty(walked);
			Assert.Equal(Normalize(numbered.Rows, unordered: false), Normalize(walked, unordered: false));
		}

		private IQueryShaper Shaper<TConfiguration>(MomentContext context)
			where TConfiguration : QueryShaperConfiguration, new()
		{
			var unsortable = fixture.Preset.UnsortableTypes;
			return new ServiceCollection()
				.AddSingleton(new StorePreset(new() { UnsortableTypes = unsortable }))
				.AddQueryShaper<TConfiguration>(o => o.OrderNulls = NullsPosition.Last)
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
