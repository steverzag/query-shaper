using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	public sealed class ParameterConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureSearch<Scalar>([nameof(Scalar.Text)])
			.ConfigureDefaultOrder<Scalar>([new(nameof(Scalar.Id))])
			.ConfigureDefaultOrder<Moment>([new(nameof(Moment.Id))]);
	}

	/// <summary>
	/// The same request with other values gives the same SQL, with the values as parameters and none of them in the text
	/// (decision 127.2): EF Core's query cache then holds one entry per request shape, however many values clients send.
	/// </summary>
	public abstract class ParameterProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<ParameterConfiguration>(o => o.QueryPreset = fixture.Preset)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		// The parameter declarations ToQueryString writes above the SQL: SQLite's ".param set", SQL Server's "DECLARE",
		// Npgsql's "-- @p='…'". They hold the values, so they differ from one request to the next.
		private static string Body(string sql) => string.Join('\n', sql.Split('\n')
			.Where(line => !line.StartsWith(".param set ", StringComparison.Ordinal)
				&& !line.StartsWith("DECLARE @", StringComparison.Ordinal)
				&& !line.StartsWith("-- @", StringComparison.Ordinal))).Trim();

		private static void AssertSameShape(string first, string second, string firstValue, string secondValue)
		{
			var body = Body(first);
			Assert.Equal(body, Body(second));
			Assert.DoesNotContain(firstValue, body, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain(secondValue, Body(second), StringComparison.OrdinalIgnoreCase);
		}

		private static T Bind<T>(string template, string value) => JsonSerializer.Deserialize<T>(template.Replace("$v", value), Web)!;

		// Each case: a request with $v where a value goes, and two values, as they're written in the JSON and as they'd
		// appear in the SQL if they were inlined.
		public static TheoryData<string, string, string, string> ScalarRequests => new()
		{
			{ "a number", """{ "filters": [{ "field": "Number", "condition": "Equals", "value": $v }] }""", "987654", "876543" },
			{ "a decimal", """{ "filters": [{ "field": "Amount", "condition": "GreaterThan", "value": $v }] }""", "98765.4321", "87654.3219" },
			{ "a string, Equals", """{ "filters": [{ "field": "Text", "condition": "Equals", "value": "$v" }] }""", "zq-first", "zq-second" },
			{ "a string, Contains", """{ "filters": [{ "field": "Text", "condition": "Contains", "value": "$v" }] }""", "zq-first", "zq-second" },
			{ "a string, StartsWith", """{ "filters": [{ "field": "Text", "condition": "StartsWith", "value": "$v" }] }""", "zq-first", "zq-second" },
			{ "a Guid", """{ "filters": [{ "field": "Code", "condition": "Equals", "value": "$v" }] }""", "6f1c2a77-0d4e-4b8a-9c11-3e5f7a9b2d40", "7a2d3b88-1e5f-4c9b-8d22-4f6a8b0c3e51" },
			{ "an In list", """{ "filters": [{ "field": "Number", "condition": "In", "value": [$v, 13] }] }""", "987654", "876543" },
			{ "the search", """{ "search": "$v" }""", "zq-first", "zq-second" },
			{ "a condition's literal", """{ "filters": [{ "field": "Number > $v", "condition": "Equals", "value": true }] }""", "987654", "876543" },
			{ "a decimal literal in a condition", """{ "filters": [{ "field": "Amount * $v > Real", "condition": "Equals", "value": true }] }""", "1.987654", "1.876543" },
			{ "a literal variable", """{ "let": { "m": "$v" }, "filters": [{ "field": "Number > :m", "condition": "Equals", "value": true }] }""", "987654", "876543" },
			{ "nested filters", """{ "filters": [{ "field": "Flag", "condition": "Equals", "value": true }, { "connector": "Or", "filters": [{ "field": "Number", "condition": "Equals", "value": $v }, { "connector": "Or", "field": "Text", "condition": "Contains", "value": "zq-$v" }] }] }""", "987654", "876543" },
		};

		[Theory]
		[MemberData(nameof(ScalarRequests))]
		public void AQueryRequest_IsOneShape(string what, string template, string first, string second)
		{
			if (WrittenInline(what))
				return;
			var shaper = Shaper();
			using var context = fixture.CreateContext();

			AssertSameShape(
				shaper.Query(context.Scalars, Bind<QueryRequest>(template, first)).ToQueryString(),
				shaper.Query(context.Scalars, Bind<QueryRequest>(template, second)).ToQueryString(),
				first, second);
		}

		public static TheoryData<string, string, string> MomentRequests => new()
		{
			{ """{ "filters": [{ "field": "At", "condition": "GreaterThan", "value": "$vT13:57:31" }] }""", "2031-07-19", "2032-08-21" },
			{ """{ "filters": [{ "field": "Day", "condition": "Equals", "value": "$v" }] }""", "2031-07-19", "2032-08-21" },
			{ """{ "filters": [{ "field": "AtOffset", "condition": "Equals", "value": "$vT13:57:31+00:00" }] }""", "2031-07-19", "2032-08-21" },
			{ """{ "filters": [{ "field": "Time", "condition": "Equals", "value": "$v" }] }""", "13:57:31", "14:58:32" },
		};

		[Theory]
		[MemberData(nameof(MomentRequests))]
		public void ADateRequest_IsOneShape(string template, string first, string second)
		{
			var shaper = Shaper();
			using var context = fixture.CreateContext();
			try
			{
				_ = shaper.Query(context.Moments, Bind<QueryRequest>(template, first));
			}
			catch (QueryRequestException)
			{
				// The preset refuses the comparison (SQLite's DateTimeOffset), so no SQL is sent.
				return;
			}

			AssertSameShape(
				shaper.Query(context.Moments, Bind<QueryRequest>(template, first)).ToQueryString(),
				shaper.Query(context.Moments, Bind<QueryRequest>(template, second)).ToQueryString(),
				first, second);
		}

		public static TheoryData<string, string, string> TableRequests => new()
		{
			{ """{ "filters": [{ "field": "Number", "condition": "GreaterThan", "value": $v }], "columns": ["Id", "Number"] }""", "987654", "876543" },
			{ """{ "columns": ["Id", "Number > $v"] }""", "987654", "876543" },
			{ """{ "let": { "m": "$v" }, "columns": ["Id", "Number > :m"] }""", "987654", "876543" },
			{ """{ "groupBy": ["Level"], "columns": ["Count()"], "having": [{ "field": "Number|Sum() > $v", "condition": "Equals", "value": true }] }""", "987654", "876543" },
			{ """{ "groupBy": ["Level"], "columns": ["Number|Sum()"], "having": [{ "field": "Number|Sum()", "condition": "LessThan", "value": $v }] }""", "987654", "876543" },
		};

		[Theory]
		[MemberData(nameof(TableRequests))]
		public void ATableRequest_IsOneShape(string template, string first, string second)
		{
			var shaper = Shaper();
			using var context = fixture.CreateContext();

			AssertSameShape(
				shaper.QueryTable(context.Scalars, Bind<TableRequest>(template, first)).Rows.ToQueryString(),
				shaper.QueryTable(context.Scalars, Bind<TableRequest>(template, second)).Rows.ToQueryString(),
				first, second);
		}

		// A decimal value is written into the SQL where the preset asks for it (SQL Server: decision 132), so its shape
		// changes with the value there.
		private bool WrittenInline(string what) => fixture.Preset.Policy.InlinedTypes.Contains(typeof(decimal)) && what.Contains("decimal", StringComparison.Ordinal);

		// The same request with another value reuses EF Core's compiled query (decision 127.2): ToQueryString can match while
		// the cache misses, when a value sits in the expression tree but not in the SQL.
		public static TheoryData<string, string, string, string, string> CachedRequests()
		{
			var data = new TheoryData<string, string, string, string, string>();
			foreach (var row in ScalarRequests)
				data.Add((string)row[0], "query", (string)row[1], (string)row[2], (string)row[3]);
			foreach (var row in TableRequests)
				data.Add("a table", "table", (string)row[0], (string)row[1], (string)row[2]);
			data.Add("a page", "table", """{ "columns": ["Id", "Number"], "page": { "index": $v, "size": 2 } }""", "3", "4");
			data.Add("a group page", "table", """{ "groupBy": ["Level"], "columns": ["Count()"], "page": { "index": $v, "size": 1 } }""", "3", "4");
			data.Add("a neighbor offset", "table", """{ "columns": ["Id", "Number|Previous($v)"] }""", "3", "4");
			return data;
		}

		// Literals that stay constants (decision 079.7): function arguments, plain arithmetic and a literal column. Each value
		// compiles its own query; a change here is a change to 079.7.
		public static TheoryData<string, string, string, string, string> ConstantRequests => new()
		{
			{ "plain arithmetic", "table", """{ "columns": ["Id", "Number + $v"] }""", "987654", "876543" },
			{ "plain arithmetic on groups", "table", """{ "groupBy": ["Level"], "columns": ["Number|Sum() * $v"] }""", "987654", "876543" },
			{ "a function argument", "table", """{ "columns": ["Id", "Text|Contains(\"$v\")"] }""", "zq-first", "zq-second" },
			{ "a function's digits", "table", """{ "columns": ["Id", "Amount|Round($v)"] }""", "3", "4" },
			{ "a literal column", "table", """{ "columns": ["Id", "$v"] }""", "987654", "876543" },
		};

		private int CompilationsForAnotherValue(string kind, string template, string first, string second)
		{
			var shaper = Shaper();
			var createContext = fixture.WithPrivateQueryCache();
			using var compilations = new CompilationCounter();
			int Run(string value)
			{
				using var context = createContext();
				compilations.Watch(context);
				if (kind == "query")
					_ = shaper.Query(context.Scalars, Bind<QueryRequest>(template, value)).ToList();
				else
					_ = shaper.Table(context.Scalars, Bind<TableRequest>(template, value));
				return compilations.Count(context);
			}

			Run(first);
			return Run(second);
		}

		[Theory]
		[MemberData(nameof(CachedRequests))]
		public void AnotherValue_CompilesNoNewQuery(string what, string kind, string template, string first, string second)
		{
			if (WrittenInline(what))
				return;
			Assert.Equal(0, CompilationsForAnotherValue(kind, template, first, second));
		}

		[Theory]
		[MemberData(nameof(ConstantRequests))]
		public void AConstant_CompilesPerValue(string what, string kind, string template, string first, string second)
		{
			Assert.NotNull(what);
			Assert.NotEqual(0, CompilationsForAnotherValue(kind, template, first, second));
		}

		[Fact]
		public void ATablePage_IsOneShape()
		{
			var shaper = Shaper();
			using var context = fixture.CreateContext();
			var table = shaper.QueryTable(context.Scalars, new TableRequest { Columns = ["Id", "Number"] });

			// The first page has no offset, and on the second the offset equals the size, which EF sends as one parameter:
			// each is a shape of its own, so the pages compared are the third and fourth.
			AssertSameShape(
				table.ForPage(new PageRequest(Index: 3, Size: 98765)).Rows.ToQueryString(),
				table.ForPage(new PageRequest(Index: 4, Size: 98765)).Rows.ToQueryString(),
				"197530", "296295");
			Assert.Equal(
				Body(table.ForPage(new PageRequest(Index: 3, Size: 98765)).Rows.ToQueryString()),
				Body(table.ForPage(new PageRequest(Index: 3, Size: 87654)).Rows.ToQueryString()));
		}

		[Theory]
		[InlineData("Number")]
		[InlineData("Text")]
		[InlineData("Amount")]
		[InlineData("Code")]
		public async Task ACursor_IsOneShape(string field)
		{
			if (WrittenInline(field == nameof(Scalar.Amount) ? "decimal" : field))
				return;
			var shaper = Shaper();
			var request = new TableRequest { Columns = ["Id", field], Order = [new TableOrder { Field = field }] };
			string? second, third;
			await using (var context = fixture.CreateContext())
			{
				var first = await shaper.CursorTableAsync(context.Scalars, request with { Page = new PageRequest(Size: 1) });
				second = first.NextCursor;
			}
			await using (var context = fixture.CreateContext())
			{
				var page = await shaper.CursorTableAsync(context.Scalars, request with { Page = new PageRequest(Size: 1) { After = second } });
				third = page.NextCursor;
			}
			Assert.NotNull(second);
			Assert.NotNull(third);

			await using var reading = fixture.CreateContext();
			var afterFirst = shaper.QueryCursorTable(reading.Scalars, request with { Page = new PageRequest(Size: 1) { After = second } }).Rows.ToQueryString();
			var afterSecond = shaper.QueryCursorTable(reading.Scalars, request with { Page = new PageRequest(Size: 1) { After = third } }).Rows.ToQueryString();

			Assert.Equal(Body(afterFirst), Body(afterSecond));
			foreach (var row in fixture.Scalars)
			{
				var value = typeof(Scalar).GetProperty(field)!.GetValue(row);
				if (value is string { Length: < 3 } or int and < 100)
				{
					// Too short to tell apart from the rest of the SQL.
					continue;
				}
				Assert.DoesNotContain(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!, Body(afterFirst), StringComparison.OrdinalIgnoreCase);
			}
		}
	}
}
