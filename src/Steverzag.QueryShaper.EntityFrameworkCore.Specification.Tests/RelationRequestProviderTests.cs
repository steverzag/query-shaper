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
	public sealed record RelationScope(MomentContext Db, DateTime Since);

	public sealed record RelationRows(List<Lead> Leads, List<Visit> Visits, List<Tour> Tours, DateTime Since);

	public sealed class DatabaseRelationSources : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => RelationSources.Order(builder)
			.Store((RelationScope scope) => scope, StorePreset.FromServices, s => s
				.AddSource("Leads", scope => scope.Db.Leads.Where(l => l.Status != LeadStatus.Lost), out var leads)
				.AddSource("Visits", scope => scope.Db.Visits.Where(v => !v.Bot && v.At >= scope.Since), out var visits)
				.AddSource("Tours", scope => scope.Db.Tours, out var tours)
				.Relate(leads, visits, tours));
	}

	public sealed class MemoryRelationSources : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => RelationSources.Order(builder)
			.Store((RelationRows r) => r, StorePreset.FromServices, s => s
				.AddSource("Leads", r => r.Leads.Where(l => l.Status != LeadStatus.Lost).AsQueryable(), out var leads)
				.AddSource("Visits", r => r.Visits.Where(v => !v.Bot && v.At >= r.Since).AsQueryable(), out var visits)
				.AddSource("Tours", r => r.Tours.AsQueryable(), out var tours)
				.Relate(leads, visits, tours));
	}

	internal static class RelationSources
	{
		public static QueryShaperConfigurationBuilder Order(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Lead>([new(nameof(Lead.Id))])
			.ConfigureDefaultOrder<Visit>([new(nameof(Visit.Id))])
			.ConfigureDefaultOrder<Tour>([new(nameof(Tour.Id))]);

		public static StoreBuilder<TDb> Relate<TDb>(this StoreBuilder<TDb> store, SourceHandle<TDb, Lead> leads, SourceHandle<TDb, Visit> visits, SourceHandle<TDb, Tour> tours)
			where TDb : class => store
			.AddRelationMany("Visits", visits, (Lead l) => l.Id, v => v.LeadId)
			.AddRelationMany("Tours", tours, (Lead l) => l.Id, t => t.LeadId)
			.AddRelationOne("Lead", leads, (Visit v) => v.LeadId, l => l.Id)
			.AddRelationOne("Lead", leads, (Tour t) => t.LeadId, l => l.Id);
	}

	/// <summary>
	/// Relations through the request (decision 090), the real API: the same table requests over related sources in the
	/// database and in memory give the same rows, on each provider. Sources: Leads without Lost (1, 2, 4, 5), Visits
	/// without bots and since a date, Tours. Visit → Lead: visits 4 (lead 3 is Lost), 7 (no lead) and 8 (lead 9 doesn't
	/// exist) have none.
	/// </summary>
	public abstract class RelationRequestProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly DateTime Since = Lead.Utc(2026, 1, 1);

		public static readonly TheoryData<string> Requests =
		[
			"""{ "dataSource": { "source": "Leads" }, "columns": ["Id", "Visits|Count()", "Visits|Max(At)", "Tours|Sum(Fee)"] }""",
			"""{ "dataSource": { "source": "Leads" }, "groupBy": ["Tours|Max(Fee / 0)"], "columns": ["Count()"] }""",
			"""{ "dataSource": { "source": "Leads" }, "groupBy": ["Status", "Tours|Min(1 / 0)"], "columns": ["Count()"], "order": [{ "column": 0 }] }""",
			"""{ "dataSource": { "source": "Leads" }, "columns": ["Id", "Tours|Sum(Fee / 0)", "Tours|Max(Fee / 0)"], "order": [{ "column": 1 }] }""",
			"""{ "dataSource": { "source": "Leads" }, "columns": ["Id"], "filters": [{ "field": "Tours|Sum(Fee / 0)", "condition": "Equals", "value": 0 }, { "field": "Tours|Min(Fee / 0)", "condition": "IsEmpty" }] }""",
			"""
			{ "dataSource": { "source": "Leads" },
			  "filters": [{ "field": "Visits|Count()", "condition": "GreaterThan", "value": 0 }],
			  "columns": ["Id", "Visits|Max(At)"],
			  "order": [{ "column": 1, "direction": "Descending" }], "page": { "index": 2, "size": 2 } }
			""",
			"""{ "dataSource": { "source": "Leads" }, "filters": [{ "field": "Visits|Count()", "condition": "GreaterThan", "value": 0 }], "columns": ["Id", "Visits|OrderByDescending(At)|First()|Page"] }""",
			"""{ "dataSource": { "source": "Leads" }, "filters": [{ "field": "Visits|Count()", "condition": "LessThan", "value": 2 }], "columns": ["Id", "Tours|Count() + Visits|Count()"] }""",
			"""{ "dataSource": { "source": "Visits" }, "columns": ["Id", "Lead.RepId", "Lead.CreatedAt", "Lead.Status"] }""",
			"""{ "dataSource": { "source": "Visits" }, "filters": [{ "field": "Lead.Status", "condition": "Equals", "value": "Won" }], "columns": ["Id", "Page"] }""",
			"""{ "dataSource": { "source": "Visits" }, "filters": [{ "field": "Lead.CreatedAt", "condition": "IsNotEmpty" }], "columns": ["Id", "Lead.CreatedAt"], "order": [{ "column": 1, "direction": "Descending" }, { "column": 0 }] }""",
			"""{ "dataSource": { "source": "Visits" }, "groupBy": ["Lead.RepId"], "columns": ["Count()"] }""",
			"""
			{ "dataSource": { "source": "Leads" }, "groupBy": ["RepId"],
			  "having": [{ "field": "Sum(Visits|Count())", "condition": "GreaterThan", "value": 1 }],
			  "columns": ["Sum(Visits|Count())", "Max(Tours|Sum(Fee))"] }
			""",
			"""{ "dataSource": { "source": "Tours" }, "columns": ["Id", "Lead.Visits|Count()", "Lead.Visits|Max(Page)"] }""",
			"""{ "dataSource": { "source": "Leads" }, "let": { "all": "Sum(Visits|Count())" }, "columns": ["Id", "Visits|Count() * 100 / :all"] }""",
			"""
			{ "dataSource": { "union": [
			    { "dataSource": { "source": "Leads" }, "columns": { "N": "Visits|Count()" } },
			    { "dataSource": { "source": "Tours" }, "columns": { "N": "Lead.Visits|Count()" } } ] },
			  "groupBy": ["N"], "columns": ["Count()"] }
			""",
		];

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task ARelationRequest_MatchesLinqToObjects(string json)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
			await using var context = fixture.CreateContext();
			var memoryRows = new RelationRows(await context.Leads.ToListAsync(), await context.Visits.ToListAsync(), await context.Tours.ToListAsync(), Since);

			var database = await Shaper<DatabaseRelationSources>(context).WithContext(new RelationScope(context, Since)).TableAsync(request);
			var memory = await Shaper<MemoryRelationSources>(context).WithContext(memoryRows).TableAsync(request);

			Assert.Equal(memory.Columns, database.Columns);
			Assert.Equal(memory.TotalCount, database.TotalCount);
			Assert.Equal(memory.TotalCount, (await Shaper<DatabaseRelationSources>(context).WithContext(new RelationScope(context, Since)).TableAsync(request.PastTheEnd())).TotalCount);
			Assert.NotEmpty(database.Rows);
			var unordered = request.Order.Count == 0 && request.GroupBy.Count > 0;
			Assert.Equal(Normalize(memory.Rows, unordered), Normalize(database.Rows, unordered));
		}

		[Fact]
		public async Task TheTargetsRestrictions_ReachTheSql()
		{
			using var context = fixture.CreateContext();
			var request = JsonSerializer.Deserialize<TableRequest>("""{ "dataSource": { "source": "Leads" }, "columns": ["Visits|Count()"] }""", Web)!;

			var sql = (await Shaper<DatabaseRelationSources>(context).WithContext(new RelationScope(context, Since)).QueryTableAsync(request)).Rows.ToQueryString();

			Assert.Contains("Bot", sql);
			Assert.Contains("LeadId", sql);
		}

		[Fact]
		public async Task ARestrictionValue_DoesNotRecompile()
		{
			using var compilations = new CompilationCounter();
			var create = fixture.WithPrivateQueryCache();
			var request = JsonSerializer.Deserialize<TableRequest>("""{ "dataSource": { "source": "Leads" }, "columns": ["Id", "Visits|Count()", "Tours|Sum(Fee)"], "order": [{ "column": 0 }] }""", Web)!;
			IQueryShaper? shaper = null;

			async Task<(int Compilations, object?[][] Rows)> Run(DateTime since)
			{
				using var context = create();
				compilations.Watch(context);
				shaper ??= Shaper<DatabaseRelationSources>(context);
				var rows = (await shaper.WithContext(new RelationScope(context, since)).QueryTableAsync(request)).Rows.ToList();
				return (compilations.Count(context), [.. rows]);
			}

			var first = await Run(Lead.Utc(2026, 1, 1));
			var second = await Run(Lead.Utc(2026, 6, 1));

			Assert.True(first.Compilations > 0);
			Assert.Equal(0, second.Compilations);
			Assert.NotEqual(Normalize(first.Rows, false), Normalize(second.Rows, false));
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
