using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;
using Steverzag.QueryShaper.Tests.Requests;

namespace Steverzag.QueryShaper.Tests.Pagination
{
	/// <summary>Cursor paging for per-row tables (Shapely Lens finding R4): <c>CursorTable</c> and <c>CursorTableAsync</c>.</summary>
	public class CursorTableTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// | Id | Name   | Category | IsActive | Quantity | NullableQuantity |
		// | 1  | Hammer | Tools    | true     | 100      | 100              |
		// | 2  | Shovel | Garden   | true     | 0        | null             |
		// | 3  | Wrench | Tools    | false    | 50       | 0                |
		// | 4  | Rake   | Garden   | true     | 200      | 200              |

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper<TConfiguration>() where TConfiguration : Steverzag.QueryShaper.Configuration.QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static TableRequest WithAfter(string json, string? after)
		{
			var request = Bind(json);
			return request with { Page = (request.Page ?? new PageRequest()) with { After = after } };
		}

		private CursorTablePage Cursor(string json, string? after = null)
		{
			using var context = Database.CreateContext();
			return Shaper<TablesConfiguration>().CursorTable(context.Products, WithAfter(json, after));
		}

		private List<object?[]> Walk(string json)
		{
			var rows = new List<object?[]>();
			string? after = null;
			do
			{
				var page = Cursor(json, after);
				rows.AddRange(page.Rows);
				after = page.NextCursor;
			}
			while (after is not null);
			return rows;
		}

		// Every row on one numbered page, with empty values last as a cursor puts them when OrderNulls isn't set.
		private object?[][] Numbered(string json)
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<TablesConfiguration>(o => o.OrderNulls = NullsPosition.Last)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();
			return [.. shaper.Table(context.Products, Bind(json) with { Page = new PageRequest(1, 100) }).Rows];
		}

		[Fact]
		public void ThePages_FollowTheDefaultOrder_UntilTheLast()
		{
			const string json = """{ "columns": ["Id", "Name"], "page": { "size": 3 } }""";
			var first = Cursor(json);
			var second = Cursor(json, first.NextCursor);

			Assert.Equal([[1, "Hammer"], [2, "Shovel"], [3, "Wrench"]], first.Rows);
			Assert.True(first.HasMore);
			Assert.Equal([[4, "Rake"]], second.Rows);
			Assert.False(second.HasMore);
			Assert.Null(second.NextCursor);
			Assert.Equal(3, second.PageSize);
			Assert.Equal(["Id", "Name"], first.Columns.Select(c => c.Selector));
		}

		[Theory]
		[InlineData("""{ "columns": ["Name"], "order": [{ "column": 0 }], "page": { "size": 1 } }""")]
		[InlineData("""{ "columns": ["Category.Name", "Id"], "order": [{ "column": 0, "direction": "Descending" }], "page": { "size": 1 } }""")]
		[InlineData("""{ "columns": ["NullableQuantity", "Id"], "order": [{ "column": 0 }], "page": { "size": 2 } }""")]
		[InlineData("""{ "columns": ["Name"], "order": [{ "field": "Quantity", "direction": "Descending" }], "page": { "size": 1 } }""")]
		[InlineData("""{ "columns": ["Id"], "order": [{ "field": "NullableQuantity" }], "page": { "size": 2 } }""")]
		[InlineData("""{ "columns": ["Id"], "filters": [{ "field": "IsActive", "condition": "Equals", "value": true }], "page": { "size": 2 } }""")]
		[InlineData("""{ "let": { "least": "Min(Quantity)" }, "columns": ["Id", "Quantity - :least"], "order": [{ "column": 1, "direction": "Descending" }], "page": { "size": 1 } }""")]
		public void WalkingThePages_GivesTheNumberedTablesRows(string json)
			=> Assert.Equal(Numbered(json), Walk(json));

		[Theory]
		[InlineData("""{ "groupBy": ["Category.Name"], "columns": ["Count()"], "page": { "size": 1 } }""")]
		[InlineData("""{ "groupBy": ["Category.Name", "IsActive"], "columns": ["Sum(Quantity)"], "order": [{ "column": 2, "direction": "Descending" }], "page": { "size": 1 } }""")]
		[InlineData("""{ "groupBy": ["NullableQuantity"], "columns": ["Count()"], "page": { "size": 2 } }""")]
		[InlineData("""{ "groupBy": ["Category.Name"], "order": [{ "field": "Sum(Quantity)" }], "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 0 }], "page": { "size": 1 } }""")]
		public void AGroupedTable_IsWalkedInTheNumberedTablesOrder(string json)
		{
			var walked = Walk(json);

			Assert.Equal(Numbered(json), walked);
			Assert.NotEmpty(walked);
		}

		[Fact]
		public void AGroupedTablesCursor_IsntACursorForItsRows()
		{
			var grouped = Cursor("""{ "groupBy": ["Name"], "page": { "size": 1 } }""");

			var ex = Assert.Throws<QueryRequestException>(() => Cursor("""{ "columns": ["Name"], "order": [{ "column": 0 }], "page": { "size": 1 } }""", grouped.NextCursor));

			Assert.Equal("page.after", ex.Path);
		}

		[Fact]
		public void AnInMemoryColumn_IsComputed()
			=> Assert.Equal([["0100"], ["0000"]], Cursor("""{ "columns": ["Quantity|Format(\"0000\")"], "page": { "size": 2 } }""").Rows);

		[Fact]
		public void ACursorForAnotherOrder_IsRejectedAtPageAfter()
		{
			var first = Cursor("""{ "columns": ["Name"], "order": [{ "column": 0 }], "page": { "size": 1 } }""");

			var ex = Assert.Throws<QueryRequestException>(() => Cursor("""{ "columns": ["Name"], "page": { "size": 1 } }""", first.NextCursor));

			Assert.Equal("page.after", ex.Path);
			Assert.Contains("different order", ex.Detail);
		}

		[Theory]
		[InlineData("""{ "columns": ["Id"] }""", "not-a-cursor", "page.after")]
		[InlineData("""{ "columns": ["Id"], "page": { "index": 2 } }""", null, "page.index")]
		[InlineData("""{ "groupBy": ["Category.Name"], "columns": ["Count()"], "order": [{ "column": 5 }] }""", null, "order[0].column")]
		[InlineData("""{ "columns": ["Id", "Quantity|Previous()"] }""", null, "columns")]
		[InlineData("""{ "columns": ["Id"], "order": [{ "column": 3 }] }""", null, "order[0].column")]
		public void AnInvalidRequest_IsReportedAtItsPath(string json, string? after, string path)
			=> Assert.Equal(path, Assert.Throws<QueryRequestException>(() => Cursor(json, after)).Path);

		[Fact]
		public void WithoutADefaultOrderOrAKey_ItsAServerError()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<TablesWithoutDefaultOrderConfiguration>();

			Assert.Throws<InvalidOperationException>(() => shaper.CursorTable(context.Products, Bind("""{ "columns": ["Id"] }""")));
		}

		[Fact]
		public async Task TheEfAddOn_EndsTheOrderWithThePrimaryKey()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<TablesWithoutDefaultOrderConfiguration>();
			const string json = """{ "columns": ["Category.Name", "Name"], "order": [{ "column": 0 }], "page": { "size": 3 } }""";

			var first = await shaper.CursorTableAsync(context.Products, Bind(json));
			var second = await shaper.CursorTableAsync(context.Products, WithAfter(json, first.NextCursor));

			Assert.Equal([["Garden", "Shovel"], ["Garden", "Rake"], ["Tools", "Hammer"]], first.Rows);
			Assert.Equal([["Tools", "Wrench"]], second.Rows);
			Assert.False(second.HasMore);
		}

		[Fact]
		public async Task ANamedSource_KeepsItsRestrictions()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<NamedSourcesConfiguration>().WithContext(context);
			const string json = """{ "dataSource": { "source": "Products" }, "columns": ["Id"], "page": { "size": 2 } }""";

			var first = await shaper.CursorTableAsync(Bind(json));
			var second = await shaper.CursorTableAsync(WithAfter(json, first.NextCursor));

			Assert.Equal([[1], [2]], first.Rows);
			Assert.Equal([[4]], second.Rows);
			Assert.False(second.HasMore);
		}

		[Theory]
		[InlineData("""{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } }] }, "columns": ["Name"] }""", "dataSource.union")]
		[InlineData("""{ "dataSource": { "rowSet": "sheet" }, "columns": ["A"] }""", "dataSource.rowSet")]
		[InlineData("""{ "columns": ["Id"] }""", "dataSource")]
		[InlineData("""{ "dataSource": { "source": "Nowhere" }, "columns": ["Id"] }""", "dataSource.source")]
		public async Task ANamedTableThatIsntOneSource_IsRejected(string json, string path)
		{
			using var context = Database.CreateContext();
			var shaper = Shaper<NamedSourcesConfiguration>().WithContext(context);

			Assert.Equal(path, (await Assert.ThrowsAsync<QueryRequestException>(async () => await shaper.CursorTableAsync(Bind(json)))).Path);
		}

		[Fact]
		public void TheJson_HasTheColumnsRowsAndCursor()
		{
			var json = JsonSerializer.Serialize(Cursor("""{ "columns": ["Id"], "page": { "size": 1 } }"""), Web);

			Assert.StartsWith("""{"columns":[{"selector":"Id","kind":"Value","typeName":"int"}],"rows":[[1]],"nextCursor":""", json);
			Assert.EndsWith(""","hasMore":true,"pageSize":1}""", json);
		}
	}
}
