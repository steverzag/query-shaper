using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Extensibility;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>Decision 164: a reader has one span and one duration, with counts and configured names, never the client's text.</summary>
	public class TelemetryTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private const string Secret = "s3cret";

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		public sealed record Rows(TestDbContext Db, RowSet Sheet);

		public sealed class Configuration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.AddMap<Product, Category>(m => m.ForMember(c => c.Id, "Id").ForMember(c => c.Name, "Name"))
				.Store("Shop", (Rows c) => c.Db, new QueryPreset(), s => s
					.AddSource("Products", db => db.Products, out var products)
					.AddSource("Reviews", db => db.Reviews, out var reviews)
					.AddSource("Broken", Broken)
					.AddRelationMany("ReviewRows", reviews, (Product p) => p.Id, r => r.ProductId))
				.AddRowSets((Rows c, string _, CancellationToken _) => ValueTask.FromResult<RowSet?>(c.Sheet));

			private static IQueryable<Category> Broken(TestDbContext db) => throw new InvalidOperationException(Secret);
		}

		/// <summary>Hears only the reads under its own trace, since other tests read at the same time.</summary>
		private sealed class Recorder : IDisposable
		{
			private static readonly ActivitySource Tests = new("Tests." + nameof(TelemetryTests));

			private readonly ActivityListener _listener;
			private readonly MeterListener _meter = new();
			private readonly Activity _root;

			public Recorder()
			{
				_listener = new ActivityListener
				{
					ShouldListenTo = s => s.Name is QueryTelemetry.Name or "Tests." + nameof(TelemetryTests),
					Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
					ActivityStopped = a => { if (a.Source.Name == QueryTelemetry.Name && a.TraceId == _root?.TraceId) lock (Spans) Spans.Add(a); },
				};
				ActivitySource.AddActivityListener(_listener);
				_meter.InstrumentPublished = (instrument, listener) => { if (instrument.Meter.Name == QueryTelemetry.Name) listener.EnableMeasurementEvents(instrument); };
				_meter.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
				{
					if (Activity.Current?.TraceId != _root?.TraceId)
						return;
					Assert.Equal("queryshaper.read.duration", instrument.Name);
					Assert.True(value >= 0);
					lock (Durations)
						Durations.Add(tags.ToArray().ToDictionary(t => t.Key, t => t.Value));
				});
				_meter.Start();
				_root = Tests.StartActivity("root")!;
			}

			public List<Activity> Spans { get; } = [];

			public List<Dictionary<string, object?>> Durations { get; } = [];

			public Activity Root => _root;

			public (Activity Span, Dictionary<string, object?> Tags, Dictionary<string, object?> Duration) Single()
			{
				var span = Assert.Single(Spans);
				return (span, span.TagObjects.ToDictionary(t => t.Key, t => t.Value), Assert.Single(Durations));
			}

			public void Dispose()
			{
				_root.Dispose();
				_meter.Dispose();
				_listener.Dispose();
			}
		}

		private static IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<Configuration>(o => o.MaxBlendSides = 4).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Table(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static QueryRequest Query(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		private async Task Run(TableRequest request)
		{
			using var context = Database.CreateContext();
			await Shaper().WithContext(new Rows(context, new RowSet(["N"], [["1"]]))).TableAsync(request);
		}

		private static Dictionary<string, object?> Tags(params (string, object?)[] tags) => tags.ToDictionary(t => t.Item1, t => t.Item2);

		[Fact]
		public async Task ATable_HasASpanAndADuration()
		{
			using var recorder = new Recorder();

			await Run(Table("""
				{ "dataSource": { "source": "products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "groupBy": ["Name"], "columns": ["Count()"],
				  "filters": [{ "field": "Id", "condition": "GreaterThan", "value": 0 },
				              { "filters": [{ "field": "Id", "condition": "GreaterThan", "value": 0 }, { "field": "Name", "condition": "NotEquals", "value": "s3cret" }] }],
				  "page": { "index": 99, "size": 1 } }
				"""));

			var (span, tags, duration) = recorder.Single();
			Assert.Equal("queryshaper table Products", span.DisplayName);
			Assert.Equal(recorder.Root.SpanId, span.ParentSpanId);
			Assert.Equal(ActivityStatusCode.Unset, span.Status);
			var shared = Tags(("queryshaper.operation", "table"), ("queryshaper.data_source", "source"), ("queryshaper.store", "Shop"),
				("queryshaper.source", "Products"), ("queryshaper.outcome", "ok"));
			Assert.Equal(shared, duration);
			Assert.Equal(new Dictionary<string, object?>(shared)
			{
				["queryshaper.joins"] = 1,
				["queryshaper.filters"] = 3,
				["queryshaper.group_keys"] = 1,
				["queryshaper.counted"] = true,
				["queryshaper.rows"] = 0,
			}, tags);
			Assert.Same(recorder.Root, Activity.Current);
		}

		[Theory]
		[InlineData("page")]
		[InlineData("cursor_page")]
		[InlineData("table")]
		[InlineData("cursor_table")]
		public async Task EveryReader_IsRecordedOnce(string operation)
		{
			using var context = Database.CreateContext();
			var shaper = Shaper();
			var request = Query("""{ "order": [{ "field": "Id" }] }""");
			var table = Table("""{ "columns": ["Id"], "order": [{ "field": "Id" }] }""");
			var key = new OrderParameters[] { new("Id") };
			Func<Task>[] reads = operation switch
			{
				"page" => [() => shaper.PageAsync(context.Products, request), () => shaper.PageAsync<Product, Category>(context.Products, request),
					() => Task.FromResult(shaper.Page(context.Products, request)), () => Task.FromResult(shaper.Page<Product, Category>(context.Products, request))],
				"cursor_page" => [() => shaper.CursorPageAsync(context.Products, request), () => shaper.CursorPageAsync<Product, Category>(context.Products, request)],
				"table" => [() => shaper.TableAsync(context.Products, table), () => Task.FromResult(shaper.Table(context.Products, table))],
				_ => [() => shaper.CursorTableAsync(context.Products, table)],
			};
			foreach (var read in reads)
			{
				using var recorder = new Recorder();
				await read();
				var (span, tags, duration) = recorder.Single();
				Assert.Equal($"queryshaper {operation} Product", span.DisplayName);
				Assert.Equal(operation, duration["queryshaper.operation"]);
				Assert.Equal("Product", duration["queryshaper.row_type"]);
				Assert.False(duration.ContainsKey("queryshaper.source"));
				Assert.False(duration.ContainsKey("queryshaper.store"));
				Assert.Equal(4, tags["queryshaper.rows"]);
				Assert.Equal(false, tags["queryshaper.counted"]);
				Assert.False(duration.ContainsKey("queryshaper.counted"));
			}
		}

		[Theory]
		[InlineData("""{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "N": "Name" } }, { "dataSource": { "source": "Products" }, "columns": { "N": "Name" } }] }, "columns": ["N"], "order": [{ "column": 0 }] }""", "union", "Shop")]
		[InlineData("""{ "dataSource": { "rowSet": "s3cret" }, "columns": ["N"] }""", "row_set", null)]
		public async Task OtherDataSources_HaveNoSourceName(string json, string kind, string? store)
		{
			using var recorder = new Recorder();

			await Run(Table(json));

			var (span, _, duration) = recorder.Single();
			Assert.Equal($"queryshaper table {kind}", span.DisplayName);
			Assert.Equal(kind, duration["queryshaper.data_source"]);
			Assert.Equal(store, duration.GetValueOrDefault("queryshaper.store"));
			Assert.False(duration.ContainsKey("queryshaper.source"));
			AssertNothingOfTheClients(recorder);
		}

		[Theory]
		[InlineData("""{ "dataSource": { "source": "Products" }, "columns": ["s3cret"] }""", "UnknownProperty", "columns")]
		[InlineData("""{ "dataSource": { "source": "Products" }, "columns": ["Id"], "filters": [{ "field": "Name|Contains(\"s3cret\"", "condition": "Equals", "value": true }] }""", "Syntax", "filters")]
		[InlineData("""{ "dataSource": { "source": "s3cret" }, "columns": ["Id"] }""", "InvalidRequest", "dataSource")]
		[InlineData("""{ "dataSource": { "source": "Products", "join": [{ "relation": "s3cret", "as": "s3cret" }] }, "columns": ["Id"] }""", "UnknownProperty", "dataSource")]
		[InlineData("""{ "dataSource": { "source": "Products" }, "columns": ["Id"], "let": { "s3cret": "s3cret" } }""", null, "let")]
		[InlineData("""{ "dataSource": { "source": "Products" }, "columns": ["Id"], "page": { "index": 0 } }""", "InvalidRequest", "page")]
		[InlineData("""{ "dataSource": { "source": "Products" }, "columns": ["Sqrt(-1)"] }""", "InvalidArgument", "columns")]
		[InlineData("""{ "dataSource": { "source": "Products" }, "columns": ["3000000000|ToInt()"] }""", "Overflow", "columns")]
		public async Task ARejectedRequest_HasItsReason_AndIsNoError(string json, string? reason, string part)
		{
			using var recorder = new Recorder();

			await Assert.ThrowsAsync<QueryRequestException>(() => Run(Table(json)));

			var (span, tags, duration) = recorder.Single();
			Assert.Equal("rejected", duration["queryshaper.outcome"]);
			Assert.Equal(part, tags["queryshaper.error.part"]);
			Assert.False(duration.ContainsKey("queryshaper.error.part"));
			Assert.Equal(tags["error.type"], duration["error.type"]);
			if (reason is not null)
				Assert.Equal(reason, duration["error.type"]);
			Assert.Equal(ActivityStatusCode.Unset, span.Status);
			Assert.False(tags.ContainsKey("queryshaper.counted"));
			AssertNothingOfTheClients(recorder);
		}

		[Fact]
		public async Task AnUnknownSource_IsntInTheSpansName()
		{
			using var recorder = new Recorder();

			await Assert.ThrowsAsync<QueryRequestException>(() => Run(Table("""{ "dataSource": { "source": "s3cret" }, "columns": ["Id"] }""")));
			await Assert.ThrowsAsync<QueryRequestException>(() => Run(Table("""{ "columns": ["Id"] }""")));

			Assert.Equal(["queryshaper table", "queryshaper table"], recorder.Spans.Select(s => s.DisplayName));
		}

		[Theory]
		[InlineData("""
			{ "dataSource": { "union": [
			    { "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "columns": { "N": "Name" }, "filters": [{ "field": "Id", "condition": "GreaterThan", "value": 0 }] },
			    { "dataSource": { "source": "Products" }, "columns": { "N": "Name" }, "filters": [{ "field": "Id", "condition": "GreaterThan", "value": 0 }] }] },
			  "groupBy": ["N"], "columns": ["Count()"], "filters": [{ "field": "N", "condition": "IsNotEmpty" }] }
			""", 1, 3, 1)]
		[InlineData("""
			{ "dataSource": { "blend": [
			    { "as": "a", "dataSource": { "source": "Products" }, "groupBy": ["Name"], "columns": { "N": "Name", "C": "Count()" }, "filters": [{ "field": "Id", "condition": "GreaterThan", "value": 0 }] },
			    { "as": "b", "dataSource": { "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }, "groupBy": ["Name"], "columns": { "N": "Name", "C": "Count()" }, "on": [["a.N", "N"]] }] },
			  "columns": ["a.N", "b.C"] }
			""", 1, 1, 2)]
		public async Task ThePartsOfAUnionAndABlend_AreCounted(string json, int joins, int filters, int keys)
		{
			using var recorder = new Recorder();

			// The size of the request, whether it runs or is rejected.
			await Record.ExceptionAsync(() => Run(Table(json)));

			var (_, tags, _) = recorder.Single();
			Assert.Equal((joins, filters, keys), ((int)tags["queryshaper.joins"]!, (int)tags["queryshaper.filters"]!, (int)tags["queryshaper.group_keys"]!));
		}

		[Fact]
		public async Task AServerError_IsAnError_WithoutItsMessage()
		{
			using var recorder = new Recorder();

			await Assert.ThrowsAsync<InvalidOperationException>(() => Run(Table("""{ "dataSource": { "source": "Broken" }, "columns": ["Id"] }""")));

			var (span, _, duration) = recorder.Single();
			Assert.Equal("failed", duration["queryshaper.outcome"]);
			Assert.Equal("System.InvalidOperationException", duration["error.type"]);
			Assert.Equal(ActivityStatusCode.Error, span.Status);
			AssertNothingOfTheClients(recorder);
		}

		[Fact]
		public async Task ACanceledRead_IsNoError()
		{
			using var recorder = new Recorder();
			using var context = Database.CreateContext();

			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Shaper().PageAsync(context.Products, new QueryRequest(), new CancellationToken(canceled: true)));

			var (span, _, duration) = recorder.Single();
			Assert.Equal("canceled", duration["queryshaper.outcome"]);
			Assert.False(duration.ContainsKey("error.type"));
			Assert.Equal(ActivityStatusCode.Unset, span.Status);
		}

		private static void AssertNothingOfTheClients(Recorder recorder)
		{
			var span = recorder.Spans[0];
			Assert.Null(span.StatusDescription);
			Assert.Empty(span.Events);
			string?[] all = [span.DisplayName, .. span.TagObjects.Select(t => $"{t.Key}={t.Value}"), .. recorder.Durations[0].Select(t => $"{t.Key}={t.Value}")];
			Assert.DoesNotContain(all, t => t!.Contains(Secret, StringComparison.OrdinalIgnoreCase));
		}
	}
}
