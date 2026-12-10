using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// Bad values of every kind give a request error whose message the libraries wrote: no .NET type's full name, no
	/// framework phrase (decision 121.3).
	/// </summary>
	public partial class MessageLeakTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		[GeneratedRegex(@"System\.|Microsoft\.|\(Parameter '|Expression of type|Object reference|Nullable object|lambda_method|Exception\b|Input string was not|is not a valid value for|Arithmetic operation|un-representable")]
		private static partial Regex FrameworkText();

		private static IQueryShaper Shaper()
			=> new ServiceCollection().AddQueryShaper<TablesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static string Filter(string field, string condition, string value)
			=> $$"""{ "filters": [{ "field": "{{field}}", "condition": "{{condition}}", "value": {{value}} }] }""";

		public static TheoryData<string, string> Requests() => new()
		{
			{ "page", Filter("Quantity", "Equals", "\"abc\"") },
			{ "page", Filter("Quantity", "Equals", "1.5") },
			{ "page", Filter("Quantity", "Equals", "1e20") },
			{ "page", Filter("Price", "GreaterThan", "\"x\"") },
			{ "page", Filter("Code", "Equals", "\"not-a-guid\"") },
			{ "page", Filter("Code", "Equals", "12") },
			{ "page", Filter("CreatedAt", "Equals", "\"yesterday\"") },
			{ "page", Filter("CreatedAt", "GreaterThan", "true") },
			{ "page", Filter("IsActive", "Equals", "3") },
			{ "page", Filter("Status", "Equals", "\"Nope\"") },
			{ "page", Filter("Quantity", "In", "[]") },
			{ "page", Filter("Quantity", "In", "[\"a\", 1]") },
			{ "page", Filter("Code", "In", "[\"x\"]") },
			{ "page", Filter("Name", "GreaterThan", "[1, 2]") },
			{ "page", Filter("Quantity|Nope()", "Equals", "1") },
			{ "page", Filter("Quantity", "Equals", "[1, 2]") },
			{ "page", Filter("Price", "GreaterThan", "[1.5]") },
			{ "page", Filter("Status", "Equals", "[1]") },
			{ "table", """{ "let": { "far": "DateTime(\"9999-01-01\")|AddYears(1)" }, "columns": ["Name"] }""" },
			{ "table", """{ "let": { "n": "\"abc\"|ToInt()" }, "columns": ["Name"] }""" },
			{ "table", """{ "let": { "bad": "Name +" }, "columns": ["Name"] }""" },
			{ "table", """{ "let": { "n": "1e300|ToInt()" }, "columns": ["Name"] }""" },
			{ "table", """{ "columns": ["Name|ToInt()"] }""" },
			{ "table", """{ "columns": ["Price * Ratio"] }""" },
			{ "cursor", """{ "page": { "size": 2, "after": "!!!" } }""" },
			{ "cursor", """{ "page": { "size": 2, "after": "e30" } }""" },
			{ "cursor", """{ "page": { "size": 2, "after": "WzFd" } }""" },
			{ "cursor", """{ "page": { "size": 2, "after": "WyJ4Il0" } }""" },
			{ "cursor", """{ "page": { "size": 2, "after": "W251bGxd" } }""" },
		};

		[Theory]
		[MemberData(nameof(Requests))]
		public async Task ABadValue_GetsAMessageTheLibrariesWrote(string kind, string json)
		{
			await using var context = Database.CreateContext();
			var shaper = Shaper();

			Func<Task> read = kind switch
			{
				"page" => () => shaper.PageAsync(context.Products, JsonSerializer.Deserialize<QueryRequest>(json, Web)!),
				"cursor" => () => shaper.CursorPageAsync(context.Products, JsonSerializer.Deserialize<QueryRequest>(json, Web)!),
				_ => () => shaper.TableAsync(context.Products, JsonSerializer.Deserialize<TableRequest>(json, Web)!),
			};

			var ex = await Assert.ThrowsAsync<QueryRequestException>(read);
			Assert.DoesNotMatch(FrameworkText(), ex.Detail);
		}
	}
}
