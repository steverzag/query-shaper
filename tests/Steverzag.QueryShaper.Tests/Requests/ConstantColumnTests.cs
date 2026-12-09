using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// A table column that is a literal of a type other than a number, string or <c>bool</c> (a date, time, duration,
	/// <c>Guid</c> or enum) is filled in after the rows are read rather than sent to the database, whose literal for it
	/// isn't always read back as that type (SQL Server sends a date as text).
	/// </summary>
	public class ConstantColumnTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper()
			=> new ServiceCollection().AddQueryShaper<TablesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private TablePage Page(string json)
		{
			using var context = Database.CreateContext();
			return Shaper().Table(context.Products, Bind(json));
		}

		private static TableQuery Query(TestDbContext context, string json) => Shaper().QueryTable(context.Products, Bind(json));

		public static readonly TheoryData<string, object> Literals = new()
		{
			{ "DateTime(\\\"2000-01-01T10:30:00\\\")", new DateTime(2000, 1, 1, 10, 30, 0) },
			{ "DateOnly(\\\"2000-01-01\\\")", new DateOnly(2000, 1, 1) },
			{ "TimeOnly(\\\"10:30\\\")", new TimeOnly(10, 30) },
			{ "DateTimeOffset(\\\"2000-01-01T00:00:00+02:00\\\")", new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)) },
		};

		[Theory]
		[MemberData(nameof(Literals))]
		public void APerRowColumn_IsFilledIn(string literal, object expected)
		{
			var page = Page($$"""{ "columns": ["Id", "{{literal}}"] }""");

			Assert.Equal(expected.GetType(), page.Columns[1].Type);
			Assert.Equal([1, 2, 3, 4], page.Rows.Select(r => r[0]));
			Assert.All(page.Rows, row => Assert.Equal(expected, row[1]));
		}

		[Theory]
		[MemberData(nameof(Literals))]
		public void TheOnlyColumn_IsFilledIn_OncePerRow(string literal, object expected)
		{
			var page = Page($$"""{ "columns": ["{{literal}}"], "page": { "size": 3 } }""");

			Assert.Equal(4, page.TotalCount);
			Assert.Equal(3, page.Rows.Count);
			Assert.All(page.Rows, row => Assert.Equal([expected], row));
		}

		[Theory]
		[MemberData(nameof(Literals))]
		public void AGroupedColumn_IsFilledIn(string literal, object expected)
		{
			var page = Page($$"""{ "groupBy": ["IsActive"], "columns": ["Count()", "{{literal}}"] }""");

			Assert.Equal(expected.GetType(), page.Columns[2].Type);
			Assert.Equal(2, page.Rows.Count);
			Assert.All(page.Rows, row => Assert.Equal(expected, row[2]));
		}

		[Theory]
		[MemberData(nameof(Literals))]
		public void AKey_IsFilledIn_AndGroupsEveryRow(string literal, object expected)
		{
			var page = Page($$"""{ "groupBy": ["{{literal}}"], "columns": ["Count()", "Quantity|Sum()"] }""");

			Assert.Equal(TableColumnKind.Key, page.Columns[0].Kind);
			Assert.Equal(expected.GetType(), page.Columns[0].Type);
			Assert.Equal([[expected, 4, 350]], page.Rows);
		}

		[Fact]
		public void AKey_NextToAnother_KeepsItsGroups()
		{
			var page = Page("""{ "groupBy": ["DateOnly(\"2000-01-01\")", "IsActive"], "columns": ["Count()"] }""");

			Assert.Equal([[new DateOnly(2000, 1, 1), false, 1], [new DateOnly(2000, 1, 1), true, 3]], page.Rows);
		}

		[Fact]
		public void OrderingByAKey_IsANoOp()
		{
			var page = Page("""{ "groupBy": ["IsActive", "DateOnly(\"2000-01-01\")"], "columns": ["Count()"], "order": [{ "column": 1 }, { "column": 0, "direction": "Descending" }] }""");

			Assert.Equal([true, false], page.Rows.Select(r => r[0]));
		}

		[Fact]
		public void AStringKey_StaysInTheQuery()
		{
			using var context = Database.CreateContext();
			var rows = Query(context, """{ "groupBy": ["\"All\""], "columns": ["Count()"] }""").Rows.ToList();

			Assert.Equal([["All", 4]], rows);
		}

		[Fact]
		public void AVariable_IsFilledIn()
		{
			var page = Page("""{ "let": { "d": "DateOnly(\"2000-01-01\")" }, "columns": ["Id", ":d"] }""");

			Assert.All(page.Rows, row => Assert.Equal(new DateOnly(2000, 1, 1), row[1]));
		}

		[Fact]
		public void OrderingByIt_KeepsTheDefaultOrder()
		{
			var page = Page("""{ "columns": ["Id", "DateOnly(\"2000-01-01\")"], "order": [{ "column": 1, "direction": "Descending" }] }""");

			Assert.Equal([1, 2, 3, 4], page.Rows.Select(r => r[0]));
		}

		[Fact]
		public void ACursorTable_FillsItIn()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper();
			var first = shaper.CursorTable(context.Products, Bind("""{ "columns": ["Id", "DateOnly(\"2000-01-01\")"], "page": { "size": 3 } }"""));
			var second = shaper.CursorTable(context.Products,
				Bind($$"""{ "columns": ["Id", "DateOnly(\"2000-01-01\")"], "page": { "size": 3, "after": "{{first.NextCursor}}" } }"""));

			Assert.Equal([1, 2, 3], first.Rows.Select(r => r[0]));
			Assert.Equal([4], second.Rows.Select(r => r[0]));
			Assert.All(first.Rows.Concat(second.Rows), row => Assert.Equal(new DateOnly(2000, 1, 1), row[1]));
		}

		[Fact]
		public void TheRawRows_CannotBeRead_WithADateLiteral()
		{
			using var context = Database.CreateContext();
			var exception = Assert.Throws<NotSupportedException>(() => Query(context, """{ "columns": ["Id", "DateOnly(\"2000-01-01\")"] }""").Rows);

			Assert.Contains("filled in after the rows are read", exception.Message);
		}

		[Fact]
		public void Numbers_Strings_AndBools_StayInTheQuery()
		{
			using var context = Database.CreateContext();
			var rows = Query(context, """{ "columns": ["Id", "2.7m", "1", "\"text\"", "true"] }""").Rows.ToList();

			Assert.Equal(4, rows.Count);
			Assert.Equal([1, 2.7m, 1, "text", true], rows[0]);
		}
	}
}
