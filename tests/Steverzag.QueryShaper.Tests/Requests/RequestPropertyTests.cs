using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CsCheck;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class RequestPropertyConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureDefaultOrder<Review>([new(nameof(Review.Id))])
			.ConfigureSearch<Product>([nameof(Product.Name)])
			.Store((BlendContext c) => c, SqlitePresets.Default, s => s
				.AddSource("Products", c => c.Db.Products)
				.AddSource("Reviews", c => c.Db.Reviews))
			.AddRowSets((BlendContext c, string key, CancellationToken _) => ValueTask.FromResult(c.Sets.GetValueOrDefault(key)));
	}

	/// <summary>
	/// Property tests for the binder and the shaper (decision 123.3): valid requests of every kind, mutated, bind to a
	/// request or fail with a <see cref="JsonException"/>, and shape to a result or fail with a
	/// <see cref="QueryRequestException"/> whose message the libraries wrote, each within its budget.
	/// </summary>
	public partial class RequestPropertyTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		internal const long Iterations = 300;
		private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
		private static readonly RowSet Budgets = new(["Category", "Budget"], [["Tools", "50"], ["Kitchen", "10"], [null, "5"]]);

		[GeneratedRegex(@"System\.|Microsoft\.|\(Parameter '|Expression of type|Object reference|Nullable object|lambda_method|Exception\b|Input string was not|is not a valid value for|Arithmetic operation|un-representable")]
		private static partial Regex FrameworkText();

		public enum Kind { Page, Cursor, Table, Sources, CursorTable }

		internal static readonly (Kind Kind, string Json)[] Samples =
		[
			(Kind.Page, """{ "search": "a", "filters": [{ "field": "Quantity", "condition": "GreaterThan", "value": 10 }, { "connector": "Or", "filters": [{ "field": "Name", "condition": "Contains", "value": "a" }, { "field": "CreatedAt", "condition": "LessThan", "value": "2030-01-01T00:00:00" }] }], "order": [{ "field": "Price", "direction": "Descending" }], "page": { "index": 1, "size": 2 } }"""),
			(Kind.Page, """{ "let": { "total": { "selector": "Sum(Quantity)", "over": "all" } }, "filters": [{ "field": "Quantity * 100 / :total > 10", "condition": "Equals", "value": true }, { "field": "Status", "condition": "In", "value": ["Active", "Draft"] }], "page": { "size": 3 } }"""),
			(Kind.Page, """{ "filters": [{ "field": "Tags", "condition": "ContainsAny", "value": ["new"] }, { "field": "Reviews.Stars|Max()|Coalesce(0)", "condition": "GreaterThanOrEqual", "value": 2 }], "order": [{ "field": "Category.Name" }, { "field": "Id" }] }"""),
			(Kind.Cursor, """{ "order": [{ "field": "Name" }], "page": { "size": 2 } }"""),
			(Kind.Cursor, """{ "filters": [{ "field": "Price", "condition": "LessThan", "value": 100.5 }], "order": [{ "field": "Price", "direction": "Descending" }], "page": { "size": 1 } }"""),
			(Kind.Table, """{ "columns": ["Id", "Name", "Price * 2", "Quantity|Previous()"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "index": 1, "size": 3 } }"""),
			(Kind.Table, """{ "let": { "n": "Count()" }, "groupBy": ["Category.Name"], "columns": ["Count() * 100 / :n", "Sum(Quantity)"], "having": [{ "field": "Sum(Quantity)", "condition": "GreaterThan", "value": 0 }], "order": [{ "field": "Category.Name" }] }"""),
			(Kind.Sources, """{ "dataSource": { "source": "Reviews" }, "filters": [{ "field": "Stars", "condition": "GreaterThanOrEqual", "value": 3 }], "columns": ["Id", "Stars"] }"""),
			(Kind.Sources, """{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "Key": "Id|ToText()", "N": "Quantity" } }, { "dataSource": { "source": "Reviews" }, "columns": { "Key": "ProductId|ToText()", "N": "Stars" } }] }, "groupBy": ["Key"], "columns": ["Count()", "Sum(N)"] }"""),
			(Kind.Sources, """{ "dataSource": { "blend": [{ "as": "p", "dataSource": { "source": "Products" }, "groupBy": ["Category"], "columns": { "Category": "Category.Name", "Stock": "Sum(Quantity)" } }, { "as": "b", "kind": "left", "on": [["p.Category", "b.Category"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Category": "Category", "Budget": "Budget|ParseInt()" } }] }, "columns": ["p.Category", "b.Budget", "p.Stock - b.Budget"] }"""),
			(Kind.CursorTable, """{ "columns": ["Id", "Name"], "order": [{ "field": "Name" }], "page": { "size": 2 } }"""),
			(Kind.CursorTable, """{ "groupBy": ["Category.Name"], "columns": ["Count()"], "page": { "size": 1 } }"""),
		];

		// ---- mutations

		private static readonly string[] Values =
		[
			"null", "true", "false", "0", "-1", "2147483648", "-2147483648", "9223372036854775807", "1e308", "-1e308", "0.5",
			"\"\"", "\"x\"", "\"Name\"", "\"Quantity|Sum()\"", "\"((((\"", "\":nope\"", "\"Ascending\"", "\"Or\"", "\"In\"",
			"\"2030-01-01T00:00:00\"", "\"WzFd\"", "\"!!!\"", "[]", "{}", "[null]", "[1, \"a\", true]",
			"""{ "field": "Id", "condition": "Equals", "value": 1 }""", """{ "column": 0 }""", """{ "source": "Nope" }""",
			"\"" + new string('a', 3_000) + "\"",
			new string('[', 300) + new string(']', 300),
			string.Concat(Enumerable.Repeat("""{ "filters": [""", 80)) + """{ "field": "Id", "condition": "Equals", "value": 1 }""" + string.Concat(Enumerable.Repeat("] }", 80)),
		];

		private static readonly string[] Names =
		[
			"field", "condition", "value", "filters", "connector", "columns", "groupBy", "having", "let", "order", "page",
			"size", "index", "after", "dataSource", "union", "blend", "source", "rowSet", "as", "kind", "on", "search",
			"direction", "column", "over", "selector", "unknown", "",
		];

		private static List<(JsonNode? Node, JsonNode? Parent, string? Key, int Index)> Nodes(JsonNode root)
		{
			var nodes = new List<(JsonNode?, JsonNode?, string?, int)> { (root, null, null, -1) };
			void Walk(JsonNode? node)
			{
				switch (node)
				{
					case JsonObject obj:
						foreach (var (key, child) in obj.ToList())
						{
							nodes.Add((child, obj, key, -1));
							Walk(child);
						}
						break;
					case JsonArray array:
						for (var i = 0; i < array.Count; i++)
						{
							nodes.Add((array[i], array, null, i));
							Walk(array[i]);
						}
						break;
				}
			}
			Walk(root);
			return nodes;
		}

		private static void Set(JsonNode parent, string? key, int index, JsonNode? value)
		{
			if (parent is JsonObject obj)
				obj[key!] = value;
			else
				((JsonArray)parent)[index] = value;
		}

		private static readonly JsonDocumentOptions Deep = new() { MaxDepth = 1_000 };
		private static readonly JsonSerializerOptions Writer = new() { MaxDepth = 1_000 };

		private static string MutateOnce(string json, int at, int kind, int pick)
		{
			if (kind == 5)
				return json[..(at % (json.Length + 1))];

			JsonNode? root;
			try
			{
				root = JsonNode.Parse(json, documentOptions: Deep);
			}
			catch (JsonException)
			{
				return json;
			}
			if (root is null)
				return json;
			var nodes = Nodes(root);
			var (node, parent, key, index) = nodes[at % nodes.Count];
			var value = JsonNode.Parse(Values[pick % Values.Length], documentOptions: Deep);

			switch (kind)
			{
				case 0 when parent is null:
					return value?.ToJsonString(Writer) ?? "null";
				case 0:
					Set(parent, key, index, value);
					break;
				case 1 when parent is JsonObject obj:
					obj.Remove(key!);
					break;
				case 1 when parent is JsonArray array:
					array.RemoveAt(index);
					break;
				case 2 when node is JsonObject target:
					target[Names[pick % Names.Length]] = value;
					break;
				case 3 when node is JsonArray list && list.Count > 0:
					list.Add(list[pick % list.Count]?.DeepClone());
					break;
				case 4 when parent is JsonObject renamed && Names[pick % Names.Length] is var name && !renamed.ContainsKey(name):
					renamed.Remove(key!);
					renamed[name] = node;
					break;
			}
			return root.ToJsonString(Writer);
		}

		internal static readonly Gen<(Kind Kind, string Json)> Mutated =
			Gen.Select(Gen.Int[0, Samples.Length - 1], Gen.Select(Gen.Int[0, 10_000], Gen.Int[0, 5], Gen.Int[0, 1_000]).Array[1, 3],
				(sample, edits) =>
				{
					var json = Samples[sample].Json;
					foreach (var (at, kind, pick) in edits)
						json = MutateOnce(json, at, kind, pick);
					return (Samples[sample].Kind, json);
				});

		// ---- running

		private static IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<RequestPropertyConfiguration>(o => { o.QueryPreset = SqlitePresets.Default; o.MaxBlendSides = 4; })
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		private static readonly IQueryShaper Shared = Shaper();

		private static T? Bind<T>(string json) where T : class
		{
			try
			{
				return JsonSerializer.Deserialize<T>(json, Web);
			}
			catch (JsonException)
			{
				return null;
			}
			catch (Exception ex)
			{
				throw new Exception($"Binding threw {ex.GetType().Name}, not a {nameof(JsonException)}.", ex);
			}
		}

		private async Task Run(Kind kind, string json)
		{
			await using var context = Database.CreateContext();
			var sources = Shared.WithContext(new BlendContext(context, new() { ["budgets"] = Budgets }));
			Func<Task> read = () => kind switch
			{
				Kind.Page => Bind<QueryRequest>(json) is { } request ? Shared.PageAsync(context.Products, request) : Task.CompletedTask,
				Kind.Cursor => Bind<QueryRequest>(json) is { } request ? Shared.CursorPageAsync(context.Products, request) : Task.CompletedTask,
				Kind.Table => Bind<TableRequest>(json) is { } request ? Shared.TableAsync(context.Products, request) : Task.CompletedTask,
				Kind.Sources => Bind<TableRequest>(json) is { } request ? sources.TableAsync(request) : Task.CompletedTask,
				_ => Bind<TableRequest>(json) is { } request ? Shared.CursorTableAsync(context.Products, request) : Task.CompletedTask,
			};

			var watch = Stopwatch.StartNew();
			try
			{
				await read();
			}
			catch (QueryRequestException ex)
			{
				if (FrameworkText().IsMatch(ex.Detail))
					throw new Exception($"The message isn't the libraries' own: {ex.Detail}", ex);
			}
			catch (Exception ex)
			{
				throw new Exception($"Shaping threw {ex.GetType().Name}, not a {nameof(QueryRequestException)}.", ex);
			}
			if (watch.Elapsed > Budget)
				throw new TimeoutException($"Shaping took {watch.Elapsed.TotalMilliseconds:0} ms.");
		}

		private static string Print((Kind Kind, string Json) sample)
			=> $"{sample.Kind}: {(sample.Json.Length > 400 ? $"{sample.Json[..400]}… ({sample.Json.Length} chars)" : sample.Json)}";

		internal Task Check(long iterations) => Mutated.SampleAsync(sample => Run(sample.Kind, sample.Json), iter: iterations, threads: 1, print: Print);

		[Fact]
		public async Task EverySample_Runs()
		{
			foreach (var (kind, json) in Samples)
			{
				await using var context = Database.CreateContext();
				var sources = Shared.WithContext(new BlendContext(context, new() { ["budgets"] = Budgets }));
				await (kind switch
				{
					Kind.Page => (Task)Shared.PageAsync(context.Products, JsonSerializer.Deserialize<QueryRequest>(json, Web)!),
					Kind.Cursor => Shared.CursorPageAsync(context.Products, JsonSerializer.Deserialize<QueryRequest>(json, Web)!),
					Kind.Table => Shared.TableAsync(context.Products, JsonSerializer.Deserialize<TableRequest>(json, Web)!),
					Kind.Sources => sources.TableAsync(JsonSerializer.Deserialize<TableRequest>(json, Web)!),
					_ => Shared.CursorTableAsync(context.Products, JsonSerializer.Deserialize<TableRequest>(json, Web)!),
				});
			}
		}

		[Fact]
		public Task AMutatedRequest_BindsOrFails_AndRunsOrIsA400() => Check(Iterations);

		// ---- failures the properties found, kept as regular tests (decision 123.4)

		[Theory]
		[InlineData(Kind.Page, """{ "filters": [{ "field": "", "condition": "Equals", "value": 1 }] }""", "filters[0].field")]
		[InlineData(Kind.Table, """{ "columns": ["Id"], "filters": [{ "field": "", "condition": "GreaterThan", "value": 0 }] }""", "filters[0].field")]
		[InlineData(Kind.Table, """{ "groupBy": ["Category.Name"], "columns": ["Count()"], "having": [{ "field": "", "condition": "GreaterThan", "value": 0 }] }""", "having[0].field")]
		public async Task AnEmptyFilterField_IsA400(Kind kind, string json, string path)
		{
			await using var context = Database.CreateContext();
			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => kind == Kind.Page
				? Shared.PageAsync(context.Products, JsonSerializer.Deserialize<QueryRequest>(json, Web)!)
				: Shared.TableAsync(context.Products, JsonSerializer.Deserialize<TableRequest>(json, Web)!));

			Assert.Equal(path, ex.Path);
			Assert.Equal("The field can't be empty.", ex.Detail);
		}
	}

	[Trait("Category", "Fuzz")]
	public class RequestFuzzTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		[FuzzFact]
		public Task AMutatedRequest_BindsOrFails_AndRunsOrIsA400() => new RequestPropertyTests(Database).Check(FuzzFactAttribute.Iterations);
	}
}
