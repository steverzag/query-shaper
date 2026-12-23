using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed record BlendContext(TestDbContext Db, Dictionary<string, RowSet> Sets);

	public sealed class BlendsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.ConfigureSearch<Product>([nameof(Product.Name)])
			.Store((BlendContext c) => c, StorePreset.FromServices, s => s
				.AddSource("Products", c => c.Db.Products.Where(p => p.IsActive)))
			.AddRowSets((BlendContext c, string key, CancellationToken _) => ValueTask.FromResult(c.Sets.GetValueOrDefault(key)));
	}

	/// <summary>Decision 093.5–12: blends, data sources read on their own and joined in memory, with a table request on top.</summary>
	public class BlendTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Source "Products" (active only), grouped by category:  | Category | Stock |  Garden 200 (Shovel 0 + Rake 200), Tools 100 (Hammer)
		// Row set "budgets":                                       | Category | Budget |  Tools 50, Kitchen 10, (empty) 5
		private static readonly RowSet Budgets = new(["Category", "Budget"], [["Tools", "50"], ["Kitchen", "10"], [null, "5"]]);

		private static readonly RowSet Ids = new(["Id", "Note"], [["4", "last"], ["1", "first"], ["x", "bad"]]);

		private const string Stock = """{ "as": "p", "dataSource": { "source": "Products" }, "groupBy": ["Category"], "columns": { "Category": "Category.Name", "Stock": "Sum(Quantity)" } }""";

		private static string Budget(string kind = "full")
			=> $$"""{ "as": "b", "kind": "{{kind}}", "on": [["p.Category", "b.Category"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Category": "Category", "Budget": "Budget|ParseInt()" } }""";

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null, QueryPreset? preset = null)
			=> new ServiceCollection().AddSingleton(new StorePreset(preset ?? new QueryPreset())).AddQueryShaper<BlendsConfiguration>(o => { o.MaxBlendSides = 4; configure?.Invoke(o); }).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static string Request(string rest, params string[] sides) => $$"""{ "dataSource": { "blend": [{{string.Join(", ", sides)}}] }, {{rest}} }""";

		private IQueryShaper Bound(IQueryShaper? shaper = null)
			=> (shaper ?? Shaper()).WithContext(new BlendContext(Database.CreateContext(), new() { ["budgets"] = Budgets, ["ids"] = Ids }));

		private Task<TablePage> Table(string json, IQueryShaper? shaper = null) => Bound(shaper).TableAsync(Bind(json));

		private Task<QueryRequestException> Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Table(json, shaper));

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		[Fact]
		public async Task AFullBlend_JoinsADatabaseReportWithASheet_AndComputesAcrossThem()
		{
			var page = await Table(Request("""
				"columns": ["p.Category", "b.Category", "p.Stock", "b.Budget", "p.Stock - b.Budget"]
				""", Stock, Budget()));

			Assert.Equal(
				[["Garden", null, 200L, null, null], ["Tools", "Tools", 100L, 50L, 50L], [null, "Kitchen", null, 10L, null], [null, null, null, 5L, null]],
				Rows(page));
			Assert.Equal(["p.Category", "b.Category", "p.Stock", "b.Budget", "p.Stock - b.Budget"], page.Columns.Select(c => c.Selector));
			Assert.Equal(typeof(long?), page.Columns[2].Type);
			Assert.Equal(4, page.TotalCount);
		}

		[Theory]
		[InlineData("inner", new[] { "Tools" })]
		[InlineData("left", new[] { "Garden", "Tools" })]
		[InlineData("right", new[] { "Tools", "Kitchen", "" })]
		public async Task TheKinds_KeepTheRowsWithNoMatch(string kind, string[] categories)
		{
			var page = await Table(Request("""
				"columns": ["p.Category|Coalesce(b.Category)|Coalesce(\"\")"]
				""", Stock, Budget(kind)));

			Assert.Equal(categories, Rows(page).Select(r => (string)r[0]!));
		}

		[Fact]
		public async Task ASide_RefusesNeighbors_ButRunsTheOtherInMemoryFunctions()
		{
			var ex = await Rejected(Request("""
				"columns": ["p.Category"]
				""", """{ "as": "p", "dataSource": { "source": "Products" }, "columns": { "Category": "Category.Name", "Before": "Quantity|Previous()" } }""", Budget("left")));
			Assert.Equal("dataSource.blend[0].columns.Before", ex.Path);
			Assert.Equal("'Quantity|Previous()' reads neighbor rows (Previous or Next), and a side has no order of its own. Use it in the blend's columns, which follow the request's order.", ex.Detail);

			var page = await Table(Request("""
				"columns": ["p.Category", "p.Padded", "p.Padded|Previous()"], "order": [{ "column": 1 }]
				""", """{ "as": "p", "dataSource": { "source": "Products" }, "columns": { "Category": "Category.Name", "Padded": "Quantity|Format(\"0000\")" } }""", Budget("left")));
			Assert.Equal([["Garden", "0000", null], ["Tools", "0100", "0000"], ["Garden", "0200", "0100"]], Rows(page));
		}

		[Fact]
		public async Task TheTopLayer_OrdersByAField_WrittenAsAliasDotColumn()
		{
			var page = await Table(Request("""
				"filters": [{ "field": "b.Budget", "condition": "GreaterThan", "value": 6 }],
				"columns": ["b.Category"], "order": [{ "field": "b.Budget", "direction": "Descending" }]
				""", Stock, Budget()));
			Assert.Equal([["Tools"], ["Kitchen"]], Rows(page));

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Table(Request("""
				"columns": ["b.Category"], "order": [{ "field": "Budget" }]
				""", Stock, Budget())));
			Assert.Equal("order[0].field", ex.Path);
		}

		[Fact]
		public async Task TheTopLayer_Filters_Orders_Groups_AndPages_InMemory()
		{
			var filtered = await Table(Request("""
				"filters": [{ "field": "b.Budget", "condition": "GreaterThan", "value": 6 }],
				"columns": ["b.Category", "b.Budget"], "order": [{ "column": 1 }]
				""", Stock, Budget()));
			Assert.Equal([["Kitchen", 10L], ["Tools", 50L]], Rows(filtered));

			var grouped = await Table(Request("""
				"groupBy": ["p.Category|Coalesce(\"none\")"], "columns": ["Count()"]
				""", Stock, Budget()));
			Assert.Equal([["Garden", 1], ["Tools", 1], ["none", 2]], Rows(grouped));

			var paged = await Table(Request("""
				"columns": ["b.Budget"], "page": { "index": 2, "size": 3 }
				""", Stock, Budget()));
			Assert.Equal([[5L]], Rows(paged));
			Assert.Equal(4, paged.TotalCount);
		}

		[Fact]
		public async Task IntegerKeysOfDifferentWidths_Match_AndUnparsableKeysNeverDo()
		{
			var page = await Table(Request("""
				"columns": ["p.Name", "i.Note"]
				""",
				"""{ "as": "p", "dataSource": { "source": "Products" }, "columns": { "Id": "Id", "Name": "Name" } }""",
				"""{ "as": "i", "on": [["p.Id", "i.Id"]], "dataSource": { "rowSet": "ids" }, "columns": { "Id": "Id|ParseLong()", "Note": "Note" } }"""));

			Assert.Equal([["Hammer", "first"], ["Rake", "last"]], Rows(page));
		}

		[Fact]
		public async Task ThreeSides_JoinLeftToRight_OnAnyEarlierSide()
		{
			var page = await Table(Request("""
				"columns": ["p.Name", "b.Budget", "i.Note"]
				""",
				"""{ "as": "p", "dataSource": { "source": "Products" }, "columns": { "Id": "Id", "Name": "Name", "Category": "Category.Name" } }""",
				"""{ "as": "b", "kind": "left", "on": [["p.Category", "b.Category"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Category": "Category", "Budget": "Budget|ParseInt()" } }""",
				"""{ "as": "i", "kind": "left", "on": [["p.Id", "i.Id"]], "dataSource": { "rowSet": "ids" }, "columns": { "Id": "Id|ParseInt()", "Note": "Note" } }"""));

			Assert.Equal([["Hammer", 50L, "first"], ["Shovel", null, null], ["Rake", null, "last"]], Rows(page));
		}

		[Fact]
		public async Task AReferenceNeedsItsSide()
		{
			var bare = await Rejected(Request("""
				"columns": ["Stock"]
				""", Stock, Budget()));
			Assert.Equal(("columns[0]", "'Stock' needs its side: write 'p.Stock'."), (bare.Path, bare.Detail));

			var alias = await Rejected(Request("""
				"columns": ["x.Stock"]
				""", Stock, Budget()));
			Assert.Contains("'x' isn't a side of the blend", alias.Detail);

			var column = await Rejected(Request("""
				"filters": [{ "field": "b.Spend", "condition": "Equals", "value": 1 }], "columns": ["b.Budget"]
				""", Stock, Budget()));
			Assert.Equal(("filters[0].field", "The side 'b' has no column 'Spend'."), (column.Path, column.Detail));

			var side = await Rejected(Request("""
				"columns": ["b"]
				""", Stock, Budget()));
			Assert.Contains("'b' is a side of the blend", side.Detail);
		}

		/// <summary>Finding R40: a value out of range says which filter, in the blend's rows and in a side.</summary>
		[Fact]
		public async Task AValueOutOfRange_SaysWhichPart()
		{
			var top = await Rejected(Request("""
				"columns": ["p.Stock"], "filters": [{ "field": "b.Budget", "condition": "GreaterThan", "value": 0 }, { "field": "b.Budget * 9000000000000000000", "condition": "GreaterThan", "value": 0 }]
				""", Stock, Budget()));
			Assert.Equal("filters[1].field", top.Path);

			var side = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, """{ "as": "b", "on": [["p.Category", "b.Category"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Category": "Category" }, "filters": [{ "field": "Category", "condition": "IsNotEmpty" }, { "field": "Budget|ParseInt() * 2000000000", "condition": "GreaterThan", "value": 0 }] }"""));
			Assert.Equal("dataSource.blend[1].filters[1].field", side.Path);
		}

		[Fact]
		public async Task TopLayerErrors_AreInTheClientsTerms()
		{
			var exception = await Rejected(Request("""
				"columns": ["b.Category + 1"]
				""", Stock, Budget()));

			Assert.Equal("columns[0]", exception.Path);
			Assert.DoesNotContain("Right", exception.Detail);
			Assert.DoesNotContain("S0", exception.Detail);
		}

		[Fact]
		public async Task KeysOfDifferentTypes_AreA400AtThePair()
		{
			var exception = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, """{ "as": "b", "on": [["p.Stock", "b.Budget"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Budget": "Budget" } }"""));

			Assert.Equal("dataSource.blend[1].on[0]", exception.Path);
			Assert.Contains("'p.Stock' is an integer and 'b.Budget' is text", exception.Detail);
		}

		[Fact]
		public async Task AnOnPair_NamesAnEarlierSideThenThisOne()
		{
			var later = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, """{ "as": "b", "on": [["b.Category", "p.Category"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Category": "Category" } }"""));
			Assert.Equal("dataSource.blend[1].on[0][0]", later.Path);

			var unknown = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, """{ "as": "b", "on": [["p.Category", "b.Nope"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Category": "Category" } }"""));
			Assert.Equal(("dataSource.blend[1].on[0][1]", "The side 'b' has no column 'Nope'."), (unknown.Path, unknown.Detail));
		}

		[Fact]
		public async Task ASidesErrors_PointAtItsNamedColumns()
		{
			var column = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", """{ "as": "p", "dataSource": { "source": "Products" }, "groupBy": ["Category"], "columns": { "Category": "Category.Name", "Stock": "Sum(Nope)" } }"""));
			Assert.Equal("dataSource.blend[0].columns.Stock", column.Path);

			var key = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", """{ "as": "p", "dataSource": { "source": "Products" }, "groupBy": ["Category"], "columns": { "Category": "Name|ParseInt()", "Stock": "Sum(Quantity)" } }"""));
			Assert.Equal("dataSource.blend[0].columns.Category", key.Path);

			var source = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", """{ "as": "p", "dataSource": { "source": "Nope" }, "columns": { "Stock": "Quantity" } }"""));
			Assert.Equal("dataSource.blend[0].dataSource.source", source.Path);

			var groupBy = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", """{ "as": "p", "dataSource": { "source": "Products" }, "groupBy": ["Nope"], "columns": { "Stock": "Sum(Quantity)" } }"""));
			Assert.Equal("dataSource.blend[0].groupBy[0]", groupBy.Path);
		}

		[Fact]
		public async Task ASideWithAnEmptyDataSource_IsToldWhatASideCanBe()
		{
			var ex = await Rejected(Request("""
				"columns": ["b.Name"]
				""", """{ "as": "b", "dataSource": { }, "columns": { "Name": "Name" } }"""));

			Assert.Equal("dataSource.blend[0].dataSource.source", ex.Path);
			Assert.Equal("A side's data source needs a 'source', a 'union' or a 'rowSet'.", ex.Detail);
		}

		[Theory]
		[InlineData("""
			"order": [{ "column": 0 }]
			""", "dataSource.blend[0].order", "A side is read whole, so it has no order. Order the blend's rows in the request's own 'order'.")]
		[InlineData("""
			"Page": { "size": 2 }
			""", "dataSource.blend[0].page", "A side is read whole, so it has no page. Page the blend's rows with the request's own 'page'.")]
		[InlineData("""
			"let": { "X": "Id" }
			""", "dataSource.blend[0].let", "A side has no let. Write the value in its columns, or name values on the blended rows in the request's own 'let'.")]
		[InlineData("""
			"filter": [{ "field": "Id", "condition": "Equals", "value": "1" }]
			""", "dataSource.blend[0].filter", "A side has no 'filter'. Its fields are 'as', 'dataSource', 'columns', 'search', 'filters', 'groupBy', 'having', 'kind' and 'on'.")]
		[InlineData("""
			"note": "kept for the builder"
			""", "dataSource.blend[0].note", "A side has no 'note'. Its fields are 'as', 'dataSource', 'columns', 'search', 'filters', 'groupBy', 'having', 'kind' and 'on'.")]
		public async Task ASidesUnknownField_IsA400_WithAdviceForTheRequestsOwnFields(string field, string path, string detail)
		{
			var ex = await Rejected(Request("""
				"columns": ["b.Id"]
				""", $$"""{ "as": "b", "dataSource": { "rowSet": "ids" }, "columns": { "Id": "Id" }, {{field}} }"""));

			Assert.Equal(path, ex.Path);
			Assert.Equal(detail, ex.Detail);
		}

		[Fact]
		public async Task AnOverflowingCast_PointsAtTheSideColumn_OrTheTopLayer()
		{
			var big = new RowSet(["N"], [["9000000000"]]);
			var shaper = Shaper().WithContext(new BlendContext(Database.CreateContext(), new() { ["big"] = big }));

			var side = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.TableAsync(Bind(Request("""
				"columns": ["b.Small"]
				""", """{ "as": "b", "dataSource": { "rowSet": "big" }, "columns": { "Small": "N|ParseLong()|ToInt()" } }"""))));
			Assert.Equal("dataSource.blend[0].columns.Small", side.Path);

			var top = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.TableAsync(Bind(Request("""
				"columns": ["b.N", "b.N|ToInt()"]
				""", """{ "as": "b", "dataSource": { "rowSet": "big" }, "columns": { "N": "N|ParseLong()" } }"""))));
			Assert.Equal("columns[1]", top.Path);
		}

		[Theory]
		[InlineData("b.N|Round(b.D)", "The digits to round to must be from 0 to 28 for a decimal, not 40.")]
		[InlineData("b.N|Round(b.D - 50)", "The digits to round to must be from 0 to 28 for a decimal, not -10.")]
		[InlineData("b.N|ToDouble()|Round(50 + 49)", "The digits to round to must be from 0 to 15 for a double, not 99.")]
		public async Task ComputedDigitsOutOfRange_PointAtTheColumn(string column, string detail)
		{
			var set = new RowSet(["N", "D"], [["1.2345", "40"]]);
			var shaper = Shaper().WithContext(new BlendContext(Database.CreateContext(), new() { ["set"] = set }));

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.TableAsync(Bind(Request($"""
				"columns": ["b.N", "{column}"]
				""", """{ "as": "b", "dataSource": { "rowSet": "set" }, "columns": { "N": "N|ParseDecimal()", "D": "D|ParseInt()" } }"""))));

			Assert.Equal("columns[1]", ex.Path);
			Assert.Equal(detail, ex.Detail);
		}

		[Fact]
		public async Task DigitsFromAnotherColumn_Round()
		{
			var set = new RowSet(["N", "D"], [["1.2345", "1"], ["1.2345", "3"], ["1.2345", null]]);
			var shaper = Shaper().WithContext(new BlendContext(Database.CreateContext(), new() { ["set"] = set }));

			var page = await shaper.TableAsync(Bind(Request("""
				"columns": ["b.N|Round(b.D)"]
				""", """{ "as": "b", "dataSource": { "rowSet": "set" }, "columns": { "N": "N|ParseDecimal()", "D": "D|ParseInt()" } }""")));

			Assert.Equal([1.2m, 1.234m, null], page.Rows.Select(r => r[0]));
		}

		[Fact]
		public async Task ARowSetSideKey_CanBeParsed()
		{
			var page = await Table(Request("""
				"columns": ["b.Big", "b.Total"]
				""", """{ "as": "b", "dataSource": { "rowSet": "budgets" }, "groupBy": ["Big"], "columns": { "Big": "Budget|ParseInt() > 20", "Total": "Sum(Budget|ParseInt())" } }"""));

			Assert.Equal([[false, 15L], [true, 50L]], Rows(page));
		}

		[Fact]
		public async Task TheShape_IsChecked()
		{
			Assert.Equal("dataSource", (await Rejected("""{ "dataSource": { "source": "Products", "blend": [] }, "columns": ["x"] }""")).Path);
			Assert.Equal("dataSource.blend", (await Rejected("""{ "dataSource": { "blend": [] }, "columns": ["x"] }""")).Path);
			Assert.Equal("search", (await Rejected(Request("""
				"search": "x", "columns": ["p.Stock"]
				""", Stock))).Path);
			Assert.Equal("dataSource.blend[1].as", (await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, Budget().Replace("\"b\"", "\"P\"")))).Path);
			Assert.Equal("dataSource.blend[0].on", (await Rejected(Request("""
				"columns": ["b.Budget"]
				""", Budget()))).Path);
			Assert.Equal("dataSource.blend[1].on", (await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, """{ "as": "b", "dataSource": { "rowSet": "budgets" }, "columns": { "Budget": "Budget" } }"""))).Path);
			Assert.Equal("dataSource.blend[0].dataSource.blend", (await Rejected(Request("""
				"columns": ["p.Stock"]
				""", """{ "as": "p", "dataSource": { "blend": [] }, "columns": { "Stock": "Stock" } }"""))).Path);
			Assert.Equal("dataSource.blend[0].columns.A", (await Rejected(Request("""
				"columns": ["p.a"]
				""", """{ "as": "p", "dataSource": { "source": "Products" }, "columns": { "a": "Id", "A": "Name" } }"""))).Path);
			Assert.Equal("dataSource.join[0].kind", (await Rejected("""{ "dataSource": { "source": "Products", "join": [{ "relation": "Category", "as": "c", "kind": "full" }] }, "columns": ["Id"] }""")).Path);
		}

		[Fact]
		public async Task TheLimits()
		{
			var sides = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, Budget()), Shaper(o => o.MaxBlendSides = 1));
			Assert.Equal("dataSource.blend[1]", sides.Path);

			var off = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock), Shaper(o => o.MaxBlendSides = 0));
			Assert.Equal("dataSource.blend", off.Path);

			var sideRows = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, Budget()), Shaper(o => o.MaxBlendSideRows = 1));
			Assert.Equal(("dataSource.blend[0]", "The side 'p' has more than 1 rows; group or filter it."), (sideRows.Path, sideRows.Detail));

			var joined = await Rejected(Request("""
				"columns": ["p.Stock"]
				""", Stock, Budget()), Shaper(o => o.MaxBlendRows = 2));
			Assert.Equal("dataSource.blend[1].on", joined.Path);
			Assert.Contains("Joining 'b' gives more than 2 rows", joined.Detail);
		}

		[Fact]
		public void TheRowSetAndBlendLimits_AreInTheDescription()
		{
			var defaults = new ServiceCollection().AddQueryShaper<BlendsConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>().DescribeFields<Product>().Limits;
			Assert.Equal((64, 50_000, 0, 10_000, 20_000),
				(defaults.MaxRowSetColumns, defaults.MaxRowSetRows, defaults.MaxBlendSides, defaults.MaxBlendSideRows, defaults.MaxBlendRows));

			var limits = Shaper(o =>
			{
				o.MaxRowSetColumns = 10;
				o.MaxRowSetRows = 20;
				o.MaxBlendSides = 0;
				o.MaxBlendSideRows = 30;
				o.MaxBlendRows = 40;
			}).WithContext(new BlendContext(Database.CreateContext(), [])).DescribeSource("Products").Limits;
			Assert.Equal((10, 20, 0, 30, 40),
				(limits.MaxRowSetColumns, limits.MaxRowSetRows, limits.MaxBlendSides, limits.MaxBlendSideRows, limits.MaxBlendRows));
		}

		[Fact]
		public async Task ValidateAsync_ChecksABlend_WithoutReadingItsSides()
		{
			var shaper = Bound(Shaper(o => o.MaxBlendSideRows = 1));

			await shaper.ValidateAsync(Bind(Request("""
				"columns": ["p.Category", "p.Stock - b.Budget"], "order": [{ "column": 1 }]
				""", Stock, Budget())));

			var top = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind(Request("""
				"columns": ["Stock"]
				""", Stock, Budget()))));
			Assert.Equal("columns[0]", top.Path);

			var extra = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind(Request("""
				"columns": ["b.Id"]
				""", """{ "as": "b", "dataSource": { "rowSet": "ids" }, "columns": { "Id": "Id" }, "note": "x" }"""))));
			Assert.Equal("dataSource.blend[0].note", extra.Path);

			var pair = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind(Request("""
				"columns": ["p.Stock"]
				""", Stock, """{ "as": "b", "on": [["p.Stock", "b.Budget"]], "dataSource": { "rowSet": "budgets" }, "columns": { "Budget": "Budget" } }"""))));
			Assert.Equal("dataSource.blend[1].on[0]", pair.Path);

			var side = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind(Request("""
				"columns": ["p.Stock"]
				""", """{ "as": "p", "dataSource": { "source": "Products" }, "groupBy": ["Category"], "columns": { "Category": "Category.Name", "Stock": "Sum(Nope)" } }"""))));
			Assert.Equal("dataSource.blend[0].columns.Stock", side.Path);
		}

		[Fact]
		public async Task ValidateAsync_StillChecksOtherDataSources()
		{
			var shaper = Bound();

			await shaper.ValidateAsync(Bind("""{ "dataSource": { "source": "Products" }, "columns": ["Name"] }"""));
			var unknown = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind("""{ "dataSource": { "source": "Nope" }, "columns": ["Name"] }""")));
			Assert.Equal("dataSource.source", unknown.Path);
		}

		[Fact]
		public async Task DescribeSourceAsync_ListsTheSidesAndTheirColumnsWithTypes()
		{
			var dataSource = Bind(Request("\"columns\": []", Stock, Budget())).DataSource!;
			var shaper = Bound();

			var all = await shaper.DescribeSourceAsync(dataSource);
			Assert.Equal(["p", "b"], all.Fields.Select(f => f.Name));
			Assert.Equal(JoinKind.Full, all.Fields[1].Join);
			Assert.Equal(["b.Category", "b.Budget"], all.Fields[1].Fields.Select(f => f.Selector));
			Assert.Equal(typeof(long?), all.Fields[0].Fields[1].MemberType);

			var side = await shaper.DescribeSourceAsync(dataSource, "p");
			Assert.Equal(["Category", "Stock"], side.Fields.Select(f => f.Name));

			var column = await shaper.DescribeSourceAsync(dataSource, "b.Budget");
			Assert.Equal(typeof(long?), column.ChainType);

			Assert.Equal("from", (await Assert.ThrowsAsync<QueryRequestException>(() => shaper.DescribeSourceAsync(dataSource, "b.Nope").AsTask())).Path);
		}

		[Fact]
		public async Task DescribeSourceAsync_OnARowSet_DescribesAnySelector()
		{
			var rowSet = new TableDataSource { RowSet = "budgets" };
			var shaper = Bound();

			var parsed = await shaper.DescribeSourceAsync(rowSet, "Budget|ParseInt()");
			Assert.Equal(("Budget|ParseInt()", typeof(int?)), (parsed.From, parsed.ChainType));
			Assert.Contains(FilterCondition.GreaterThan, parsed.Conditions);
			Assert.True(parsed.Sortable);

			var computed = await shaper.DescribeSourceAsync(rowSet, "Budget|ParseInt() * 2 > 10");
			Assert.Equal(typeof(bool), computed.ChainType);

			var column = await shaper.DescribeSourceAsync(rowSet, "Category");
			Assert.Equal(typeof(string), column.ChainType);
			Assert.Contains(column.Functions, f => f.Function.Name == "ParseDecimal");

			var unknown = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.DescribeSourceAsync(rowSet, "Nope|ParseInt()").AsTask());
			Assert.Equal(("from", "'Nope' isn't a column of the row set."), (unknown.Path, unknown.Detail));
		}

		[Fact]
		public async Task DescribeSourceAsync_OnABlend_DescribesAnySelectorOfTheTopLayer()
		{
			var blend = Bind(Request("\"columns\": []", Stock, Budget())).DataSource!;
			var shaper = Bound();

			var difference = await shaper.DescribeSourceAsync(blend, "p.Stock - b.Budget");
			Assert.Equal(("p.Stock - b.Budget", typeof(long?), "UnionRow"), (difference.From, difference.ChainType, difference.Root.Name));
			Assert.Contains(FilterCondition.GreaterThan, difference.Conditions);

			var parsed = await shaper.DescribeSourceAsync(blend, "p.Category|ParseInt()");
			Assert.Equal(typeof(int?), parsed.ChainType);

			var unknown = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.DescribeSourceAsync(blend, "b.Nope + 1").AsTask());
			Assert.Equal(("from", "The side 'b' has no column 'Nope'."), (unknown.Path, unknown.Detail));
			var bare = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.DescribeSourceAsync(blend, "Budget * 2").AsTask());
			Assert.Equal(("from", "'Budget' needs its side: write 'b.Budget'."), (bare.Path, bare.Detail));
		}

		[Fact]
		public async Task EachDescription_SaysWhatRowsItDescribes()
		{
			var shaper = Bound();
			var blend = Bind(Request("\"columns\": []", Stock, Budget())).DataSource!;
			var rowSet = new TableDataSource { RowSet = "budgets" };
			var union = Bind("""{ "dataSource": { "union": [{ "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } }] } }""").DataSource!;

			Assert.Equal(DataSourceKind.Source, (await shaper.DescribeSourceAsync(new TableDataSource { Source = "Products" })).Kind);
			Assert.Equal(DataSourceKind.Source, shaper.DescribeSource("Products", "Name", depth: 0).Kind);
			Assert.Equal(DataSourceKind.Union, (await shaper.DescribeSourceAsync(union, "Name", depth: 0)).Kind);
			Assert.Equal(DataSourceKind.RowSet, (await shaper.DescribeSourceAsync(rowSet)).Kind);
			Assert.Equal(DataSourceKind.RowSet, (await shaper.DescribeSourceAsync(rowSet, "Budget|ParseInt()", depth: 0)).Kind);
			Assert.Equal(DataSourceKind.Blend, (await shaper.DescribeSourceAsync(blend)).Kind);
			Assert.Equal(DataSourceKind.Blend, (await shaper.DescribeSourceAsync(blend, "p.Stock - b.Budget")).Kind);
			Assert.Equal("\"RowSet\"", JsonSerializer.Serialize(DataSourceKind.RowSet));
		}

		[Fact]
		public async Task DescribeSourceAsync_AtDepthZero_DescribesTheFieldAlone()
		{
			var blend = Bind(Request("\"columns\": []", Stock, Budget())).DataSource!;
			var rowSet = new TableDataSource { RowSet = "budgets" };
			var shaper = Bound();

			Assert.Empty((await shaper.DescribeSourceAsync(blend, "p", depth: 0)).Fields);
			Assert.Equal(typeof(long?), (await shaper.DescribeSourceAsync(blend, "b.Budget", depth: 0)).ChainType);
			Assert.Equal(typeof(string), (await shaper.DescribeSourceAsync(rowSet, "Budget", depth: 0)).ChainType);

			foreach (var (dataSource, depth) in new[] { (blend, 0), (rowSet, 0), (blend, -1), (rowSet, 6) })
			{
				var exception = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.DescribeSourceAsync(dataSource, depth: depth).AsTask());
				Assert.Equal("depth", exception.Path);
			}
		}

		[Theory]
		[InlineData("Sum($.p.Stock)", "Sum(p.Stock)")]
		[InlineData("Count($.b.Budget > 5)", "Count(b.Budget > 5)")]
		[InlineData("$root.p.Stock|Max()", "Max(p.Stock)")]
		[InlineData("$root|Where(p.Stock > 100)|p.Category|Max()", "Where(p.Stock > 100)|Max(p.Category)")]
		[InlineData("Select(p.Category)|Count(Length > 5)", "Count(p.Category|Length > 5)")]
		[InlineData("OrderBy(p.Stock)|First()|p.Category", "Where(p.Stock == 100)|Max(p.Category)")]
		[InlineData("OrderBy(p.Stock)|Last()|p.Stock", "Max(p.Stock)")]
		[InlineData("OrderBy(p.Stock)|ElementAt(1)|b.Budget", "Where(p.Stock == 200)|Max(b.Budget)")]
		public async Task OnAGroup_RootAndElementReferences_ReadTheSides(string written, string same)
		{
			async Task<object?[][]> Run(string column) => Rows(await Table(Request($$""" "groupBy": ["1"], "columns": ["{{column}}"] """, Stock, Budget("left"))));

			Assert.Equal(await Run(same), await Run(written));
		}

		[Theory]
		[InlineData("Where(p.Stock > 9999)|First()|p.Stock")]
		[InlineData("Where(p.Stock > 9999)|First()|b.Budget + 1")]
		[InlineData("ElementAt(99)|p.Category|Length")]
		public async Task ANameAfterFirst_WithNoSuchRow_IsNull(string column)
		{
			Assert.Null(Assert.Single(Rows(await Table(Request($$""" "groupBy": ["1"], "columns": ["{{column}}"] """, Stock, Budget("left")))))[1]);
			Assert.Null(Assert.Single(Rows(await Table(Request($$""" "groupBy": ["1"], "columns": ["{{column.Replace("b.Budget", "p.Stock", StringComparison.Ordinal)}}"] """, Stock))))[1]);
		}

		[Theory]
		[InlineData("First()")]
		[InlineData("OrderBy(p.Stock)|Last()")]
		[InlineData("If(Count() > 1, First())")]
		public async Task AWholeRow_IsNoColumn(string column)
		{
			foreach (var sides in new[] { new[] { Stock }, [Stock, Budget("left")] })
			{
				var error = await Rejected(Request($$""" "groupBy": ["1"], "columns": ["{{column}}"] """, sides));

				Assert.Equal("columns[0]", error.Path);
				Assert.Contains("it's a whole row", error.Detail, StringComparison.Ordinal);
			}
		}

		[Theory]
		[InlineData("Sum(p.Nope)", SelectorErrorCode.UnknownProperty)]
		[InlineData("Sum(Nope)", SelectorErrorCode.UnknownProperty)]
		[InlineData("Sum(Stock)", SelectorErrorCode.UnknownProperty)]
		[InlineData("Nope(p.Stock)", SelectorErrorCode.UnknownFunction)]
		public async Task AnError_HasTheSelectorsCode(string column, SelectorErrorCode code)
			=> Assert.Equal(code, (await Rejected(Request($$""" "groupBy": ["1"], "columns": ["{{column}}"] """, Stock, Budget("left")))).SelectorCode);

		[Fact]
		public async Task AMessage_NamesARowOfTheBlend()
		{
			var request = """ "groupBy": ["1"], "columns": ["Sum(Distinct()|Count())"] """;

			Assert.Contains("not a row of a side", (await Rejected(Request(request, Stock))).Detail, StringComparison.Ordinal);
			Assert.Contains("not a blended row", (await Rejected(Request(request, Stock, Budget("left")))).Detail, StringComparison.Ordinal);
		}

		[Fact]
		public async Task AnError_DoesntNameTheBlendsRowType()
			=> Assert.Contains("the blended row", (await Rejected(Request("""
				"groupBy": ["1"], "columns": ["First() == null"]
				""", Stock, Budget("left"), Budget("left").Replace("\"b\"", "\"c\"", StringComparison.Ordinal).Replace("b.Category", "c.Category", StringComparison.Ordinal)))).Detail, StringComparison.Ordinal);

		[Fact]
		public async Task AfterFirst_TheSidesAreOffered_AndNamedInErrors()
		{
			var shaper = Bound();
			var sides = Bind(Request("\"columns\": []", Stock, Budget("left"))).DataSource!;

			Assert.Equal(["p", "b"], (await shaper.CompleteAsync(sides, "First()|", grouped: true)).Members.Select(m => m.Text));
			var next = await shaper.CompleteAsync(sides, "First()|b.Bu", grouped: true);
			Assert.Equal(("First()|b", "Bu"), (next.Prefix, next.Partial));
			Assert.Contains("'First()|b.Budget.Nope'", (await Rejected(Request("""
				"groupBy": ["1"], "columns": ["First()|b.Budget.Nope"]
				""", Stock, Budget("left")))).Detail, StringComparison.Ordinal);
		}

		[Fact]
		public async Task OnARow_RootReadsTheSides_AndAWrongNameIsNamedAsTheClientWroteIt()
		{
			Assert.Equal([["Garden", 400L], ["Tools", 200L]], Rows(await Table(Request("""
				"columns": ["$root.p.Category", "p.Stock + $root.p.Stock"]
				""", Stock, Budget("left")))));
			Assert.Equal("The side 'b' has no column 'Nope'.", (await Rejected(Request("""
				"columns": ["$root.b.Nope"]
				""", Stock, Budget("left")))).Detail);
			Assert.Contains("'$root.b.Budget.Nope'", (await Rejected(Request("""
				"columns": ["$root.b.Budget.Nope"]
				""", Stock, Budget("left")))).Detail, StringComparison.Ordinal);
		}

		[Fact]
		public async Task CompleteAsync_AfterAReference_OffersTheSidesAndTheirColumns()
		{
			var shaper = Bound();
			var both = Bind(Request("\"columns\": []", Stock, Budget("left"))).DataSource!;
			var one = Bind(Request("\"columns\": []", Stock)).DataSource!;

			Assert.Equal(["p", "b"], (await shaper.CompleteAsync(both, "$root.")).Members.Select(m => m.Text));
			var columns = await shaper.CompleteAsync(both, "Sum($.b.Bu", grouped: true);
			Assert.Equal(("$.b", "Bu"), (columns.Prefix, columns.Partial));
			Assert.Equal(["Budget", "Category"], columns.Members.Select(m => m.Text).Order());
			Assert.Equal(["Budget", "Category"], (await shaper.CompleteAsync(both, "Where(p.Stock > 1)|b.", grouped: true)).Members.Select(m => m.Text).Order());
			// One side's row has no path of its own: its internal members stay out.
			Assert.Equal(["p"], (await shaper.CompleteAsync(one, "")).Members.Select(m => m.Text));
			Assert.Equal(["p"], (await shaper.CompleteAsync(one, "Sum($.", grouped: true)).Members.Select(m => m.Text));
		}

		[Fact]
		public async Task CompleteAsync_OffersTheAliases_ThenASidesColumns()
		{
			var dataSource = Bind(Request("\"columns\": []", Stock, Budget())).DataSource!;
			var shaper = Bound();

			var top = await shaper.CompleteAsync(dataSource, "");
			Assert.Equal(["b", "p"], top.Members.Select(m => m.Name).Order());

			var typing = await shaper.CompleteAsync(dataSource, "p.Stock - b");
			Assert.Equal("b", typing.Partial);
			Assert.Equal(["b", "p"], typing.Members.Select(m => m.Name).Order());

			var columns = await shaper.CompleteAsync(dataSource, "b.");
			Assert.Equal(["Budget", "Category"], columns.Members.Select(m => m.Name).Order());

			var partial = await shaper.CompleteAsync(dataSource, "Coalesce(b.Bu");
			Assert.Equal("Bu", partial.Partial);
			Assert.Equal(["Budget", "Category"], partial.Members.Select(m => m.Name).Order());

			var piped = await shaper.CompleteAsync(dataSource, "b.Budget|");
			Assert.Equal("b.Budget", piped.Prefix);
			Assert.NotEmpty(piped.Functions);

			var grouped = await shaper.CompleteWithInMemoryAsync(dataSource, "Sum(", grouped: true);
			Assert.Equal(["b", "p"], grouped.Members.Select(m => m.Name).Order());
		}

		// ---- in memory, the app's rules apply and the preset's don't (decision 099.2)

		private static readonly QueryPreset NegatedRound = new()
		{
			Policy = SelectorPolicy.All.RewriteBuiltIn("Round", _ => true, Expression.Negate).ExceptFunctions(f => f.Name == "Sign"),
		};

		[Fact]
		public async Task TheTopLayer_AppliesTheAppsFunctionRules()
		{
			var ex = await Rejected(Request("""
				"columns": ["b.Budget|Sign()"]
				""", Stock, Budget()), Shaper(o => o.SelectorPolicy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "Sign")));

			Assert.Equal("columns[0]", ex.Path);
			Assert.Contains("'Sign' isn't available", ex.Detail);
		}

		[Fact]
		public async Task TheTopLayer_RunsTheBuiltIns_NotThePresetsVersionsOrRules()
		{
			var page = await Table(Request("""
				"columns": ["b.Budget|Round()", "b.Budget|Sign()"], "order": [{ "column": 0 }]
				""", Stock, Budget()), Shaper(o => o.QueryPreset = NegatedRound, NegatedRound));

			Assert.Equal(["|", "5|1", "10|1", "50|1"], Rows(page).Select(r => $"{r[0]}|{r[1]}"));
		}

		[Fact]
		public async Task CompletingTheTopLayer_LeavesOutWhatTheAppHides()
		{
			var shaper = Bound(Shaper(o => o.SelectorPolicy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "Sign")));
			var dataSource = Bind(Request("\"columns\": []", Stock, Budget())).DataSource!;

			var completed = await shaper.CompleteAsync(dataSource, "b.Budget|S", grouped: false);

			Assert.DoesNotContain(completed.Functions, f => f.Function.Name == "Sign");
			Assert.Contains(completed.Functions, f => f.Function.Name == "Sqrt");
		}

		/// <summary>Finding R37: columns that read no row need no key here, as the rows are already in memory.</summary>
		[Theory]
		[InlineData("1", 1)]
		[InlineData("p.Stock / 0", null)]
		public async Task AColumnThatReadsNoRow_IsGivenForEveryRow(string column, object? value)
		{
			var page = await Table(Request($$"""
				"columns": ["{{column}}"]
				""", Stock, Budget()));

			Assert.Equal([value, value, value, value], Rows(page).Select(r => r[0]));
		}

		[Fact]
		public async Task NowAlone_IsOneValueForEveryRow()
		{
			var page = await Table(Request("""
				"columns": ["Now()"]
				""", Stock, Budget()));

			Assert.Equal(4, page.TotalCount);
			Assert.Single(Rows(page).Select(r => r[0]).Distinct());
		}

		[Fact]
		public async Task AWholeNumberThatOverflows_IsARequestError()
			=> Assert.Equal("columns[0]", (await Rejected(Request("""
				"columns": ["b.Budget * 9000000000000000000"]
				""", Stock, Budget()))).Path);
	}
}
