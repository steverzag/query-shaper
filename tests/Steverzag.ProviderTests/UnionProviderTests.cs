using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// The probe decision 089.10 asks for before any union API: three unrelated tables appended with <c>Concat</c> into one
	/// fixed class with typed, nullable slots, with a constant column, integers widened to <c>long</c>, an integer widened
	/// to <c>decimal</c>, an enum by name, slots left <c>null</c> in some branches, and a table request on top.
	/// </summary>
	public abstract class UnionProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		// Slots: S0 kind, D0 date, L0 rep (int, int, long), M0 money (null, int Fee, decimal Amount), S1 lead status by name.
		//
		// | Kind      | rows | rep 7 | D0 >= 2026-06-01 | M0 sum |
		// | Leads     | 5    | 3     | 4                | null   |
		// | Tours     | 4    | 3     | 3                | 175    |
		// | Contracts | 3    | 2     | 1 (one D0 null)  | 2480.75|

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		public static readonly TheoryData<string> Requests =
		[
			"""{ "groupBy": ["S0"], "columns": ["Count()"] }""",
			"""{ "filters": [{ "field": "D0", "condition": "GreaterThanOrEqual", "value": "2026-06-01T00:00:00Z" }], "groupBy": ["S0"], "columns": ["Count()"] }""",
			"""{ "filters": [{ "field": "L0", "condition": "Equals", "value": 7 }], "groupBy": ["S0"], "columns": ["Count()", "M0|Sum()"] }""",
			"""{ "groupBy": ["S0", "L0"], "columns": ["Count()", "L0|Max()"], "order": [{ "column": 0 }, { "column": 1 }] }""",
			"""{ "filters": [{ "field": "D0", "condition": "IsNotEmpty" }], "columns": ["S0", "D0", "L0", "M0", "S1"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "index": 2, "size": 4 } }""",
			"""{ "filters": [{ "field": "M0", "condition": "GreaterThan", "value": 60 }, { "field": "D0", "condition": "IsNotEmpty" }], "columns": ["S0", "D0", "M0", "M0 * 2"], "order": [{ "column": 1 }] }""",
			"""{ "filters": [{ "field": "D0", "condition": "IsNotEmpty" }], "columns": ["S0", "D0", "L0|Previous()"], "order": [{ "column": 1 }], "page": { "size": 5 } }""",
		];

		private IQueryShaper Shaper()
		{
			using var context = fixture.CreateContext();
			var unsortable = TestPresets.For(context).UnsortableTypes;
			return new ServiceCollection()
				.AddQueryShaper<NoConfiguration>(o => o.QueryPreset = new() { UnsortableTypes = unsortable })
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
		}

		private static IQueryable<SlotRow> Union(IQueryable<Lead> leads, IQueryable<Tour> tours, IQueryable<Contract> contracts)
			=> leads.Select(l => new SlotRow { S0 = "Leads", D0 = l.CreatedAt, L0 = l.RepId, M0 = null, S1 = l.Status.ToString() })
				.Concat(tours.Select(t => new SlotRow { S0 = "Tours", D0 = t.Date, L0 = t.RepId, M0 = t.Fee, S1 = null }))
				.Concat(contracts.Select(c => new SlotRow { S0 = "Contracts", D0 = c.SignedAt, L0 = c.RepId, M0 = c.Amount, S1 = null }));

		private static IQueryable<SlotRow> Union(MomentContext context) => Union(context.Leads, context.Tours, context.Contracts);

		private sealed class Holder<T>(T value)
		{
			public T Value { get; } = value;
		}

		/// <summary>
		/// The union with its literals as parameters, the way QueryShaper builds a request's literals (079,
		/// <c>ParameterHolder</c>): a kind per branch (string), a value per branch (decimal, in Leads only), a flag
		/// (bool) and an "as of" date (DateTime) in every branch. Null stays a constant.
		/// </summary>
		private static IQueryable<SlotRow> ParameterUnion(
			IQueryable<Lead> leads, IQueryable<Tour> tours, IQueryable<Contract> contracts, string[] kinds, decimal leadValue, DateTime asOf)
		{
			var (leadKind, tourKind, contractKind) = (new Holder<string>(kinds[0]), new Holder<string>(kinds[1]), new Holder<string>(kinds[2]));
			var value = new Holder<decimal?>(leadValue);
			var (yes, no) = (new Holder<bool?>(true), new Holder<bool?>(false));
			var date = new Holder<DateTime?>(asOf);

			return leads.Select(l => new SlotRow { S0 = leadKind.Value, D0 = l.CreatedAt, D1 = date.Value, L0 = l.RepId, M0 = value.Value, B0 = yes.Value, S1 = null })
				.Concat(tours.Select(t => new SlotRow { S0 = tourKind.Value, D0 = t.Date, D1 = date.Value, L0 = t.RepId, M0 = t.Fee, B0 = no.Value, S1 = null }))
				.Concat(contracts.Select(c => new SlotRow { S0 = contractKind.Value, D0 = c.SignedAt, D1 = date.Value, L0 = c.RepId, M0 = c.Amount, B0 = yes.Value, S1 = null }));
		}

		private static readonly string[] Kinds = ["Leads", "Tours", "Contracts"];

		private static readonly DateTime AsOf = Lead.Utc(2026, 12, 1);

		public static readonly TheoryData<string> ParameterRequests =
		[
			"""{ "groupBy": ["S0"], "columns": ["Count()", "M0|Sum()"] }""",
			"""{ "filters": [{ "field": "S0", "condition": "Equals", "value": "Tours" }], "columns": ["S0", "D0", "M0"], "order": [{ "column": 1 }] }""",
			"""{ "groupBy": ["B0"], "columns": ["Count()", "L0|Sum()"] }""",
			"""{ "filters": [{ "field": "D0", "condition": "IsNotEmpty" }, { "field": "D0 < D1", "condition": "Equals", "value": true }], "groupBy": ["S0", "B0"], "columns": ["Count()"] }""",
			"""{ "filters": [{ "field": "D0", "condition": "IsNotEmpty" }], "columns": ["S0", "D0", "D1", "B0", "M0 + 1"], "order": [{ "column": 0 }, { "column": 1 }], "page": { "index": 2, "size": 3 } }""",
		];

		[Theory]
		[MemberData(nameof(ParameterRequests))]
		public async Task ParameterLiterals_MatchLinqToObjects(string json)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
			var shaper = Shaper();
			await using var context = fixture.CreateContext();

			var database = await shaper.TableAsync(ParameterUnion(context.Leads, context.Tours, context.Contracts, Kinds, 1.5m, AsOf), request);
			var memory = shaper.Table(ParameterUnion(
				(await context.Leads.ToListAsync()).AsQueryable(),
				(await context.Tours.ToListAsync()).AsQueryable(),
				(await context.Contracts.ToListAsync()).AsQueryable(), Kinds, 1.5m, AsOf), request);

			Assert.Equal(memory.Columns, database.Columns);
			Assert.Equal(memory.TotalCount, database.TotalCount);
			Assert.NotEmpty(database.Rows);
			Assert.Equal(Normalize(memory.Rows, request.Order.Count == 0), Normalize(database.Rows, request.Order.Count == 0));
		}

		[Fact]
		public async Task ParameterLiterals_AreParametersInTheSql()
		{
			await using var context = fixture.CreateContext();

			var sql = ParameterUnion(context.Leads, context.Tours, context.Contracts, Kinds, 1.5m, AsOf).ToQueryString();
			var body = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];

			Assert.DoesNotContain("Leads'", body);
			Assert.DoesNotContain("Tours'", body);
			Assert.DoesNotContain("1.5", body);
			Assert.DoesNotContain("2026-12-01", body);
		}

		[Fact]
		public async Task ParameterLiterals_OtherValues_ReuseTheCompiledQuery()
		{
			var shaper = Shaper();
			var createContext = fixture.WithPrivateQueryCache();
			using var compilations = new CompilationCounter();
			var request = JsonSerializer.Deserialize<TableRequest>(
				"""{ "filters": [{ "field": "B0", "condition": "Equals", "value": true }], "groupBy": ["S0"], "columns": ["Count()", "M0|Sum()"] }""", Web)!;

			async Task<(int Compiled, string[] Rows)> Run(string[] kinds, decimal value)
			{
				await using var context = createContext();
				compilations.Watch(context);
				var page = await shaper.TableAsync(ParameterUnion(context.Leads, context.Tours, context.Contracts, kinds, value, AsOf), request);
				return (compilations.Count(context), Normalize(page.Rows, unordered: true));
			}

			var first = await Run(Kinds, 1.5m);
			var second = await Run(["Prospects", "Visits", "Deals"], 2m);

			Assert.True(first.Compiled > 0);
			Assert.Equal(0, second.Compiled);
			Assert.Equal(["Contracts|3|2480.75", "Leads|5|7.50"], first.Rows);
			Assert.Equal(["Deals|3|2480.75", "Prospects|5|10.00"], second.Rows);
		}

		private static async Task<IQueryable<SlotRow>> InMemory(MomentContext context) => Union(
			(await context.Leads.ToListAsync()).AsQueryable(),
			(await context.Tours.ToListAsync()).AsQueryable(),
			(await context.Contracts.ToListAsync()).AsQueryable());

		[Fact]
		public async Task TheUnion_ReadsEveryRow()
		{
			await using var context = fixture.CreateContext();

			var database = await Union(context).ToListAsync();
			var memory = (await InMemory(context)).ToList();

			Assert.Equal(12, database.Count);
			Assert.Equal(Sorted(memory), Sorted(database));
		}

		[Fact]
		public async Task TheReport_CountsEachKind()
		{
			await using var context = fixture.CreateContext();

			var counts = await Union(context).GroupBy(r => r.S0).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();

			Assert.Equal(
				[("Contracts", 3), ("Leads", 5), ("Tours", 4)],
				counts.Select(c => (c.Key!, c.Count)).OrderBy(c => c.Item1, StringComparer.Ordinal));
		}

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task ATableRequest_MatchesLinqToObjects(string json)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
			var shaper = Shaper();
			await using var context = fixture.CreateContext();

			var database = await shaper.TableAsync(Union(context), request);
			var memory = shaper.Table(await InMemory(context), request);

			Assert.Equal(memory.Columns, database.Columns);
			Assert.Equal(memory.TotalCount, database.TotalCount);
			Assert.NotEmpty(database.Rows);
			Assert.Equal(Normalize(memory.Rows, request.Order.Count == 0), Normalize(database.Rows, request.Order.Count == 0));
		}

		[Fact]
		public async Task AnEnumByName_Filters()
		{
			var request = JsonSerializer.Deserialize<TableRequest>(
				"""{ "filters": [{ "field": "S1", "condition": "Equals", "value": "Won" }], "columns": ["S0", "D0", "S1"], "order": [{ "column": 1 }] }""", Web)!;
			var shaper = Shaper();
			await using var context = fixture.CreateContext();

			var database = await shaper.TableAsync(Union(context), request);
			var memory = shaper.Table(await InMemory(context), request);

			string[] expected = ["Leads|2026-01-10T00:00:00|Won", "Leads|2026-09-20T00:00:00|Won"];
			Assert.Equal(expected, Normalize(database.Rows, unordered: false));
			Assert.Equal(expected, Normalize(memory.Rows, unordered: false));
		}

		// S1 is null outside the Leads branch: 7 of the 12 rows.
		[Theory]
		[InlineData("Equals", "Won")]
		[InlineData("NotEquals", "Won")]
		[InlineData("Contains", "o")]
		[InlineData("DoesNotContain", "o")]
		[InlineData("StartsWith", "N")]
		[InlineData("DoesNotStartWith", "N")]
		[InlineData("EndsWith", "w")]
		[InlineData("DoesNotEndWith", "w")]
		public async Task AStringFilter_OnNullSlots_MatchesLinqToObjects(string condition, string value)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(
				$$"""{ "filters": [{ "field": "S1", "condition": "{{condition}}", "value": "{{value}}" }], "groupBy": ["S0"], "columns": ["Count()"] }""", Web)!;
			var shaper = Shaper();
			await using var context = fixture.CreateContext();

			var database = await shaper.TableAsync(Union(context), request);
			var memory = shaper.Table(await InMemory(context), request);

			Assert.Equal(Normalize(database.Rows, unordered: true), Normalize(memory.Rows, unordered: true));
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public async Task ASearch_OnNullSlots_MatchesLinqToObjects(bool caseSensitive)
		{
			string[] lookups = ["S1", "S0"];
			await using var context = fixture.CreateContext();

			var database = await Union(context).WhereSearch(lookups, "o", caseSensitive).ToListAsync();
			var memory = (await InMemory(context)).WhereSearch(lookups, "o", caseSensitive).ToList();

			Assert.NotEmpty(database);
			Assert.Equal(Sorted(memory), Sorted(database));
		}

		[Fact]
		public async Task SlotsNoBranchSets_NeverReachTheSql()
		{
			await using var context = fixture.CreateContext();

			var sql = Union(context).ToQueryString();

			var unused = Regex.Matches(sql, @"\b(S([2-9]|1\d)|L([1-9]|1\d)|M([1-9]|1\d)|F\d+|B\d+|D([1-9]|1\d)|O\d+|Day\d+|Time\d+|Dur\d+|G\d+)\b");
			Assert.Empty(unused.Select(m => m.Value));
		}

		[Fact]
		public async Task TheWideClass_IsCachedOncePerShape()
		{
			var shaper = Shaper();
			var createContext = fixture.WithPrivateQueryCache();
			using var compilations = new CompilationCounter();

			async Task<int> Run(string value)
			{
				await using var context = createContext();
				compilations.Watch(context);
				var request = JsonSerializer.Deserialize<TableRequest>(
					$$"""{ "filters": [{ "field": "D0", "condition": "LessThan", "value": "{{value}}" }], "groupBy": ["S0"], "columns": ["Count()"] }""", Web)!;
				await shaper.TableAsync(Union(context), request);
				return compilations.Count(context);
			}

			var first = await Run("2026-06-01T00:00:00Z");
			var second = await Run("2026-09-01T00:00:00Z");

			Assert.True(first > 0);
			Assert.Equal(0, second);
		}

		private static string[] Sorted(IEnumerable<SlotRow> rows)
			=> [.. rows.Select(r => $"{r.S0}|{r.D0:O}|{r.L0}|{r.M0:0.00}|{r.S1}").Order(StringComparer.Ordinal)];

		private static string[] Normalize(IReadOnlyList<object?[]> rows, bool unordered)
		{
			var lines = rows.Select(row => string.Join("|", row.Select(v => v switch
			{
				DateTime d => d.ToString("O")[..19],
				decimal m => m.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
				_ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
			})));
			return unordered ? [.. lines.Order(StringComparer.Ordinal)] : [.. lines];
		}
	}

	/// <summary>Counts EF query compilations per watched context, through EF's diagnostic events (safe with other test classes running).</summary>
	internal sealed class CompilationCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
	{
		private readonly ConcurrentDictionary<DbContext, int> _counts = new();
		private readonly List<IDisposable> _subscriptions = [];

		public CompilationCounter() => _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));

		public void Watch(DbContext context) => _counts[context] = 0;

		public int Count(DbContext context) => _counts[context];

		public void OnNext(DiagnosticListener listener)
		{
			if (listener.Name == DbLoggerCategory.Name)
				lock (_subscriptions)
					_subscriptions.Add(listener.Subscribe(this));
		}

		public void OnNext(KeyValuePair<string, object?> e)
		{
			if (e.Key == CoreEventId.QueryCompilationStarting.Name && e.Value is QueryExpressionEventData { Context: { } context } && _counts.ContainsKey(context))
				_counts.AddOrUpdate(context, 1, (_, n) => n + 1);
		}

		public void OnCompleted() { }

		public void OnError(Exception error) { }

		public void Dispose()
		{
			lock (_subscriptions)
				foreach (var subscription in _subscriptions)
					subscription.Dispose();
		}
	}

	public sealed class SqliteUnionTests(SqliteFixture fixture) : UnionProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerUnionTests(SqlServerFixture fixture) : UnionProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlUnionTests(PostgreSqlFixture fixture) : UnionProviderTests<PostgreSqlFixture>(fixture);
}
