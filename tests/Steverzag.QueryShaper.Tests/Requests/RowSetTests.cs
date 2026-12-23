using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class SheetContext(Dictionary<string, RowSet> sets)
	{
		public Dictionary<string, RowSet> Sets { get; } = sets;
		public List<string> Asked { get; } = [];
	}

	public sealed class RowSetsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.Store((TestDbContext db) => db, new QueryPreset(), s => s
				.AddSource("Products", db => db.Products))
			.AddRowSets((SheetContext ctx, string key, CancellationToken _) =>
			{
				ctx.Asked.Add(key);
				return ValueTask.FromResult(key.StartsWith("hidden:", StringComparison.Ordinal) ? null : ctx.Sets.GetValueOrDefault(key));
			});
	}

	public sealed class TwoRowSetResolversConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddRowSets((SheetContext _, string _, CancellationToken _) => ValueTask.FromResult<RowSet?>(null))
			.AddRowSets((SheetContext _, string _, CancellationToken _) => ValueTask.FromResult<RowSet?>(null));
	}

	/// <summary>Decision 093.2–4: row sets, text rows the app hands over, read by key through the async entry points.</summary>
	public class RowSetTests
	{
		// spends:
		// | Month    | Region | Spend    |
		// | Jan 2026 | North  | 1,200.50 |
		// | Feb 2026 | South  | 980      |
		// | Mar 2026 | North  | n/a      |
		// | Apr 2026 |        | 2,000    |
		private static readonly RowSet Spends = new(["Month", "Region", "Spend"],
		[
			["Jan 2026", "North", "1,200.50"],
			["Feb 2026", "South", "980"],
			["Mar 2026", "North", "n/a"],
			["Apr 2026", null, "2,000"],
		]);

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<RowSetsConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static SheetContext Context(params (string Key, RowSet Set)[] sets)
			=> new(sets.Length == 0 ? new() { ["spends"] = Spends } : sets.ToDictionary(s => s.Key, s => s.Set));

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static Task<TablePage> Table(string json, SheetContext? context = null, IQueryShaper? shaper = null)
			=> (shaper ?? Shaper()).WithContext(context ?? Context()).TableAsync(Bind(json));

		private static Task<QueryRequestException> Rejected(string json, SheetContext? context = null, IQueryShaper? shaper = null)
			=> Assert.ThrowsAsync<QueryRequestException>(() => Table(json, context, shaper));

		private static object?[][] Rows(TablePage page) => [.. page.Rows];

		[Theory]
		[InlineData("Count($.Region == \"North\")", 2)]
		[InlineData("$root.Month|Count()", 4)]
		[InlineData("Where(Region == \"North\")|Month|Count()", 2)]
		[InlineData("Select(Month)|Count(Length == 8)", 4)]
		[InlineData("First()|Month", "Jan 2026")]
		[InlineData("Last()|Month", "Apr 2026")]
		[InlineData("Where(Region == \"West\")|First()|Month", null)]
		public async Task OnAGroup_RootAndElementReferences_ReadTheColumns(string column, object? expected)
		{
			var page = await Table($$"""{ "dataSource": { "rowSet": "spends" }, "groupBy": ["1"], "columns": [{{JsonSerializer.Serialize(column)}}] }""");

			Assert.Equal(expected, Assert.Single(Rows(page))[1]);
		}

		[Theory]
		[InlineData("""{ "dataSource": { "rowSet": "spends" }, "groupBy": ["Region"], "columns": ["First()"] }""", "columns[0]")]
		[InlineData("""{ "dataSource": { "rowSet": "spends" }, "columns": ["$root"] }""", "columns[0]")]
		[InlineData("""{ "dataSource": { "rowSet": "spends" }, "groupBy": ["$root"], "columns": ["Count()"] }""", "groupBy[0]")]
		[InlineData("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month"], "order": [{ "field": "$root" }] }""", "order[0].field")]
		[InlineData("""{ "dataSource": { "rowSet": "spends" }, "let": { "f": "First()" }, "columns": ["Month"] }""", "let.f")]
		public async Task AWholeRow_IsNoValue(string json, string path)
		{
			var error = await Rejected(json);

			Assert.Equal(path, error.Path);
			Assert.Contains("it's a whole row", error.Detail, StringComparison.Ordinal);
		}

		[Theory]
		[InlineData("Nope", SelectorErrorCode.UnknownProperty)]
		[InlineData("Nope(Month)", SelectorErrorCode.UnknownFunction)]
		public async Task AnError_HasTheSelectorsCode(string column, SelectorErrorCode code)
			=> Assert.Equal(code, (await Rejected($$"""{ "dataSource": { "rowSet": "spends" }, "columns": ["{{column}}"] }""")).SelectorCode);

		/// <summary>Two rows are the same when all their columns are, whatever their position.</summary>
		[Fact]
		public async Task Distinct_DropsRepeatedRows()
		{
			var rows = Context(("repeated", new RowSet(["Name", "N"], [["a", "1"], ["b", "1"], ["a", "1"], ["a", "2"], ["a", "1"], ["a", null]])));

			var table = await Table("""
				{ "dataSource": { "rowSet": "repeated" }, "groupBy": ["1"],
				  "columns": ["Count()", "Distinct()|Count()", "CountDistinct()", "Distinct()|Sum(N|ParseInt())", "Where(Name == \"a\")|Distinct()|Count()"] }
				""", rows);

			Assert.Equal([1, 6, 4, 4, 4, 3], Assert.Single(table.Rows).Select(Convert.ToInt32));
		}

		/// <summary>A blended row is the same as another when each side is, or both have no such side.</summary>
		[Fact]
		public async Task Distinct_DropsRepeatedRowsOfABlend()
		{
			var sets = Context(("names", new RowSet(["Name"], [["a"], ["a"], ["b"], ["c"], ["d"]])), ("tags", new RowSet(["Name", "Tag"], [["a", "x"], ["a", "x"], ["b", "y"], ["d", "x"], ["d", "z"]])));

			var table = await Table("""
				{ "dataSource": { "blend": [
				    { "as": "n", "dataSource": { "rowSet": "names" }, "columns": { "Name": "Name" } },
				    { "as": "t", "kind": "left", "dataSource": { "rowSet": "tags" }, "columns": { "Name": "Name", "Tag": "Tag" }, "on": [["n.Name", "t.Name"]] } ] },
				  "groupBy": ["1"], "columns": ["Count()", "Distinct()|Count()", "CountDistinct()", "Distinct()|Count(t.Tag == \"x\")"] }
				""", sets, Shaper(o => o.MaxBlendSides = 2));

			Assert.Equal([1, 8, 5, 5, 2], Assert.Single(table.Rows).Select(Convert.ToInt32));
		}

		[Fact]
		public async Task AMessage_NamesARowOfTheRowSet()
			=> Assert.Contains("not a row of the row set", (await Rejected("""{ "dataSource": { "rowSet": "spends" }, "groupBy": ["1"], "columns": ["Sum(Distinct()|Count())"] }""")).Detail, StringComparison.Ordinal);

		[Fact]
		public async Task AReference_IsCompletedWithTheColumns_AndReadsThemOnARow()
		{
			Assert.Equal([["North"], ["South"], ["North"], [null]], Rows(await Table("""{ "dataSource": { "rowSet": "spends" }, "columns": ["$root.Region"] }""")));
			Assert.Equal("'Nope' isn't a column of the row set.", (await Rejected("""{ "dataSource": { "rowSet": "spends" }, "columns": ["$root.Nope"] }""")).Detail);

			var next = await Shaper().WithContext(Context()).CompleteAsync(Bind("""{ "dataSource": { "rowSet": "spends" }, "columns": [] }""").DataSource!, "$root.Re");
			Assert.Equal(("$root", "Re"), (next.Prefix, next.Partial));
			Assert.Equal(["Month", "Region", "Spend"], next.Members.Select(m => m.Text));
		}

		[Fact]
		public async Task ARowSet_IsReadByKey_InTheAppsOrder_AsText()
		{
			var context = Context();
			var page = await Table("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month", "Spend"] }""", context);

			Assert.Equal([["Jan 2026", "1,200.50"], ["Feb 2026", "980"], ["Mar 2026", "n/a"], ["Apr 2026", "2,000"]], Rows(page));
			Assert.Equal(["Month", "Spend"], page.Columns.Select(c => c.Selector));
			Assert.All(page.Columns, c => Assert.Equal(typeof(string), c.Type));
			Assert.Equal(4, page.TotalCount);
			Assert.Equal(["spends"], context.Asked);
		}

		[Fact]
		public async Task AnOrderByField_UsesTheRowSetsColumns()
		{
			var page = await Table("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month"], "order": [{ "field": "Spend|ParseDecimal()", "direction": "Descending" }] }""");

			Assert.Equal([["Apr 2026"], ["Jan 2026"], ["Feb 2026"], ["Mar 2026"]], Rows(page));
		}

		[Fact]
		public async Task Paging_AndOrderingByAText()
		{
			var page = await Table("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month"], "order": [{ "column": 0, "direction": "Descending" }], "page": { "index": 2, "size": 2 } }""");

			Assert.Equal([["Feb 2026"], ["Apr 2026"]], Rows(page));
			Assert.Equal((4, 2), (page.TotalCount, page.TotalPages));
		}

		[Fact]
		public async Task TheParseFamily_WorksInFiltersOrdersAndColumns()
		{
			var page = await Table("""
				{ "dataSource": { "rowSet": "spends" },
				  "filters": [{ "field": "Spend|ParseDecimal()", "condition": "GreaterThan", "value": 900 }],
				  "columns": ["Month|ParseDate(\"MMM yyyy\")", "Spend|ParseDecimal()"],
				  "order": [{ "column": 1, "direction": "Descending" }] }
				""");

			Assert.Equal([[new DateOnly(2026, 4, 1), 2000m], [new DateOnly(2026, 1, 1), 1200.50m], [new DateOnly(2026, 2, 1), 980m]], Rows(page));
			Assert.Equal(typeof(decimal?), page.Columns[1].Type);
		}

		[Fact]
		public async Task GroupingAndAggregating_ParsedValues()
		{
			var page = await Table("""
				{ "dataSource": { "rowSet": "spends" }, "let": { "all": "Sum(Spend|ParseDecimal())" },
				  "groupBy": ["Region"], "columns": ["Sum(Spend|ParseDecimal())", "Count()", "Sum(Spend|ParseDecimal()) * 100 / :all"],
				  "having": [{ "field": "Sum(Spend|ParseDecimal())", "condition": "GreaterThan", "value": 0 }],
				  "order": [{ "column": 1, "direction": "Descending" }] }
				""");

			Assert.Equal(4, page.Columns.Count);
			Assert.Equal([[null, 2000m, 1], ["North", 1200.50m, 2], ["South", 980m, 1]], Rows(page).Select(r => r[..3]));
		}

		[Fact]
		public async Task Previous_WorksInColumns_ButNotInFilters()
		{
			var page = await Table("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month", "Spend|ParseDecimal()|Previous()"] }""");
			Assert.Equal([null, 1200.50m, 980m, null], Rows(page).Select(r => r[1]));

			var exception = await Rejected("""{ "dataSource": { "rowSet": "spends" }, "filters": [{ "field": "Spend|Previous()", "condition": "Equals", "value": "x" }], "columns": ["Month"] }""");
			Assert.Equal("filters[0].field", exception.Path);
			Assert.Contains("can only be used in a table's columns", exception.Detail);
		}

		[Fact]
		public async Task OrderingByAParsedColumn_IgnoresTheProvidersUnsortableTypes()
		{
			var shaper = Shaper(o => o.QueryPreset = new() { UnsortableTypes = new HashSet<Type> { typeof(decimal) } });
			var page = await Table("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Spend|ParseDecimal()"], "order": [{ "column": 0 }] }""", shaper: shaper);

			Assert.Equal([null, 980m, 1200.50m, 2000m], Rows(page).Select(r => r[0]));
		}

		[Fact]
		public async Task Search_CoversEveryColumn_IgnoringCase()
		{
			Assert.Equal([["Jan 2026"], ["Mar 2026"]], Rows(await Table("""{ "dataSource": { "rowSet": "spends" }, "search": "north", "columns": ["Month"] }""")));
			Assert.Equal([["Mar 2026"]], Rows(await Table("""{ "dataSource": { "rowSet": "spends" }, "search": " N/A ", "columns": ["Month"] }""")));
		}

		[Fact]
		public async Task AnUnknownColumn_IsA400_InTheClientsTerms()
		{
			var unknown = await Rejected("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month", "Amount"] }""");
			Assert.Equal("columns[1]", unknown.Path);
			Assert.Equal("'Amount' isn't a column of the row set.", unknown.Detail);

			var slot = await Rejected("""{ "dataSource": { "rowSet": "spends" }, "columns": ["S0"] }""");
			Assert.Equal("'S0' isn't a column of the row set.", slot.Detail);

			var index = await Rejected("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Index"] }""");
			Assert.Equal("'Index' isn't a column of the row set.", index.Detail);

			var typed = await Rejected("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Spend + 1"] }""");
			Assert.Equal("columns[0]", typed.Path);
			Assert.DoesNotContain("S2", typed.Detail);
			Assert.DoesNotContain("TextRow", typed.Detail);
		}

		[Fact]
		public async Task AMissingOrForbiddenRowSet_IsTheSame400()
		{
			var missing = await Rejected("""{ "dataSource": { "rowSet": "nope" }, "columns": ["Month"] }""");
			var hidden = await Rejected("""{ "dataSource": { "rowSet": "hidden:spends" }, "columns": ["Month"] }""");

			Assert.Equal(("dataSource.rowSet", "There's no row set 'nope'."), (missing.Path, missing.Detail));
			Assert.Equal(("dataSource.rowSet", "There's no row set 'hidden:spends'."), (hidden.Path, hidden.Detail));
		}

		[Fact]
		public async Task TooManyRows_IsA400_AndReadingStopsAtTheCapPlusOne()
		{
			var read = 0;
			IEnumerable<string?[]> Endless()
			{
				while (true)
				{
					read++;
					yield return ["x"];
				}
			}
			var context = Context(("big", new RowSet(["A"], Endless())));

			var exception = await Rejected("""{ "dataSource": { "rowSet": "big" }, "columns": ["A"] }""", context, Shaper(o => o.MaxRowSetRows = 3));

			Assert.Equal(("dataSource.rowSet", "The row set 'big' has more than 3 rows."), (exception.Path, exception.Detail));
			Assert.Equal(4, read);
		}

		[Fact]
		public async Task Text_IsOrderedOrdinally_WhateverTheServersCulture()
		{
			var context = Context(("words", new RowSet(["W"], [["b"], ["B"], ["a"], ["Á"], ["A"]])));
			var culture = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
				var plain = await Table("""{ "dataSource": { "rowSet": "words" }, "columns": ["W"], "order": [{ "column": 0 }] }""", context);
				var grouped = await Table("""{ "dataSource": { "rowSet": "words" }, "groupBy": ["W"], "columns": ["Count()"], "order": [{ "column": 0, "direction": "Descending" }] }""", context);

				Assert.Equal(["A", "B", "a", "b", "Á"], Rows(plain).Select(r => (string)r[0]!));
				Assert.Equal(["Á", "b", "a", "B", "A"], Rows(grouped).Select(r => (string)r[0]!));
			}
			finally
			{
				CultureInfo.CurrentCulture = culture;
			}
		}

		[Fact]
		public async Task TheCasts_WorkOnParsedValues()
		{
			var context = Context(("n", new RowSet(["A"], [["2.7"], ["-2.7"], ["12"]])));

			var page = await Table("""{ "dataSource": { "rowSet": "n" }, "columns": ["A|ParseDecimal()|ToInt()", "A|ParseDouble()|ToLong()", "A|ParseInt()|ToText()", "A|ParseInt()|ToDecimal()"] }""", context);

			Assert.Equal([[2, 2L, null, null], [-2, -2L, null, null], [12, 12L, "12", 12m]], Rows(page));
		}

		[Fact]
		public async Task AnOverflowingCast_IsA400_WhereItsWritten()
		{
			var context = Context(("n", new RowSet(["A"], [["1"], ["9000000000"]])));

			var column = await Rejected("""{ "dataSource": { "rowSet": "n" }, "columns": ["A", "A|ParseLong()|ToInt()"] }""", context);
			Assert.Equal(("columns[1]", "A value is out of the range of ToInt(): it doesn't fit in an int."), (column.Path, column.Detail));

			var key = await Rejected("""{ "dataSource": { "rowSet": "n" }, "groupBy": ["A|ParseLong()|ToInt()"], "columns": ["Count()"] }""", context);
			Assert.Equal("groupBy[0]", key.Path);

			var filter = await Rejected("""{ "dataSource": { "rowSet": "n" }, "filters": [{ "field": "A|ParseLong()|ToInt()", "condition": "GreaterThan", "value": 0 }], "columns": ["A"] }""", context);
			Assert.Equal("filters[0].field", filter.Path);

			var order = await Rejected("""{ "dataSource": { "rowSet": "n" }, "columns": ["A|ParseLong()|ToInt()"], "order": [{ "column": 0 }] }""", context);
			Assert.Equal("order[0].column", order.Path);
		}

		[Fact]
		public async Task TextComparisons_AndMinMax_AreOrdinal_WhateverTheServersCulture()
		{
			var softHyphenAb = (char)0xAD + "ab";
			var context = Context(("words", new RowSet(["W"], [["b"], ["B"], ["a"], [softHyphenAb]])));
			var culture = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
				var extremes = await Table("""{ "dataSource": { "rowSet": "words" }, "groupBy": ["W|IsNullOrEmpty()"], "columns": ["Min(W)", "Max(W)"] }""", context);
				var compared = await Table("""{ "dataSource": { "rowSet": "words" }, "filters": [{ "field": "Compare(W, \"a\")", "condition": "LessThan", "value": 0 }], "columns": ["W"] }""", context);
				var starts = await Table("""{ "dataSource": { "rowSet": "words" }, "filters": [{ "field": "W", "condition": "StartsWith", "value": "a" }], "columns": ["W"] }""", context);
				var index = await Table("""{ "dataSource": { "rowSet": "words" }, "filters": [{ "field": "W|IndexOf(\"a\")", "condition": "Equals", "value": 0 }], "columns": ["W"] }""", context);

				Assert.Equal([[false, "B", softHyphenAb]], Rows(extremes));
				Assert.Equal(["B"], Rows(compared).Select(r => (string)r[0]!));
				Assert.Equal(["a"], Rows(starts).Select(r => (string)r[0]!));
				Assert.Equal(["a"], Rows(index).Select(r => (string)r[0]!));
			}
			finally
			{
				CultureInfo.CurrentCulture = culture;
			}
		}

		[Theory]
		[InlineData("1st", "isn't a valid name")]
		[InlineData("a b", "isn't a valid name")]
		[InlineData("null", "isn't a valid name")]
		[InlineData("month", "two columns named 'month'")]
		public async Task ABadColumnName_IsTheAppsError(string name, string message)
		{
			var context = Context(("bad", new RowSet(["Month", name], [["a", "b"]])));

			var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Table("""{ "dataSource": { "rowSet": "bad" }, "columns": ["Month"] }""", context));

			Assert.Contains(message, exception.Message);
		}

		[Fact]
		public async Task ARowOfTheWrongWidth_OrTooManyColumns_IsTheAppsError()
		{
			var width = await Assert.ThrowsAsync<InvalidOperationException>(() =>
				Table("""{ "dataSource": { "rowSet": "bad" }, "columns": ["A"] }""", Context(("bad", new RowSet(["A", "B"], [["1", "2"], ["3"]])))));
			Assert.Contains("has 2 columns, and its row 1 has 1 values", width.Message);

			var wide = await Assert.ThrowsAsync<InvalidOperationException>(() =>
				Table("""{ "dataSource": { "rowSet": "bad" }, "columns": ["A"] }""", Context(("bad", new RowSet(["A", "B", "C"], []))), Shaper(o => o.MaxRowSetColumns = 2)));
			Assert.Contains("has 3 columns, and a row set can have at most 2", wide.Message);
		}

		[Fact]
		public async Task ARowSet_TakesNoOtherKind_NoJoin_AndIsNoUnionBranch()
		{
			var both = await Rejected("""{ "dataSource": { "rowSet": "spends", "source": "Products" }, "columns": ["Month"] }""");
			Assert.Equal("dataSource", both.Path);

			var join = await Rejected("""{ "dataSource": { "rowSet": "spends", "join": [{ "relation": "X", "as": "x" }] }, "columns": ["Month"] }""");
			Assert.Equal("dataSource.join", join.Path);

			var blank = await Rejected("""{ "dataSource": { "rowSet": " " }, "columns": ["Month"] }""");
			Assert.Equal("dataSource.rowSet", blank.Path);

			var branch = await Rejected("""{ "dataSource": { "union": [{ "dataSource": { "rowSet": "spends" }, "columns": { "M": "Month" } }] }, "columns": ["M"] }""");
			Assert.Equal("dataSource.union[0].dataSource.rowSet", branch.Path);
		}

		[Fact]
		public async Task CursorPaging_IsA400()
		{
			var exception = await Rejected("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month"], "page": { "after": "abc" } }""");

			Assert.Equal("page.after", exception.Path);
		}

		[Fact]
		public async Task CompleteAsync_OffersTheColumns_AndTheirMembersAndFunctions()
		{
			var shaper = Shaper().WithContext(Context());
			var dataSource = new TableDataSource { RowSet = "spends" };

			var top = await shaper.CompleteAsync(dataSource, "Sp");
			Assert.Equal("Sp", top.Partial);
			Assert.Equal(["Month", "Region", "Spend"], top.Members.Select(m => m.Name).Order());

			var piped = await shaper.CompleteAsync(dataSource, "Spend|");
			Assert.Equal("Spend", piped.Prefix);

			var grouped = await shaper.CompleteWithInMemoryAsync(dataSource, "Sum(", grouped: true);
			Assert.Contains("Spend", grouped.Members.Select(m => m.Name));
		}

		[Fact]
		public async Task DescribeSourceAsync_ListsTheColumnsAsText()
		{
			var shaper = Shaper().WithContext(Context());
			var dataSource = new TableDataSource { RowSet = "spends" };

			var description = await shaper.DescribeSourceAsync(dataSource);
			Assert.Equal(["Month", "Region", "Spend"], description.Fields.Select(f => f.Name));
			Assert.All(description.Fields, f => Assert.Equal(typeof(string), f.MemberType));
			Assert.True(description.Searchable);

			var column = await shaper.DescribeSourceAsync(dataSource, "Spend");
			Assert.Equal(typeof(string), column.ChainType);

			var unknown = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.DescribeSourceAsync(dataSource, "Amount").AsTask());
			Assert.Equal("from", unknown.Path);
		}

		[Fact]
		public async Task TheAsyncForms_StillServeOtherDataSources()
		{
			var shaper = Shaper().WithContext(Context());

			var description = await shaper.DescribeSourceAsync(new TableDataSource { Source = "Products" });

			Assert.Contains("Name", description.Fields.Select(f => f.Name));
		}

		[Fact]
		public async Task ValidateAsync_ChecksTheRequest_WithoutReadingTheRows()
		{
			IEnumerable<string?[]> Unreadable()
			{
				throw new InvalidOperationException("The rows were read.");
#pragma warning disable CS0162
				yield break;
#pragma warning restore CS0162
			}
			var shaper = Shaper().WithContext(Context(("sheet", new RowSet(["Month", "Spend"], Unreadable()))));

			await shaper.ValidateAsync(Bind("""{ "dataSource": { "rowSet": "sheet" }, "columns": ["Month", "Spend|ParseDecimal()"] }"""));

			var unknown = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind("""{ "dataSource": { "rowSet": "sheet" }, "columns": ["Amount"] }""")));
			Assert.Equal("columns[0]", unknown.Path);

			var page = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.ValidateAsync(Bind("""{ "dataSource": { "rowSet": "sheet" }, "columns": ["Month"], "page": { "size": 0 } }""")));
			Assert.Equal("page.size", page.Path);
		}

		/// <summary>Finding R34: past the end of a text there is nothing more to read, and a null argument gives null, as in a database.</summary>
		[Theory]
		[InlineData("A|Substring(0, 5)", "abcde", "ab", null)]
		[InlineData("A|Substring(3)", "defgh", "", null)]
		[InlineData("A|Substring(9, 2)", "", "", null)]
		[InlineData("A|Substring(N|ParseInt())", "bcdefgh", null, null)]
		[InlineData("A|Substring(0, 1 / 0)", null, null, null)]
		[InlineData("A|Replace(A|Substring(0, 0), \"x\")", "abcdefgh", "ab", null)]
		[InlineData("If(A|Contains(N) == true, \"y\", \"n\")", "n", "n", "n")]
		public async Task AText_IsReadAsADatabaseReadsIt(string column, string? first, string? second, string? third)
		{
			var context = Context(("t", new RowSet(["A", "N"], [["abcdefgh", "1"], ["ab", null], [null, "0"]])));

			var page = await Table($$"""{ "dataSource": { "rowSet": "t" }, "columns": [{{JsonSerializer.Serialize(column)}}] }""", context);

			Assert.Equal([first, second, third], page.Rows.Select(r => (string?)r[0]));
		}

		/// <summary>Finding R34: a value that can't be computed for one row is a 400 at the part that has it.</summary>
		[Theory]
		[InlineData("A|Substring(0, N|ParseInt())", "Substring()'s length can't be negative, and a row gives -1.")]
		[InlineData("A|Substring(N|ParseInt(), 1)", "Substring()'s start can't be negative, and a row gives -1.")]
		[InlineData("A|IndexOf(M)", "IndexOf() needs a text to look for, and a row gives null.")]
		[InlineData("DateTime(\"2000-01-01\")|AddYears(N|ParseInt() * 5000)", "A date is out of range: a date function (AddDays(), AddMonths(), …) gives a date its type can't hold.")]
		[InlineData("N|ParseDecimal() * 9999999999999999999999999999m * 10", "A value is out of range: a cast (ToInt(), ToLong()) or the arithmetic gives a number that doesn't fit its type.")]
		public async Task AValueOneRowCantGive_IsA400_AtItsPart(string selector, string detail)
		{
			var context = Context(("t", new RowSet(["A", "N", "M"], [["abc", "0", "a"], ["abc", "-1", null]])));
			var text = JsonSerializer.Serialize(selector);
			async Task<(string, string)> Error(string rest)
			{
				var ex = await Rejected($$"""{ "dataSource": { "rowSet": "t" }, {{rest}} }""", context);
				return (ex.Path, ex.Detail);
			}

			Assert.Equal(("columns[1]", detail), await Error($$""" "columns": ["A", {{text}}]"""));
			Assert.Equal(("groupBy[0]", detail), await Error($$""" "groupBy": [{{text}}], "columns": ["Count()"]"""));
			Assert.Equal(("order[0].field", detail), await Error($$""" "columns": ["A"], "order": [{ "field": {{text}} }]"""));
			Assert.Equal(("filters[0].field", detail), await Error($$""" "columns": ["A"], "filters": [{ "field": {{text}}, "condition": "IsNotEmpty" }]"""));
		}

		[Fact]
		public async Task ABlend_ReadsTextsAsADatabaseDoes_AndNamesThePartThatFails()
		{
			var context = Context(("t", new RowSet(["A"], [["abc"], ["a"]])));
			string Request(string column) => $$"""{ "dataSource": { "blend": [{ "as": "t", "dataSource": { "rowSet": "t" }, "columns": { "A": "A" } }] }, "columns": ["{{column}}"] }""";
			var shaper = Shaper(o => o.MaxBlendSides = 2);

			var page = await Table(Request("t.A|Substring(0, 2)"), context, shaper);
			var error = await Rejected(Request("t.A|Substring(0, 1 - t.A|Length)"), context, shaper);

			Assert.Equal(["ab", "a"], page.Rows.Select(r => r[0]));
			Assert.Equal(("columns[0]", "Substring()'s length can't be negative, and a row gives -2."), (error.Path, error.Detail));
		}

		/// <summary>Finding N32: over rows in memory, the clock is read once for the whole query, as a database reads it.</summary>
		[Theory]
		[InlineData("Now()")]
		[InlineData("UtcNow()")]
		[InlineData("Now()|AddDays(1)")]
		public async Task TheClock_IsReadOncePerQuery(string clock)
		{
			var context = Context(("big", new RowSet(["N"], [.. Enumerable.Range(0, 5000).Select(i => new[] { i.ToString(CultureInfo.InvariantCulture) })])));

			var groups = await Table($$"""{ "dataSource": { "rowSet": "big" }, "groupBy": ["{{clock}}"], "columns": ["Count()"] }""", context);
			var rows = await Table($$"""{ "dataSource": { "rowSet": "big" }, "columns": ["N", "{{clock}}"], "page": { "size": 100 } }""", context);
			var list = Shaper().Table(Enumerable.Range(0, 5000).Select(i => new Product { Id = i }).AsQueryable(), new TableRequest { GroupBy = [clock], Columns = ["Count()"] });

			Assert.Equal(5000, Assert.Single(groups.Rows)[1]);
			Assert.Single(rows.Rows.Select(r => r[1]).Distinct());
			Assert.Equal(5000, Assert.Single(list.Rows)[1]);
		}

		/// <summary>Finding N33: a value that reads no row names what was wrong, as one that reads the row does.</summary>
		[Theory]
		[InlineData("3000000000|ToInt()", "A value is out of the range of ToInt(): it doesn't fit in an int.")]
		[InlineData("2.5m|Round(50 + 49)", "The digits to round to must be from 0 to 28 for a decimal, not 99.")]
		public async Task AValueThatReadsNoRow_FailsWithThePreciseMessage(string column, string detail)
		{
			var ex = await Rejected($$"""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month", "{{column}}"] }""");

			Assert.Equal(("columns[1]", detail), (ex.Path, ex.Detail));
		}

		[Fact]
		public void ASecondResolver_Throws()
			=> Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddQueryShaper<TwoRowSetResolversConfiguration>());

		[Fact]
		public async Task TheAppsFunctionRules_Apply()
		{
			var ex = await Rejected("""{ "dataSource": { "rowSet": "spends" }, "columns": ["Month|ToUpper()"] }""",
				shaper: Shaper(o => o.SelectorPolicy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "ToUpper")));

			Assert.Equal("columns[0]", ex.Path);
			Assert.Contains("'ToUpper' isn't available", ex.Detail);
		}

		// N is 3 in row 1 and 1 in row 2, so only row 1 overflows.
		private const string Numbers = "\"dataSource\": { \"rowSet\": \"numbers\" }";

		private static readonly RowSet NumberRows = new(["N"], [["3"], ["1"]]);

		/// <summary>A whole number out of its type's range is a 400 at its part, as on a database, where C# wraps it around.</summary>
		[Theory]
		[InlineData("columns[0]", """ "columns": ["N|ParseInt() * 2000000000"] """)]
		[InlineData("columns[0]", """ "columns": ["N|ParseInt() + 2147483645"] """)]
		[InlineData("columns[0]", """ "columns": ["-2147483647 - N|ParseInt()"] """)]
		[InlineData("columns[0]", """ "columns": ["N|ParseLong() * 9000000000000000000"] """)]
		[InlineData("columns[0]", """ "columns": ["-((N|ParseInt()) - 3 - 2147483647 - 1)"] """)]
		[InlineData("columns[0]", """ "columns": ["2000000000 * 2"] """)]
		[InlineData("let.x", """ "let": { "x": "2000000000 * 2" }, "columns": ["N", ":x"] """)]
		[InlineData("filters[0].field", """ "columns": ["N"], "filters": [{ "field": "N|ParseInt() * 2000000000", "condition": "GreaterThan", "value": 0 }] """)]
		[InlineData("order[0].field", """ "columns": ["N"], "order": [{ "field": "N|ParseInt() * 2000000000" }] """)]
		[InlineData("groupBy[0]", """ "groupBy": ["N|ParseInt() * 2000000000"], "columns": ["Count()"] """)]
		[InlineData("columns[0]", """ "groupBy": ["N"], "columns": ["Sum(N|ParseInt() * 2000000000)"] """)]
		[InlineData("having[0].field", """ "groupBy": ["N"], "columns": ["Count()"], "having": [{ "field": "Max(N|ParseInt() * 2000000000)", "condition": "GreaterThan", "value": 0 }] """)]
		[InlineData("columns[1]", """ "let": { "x": "Sum(N|ParseInt() * 2000000000)" }, "columns": ["N", ":x"] """)]
		public async Task AWholeNumberThatOverflows_IsARequestError_AtItsPart(string path, string rest)
		{
			var ex = await Rejected($$"""{ {{Numbers}}, {{rest}} }""", Context(("numbers", NumberRows)));

			Assert.StartsWith(path, ex.Path);
			Assert.Contains("range", ex.Detail);
		}

		/// <summary>Finding R40: the path has the place of the part that fails, the one a wrong selector there would have.</summary>
		[Theory]
		[InlineData("filters[1].filters[1].field", """ "columns": ["N"], "filters": [{ "field": "N", "condition": "IsNotEmpty" }, { "filters": [{ "field": "N", "condition": "IsNotEmpty" }, { "field": "N|ParseInt() * 2000000000", "condition": "GreaterThan", "value": 0 }] }] """)]
		[InlineData("having[1].field", """ "groupBy": ["N"], "columns": ["Count()"], "having": [{ "field": "Count()", "condition": "GreaterThan", "value": 0 }, { "field": "Max(N|ParseInt() * 2000000000)", "condition": "GreaterThan", "value": 0 }] """)]
		[InlineData("groupBy[1]", """ "groupBy": ["N", "N|ParseInt() * 2000000000"], "columns": ["Count()"] """)]
		[InlineData("order[1].field", """ "columns": ["N"], "order": [{ "column": 0 }, { "field": "N|ParseInt() * 2000000000" }] """)]
		[InlineData("order[2].field", """ "columns": ["N", "1"], "order": [{ "column": 1 }, { "column": 0 }, { "field": "N|ParseInt() * 2000000000" }] """)]
		[InlineData("order[1].column", """ "columns": ["N", "N|ParseInt() * 2000000000"], "order": [{ "column": 0 }, { "column": 1 }] """)]
		[InlineData("order[1].field", """ "groupBy": ["N"], "columns": ["Count()"], "order": [{ "column": 1 }, { "field": "Max(N|ParseInt() * 2000000000)" }] """)]
		[InlineData("order[0].column", """ "groupBy": ["N"], "columns": ["Max(N|ParseInt() * 2000000000)"], "order": [{ "column": 1 }] """)]
		[InlineData("columns[2]", """ "columns": ["N", "N|Previous(1)", "N|ParseInt() * 2000000000"], "order": [{ "column": 0 }] """)]
		[InlineData("columns[1]", """ "columns": ["N", "(N|ParseInt())|Previous(1) + 2147483647"], "order": [{ "column": 0 }] """)]
		[InlineData("columns[0]", """ "groupBy": ["N"], "columns": ["Max(N|ParseInt() * 2000000000)", "Count()|Previous(1)"], "order": [{ "column": 0 }] """)]
		public async Task AValueOutOfRange_SaysWhichPart(string path, string rest)
		{
			var ex = await Rejected($$"""{ {{Numbers}}, {{rest}} }""", Context(("numbers", NumberRows)));

			Assert.Equal(path, ex.Path);
		}

		private const string Overflow = "A value is out of range: a cast (ToInt(), ToLong()) or the arithmetic gives a number that doesn't fit its type.";
		private const string Invalid = "A function got a value it can't take, such as the square root of a negative number, the logarithm of zero, or a negative length in Substring().";

		private static readonly RowSet RealRows = new(["N", "Bad"], [["-1", "NaN"], ["0", "Infinity"], ["1000", "1"]]);

		/// <summary>Finding N38: a real number computed from finite ones that is NaN or infinite is a 400 at its part, as on a database.</summary>
		[Theory]
		[InlineData("columns[1]", Invalid, """ "columns": ["N", "N|ParseDouble()|Sqrt()"] """)]
		[InlineData("columns[1]", Invalid, """ "columns": ["N", "N|ParseDecimal()|Sqrt()"] """)]
		[InlineData("columns[1]", Invalid, """ "columns": ["N", "N|ParseDouble()|Log()"] """)]
		[InlineData("columns[1]", Invalid, """ "columns": ["N", "N|ParseDouble()|Log10()"] """)]
		[InlineData("columns[1]", Invalid, """ "columns": ["N", "Pow(N|ParseDouble(), 0.5)"] """)]
		[InlineData("columns[1]", Invalid, """ "columns": ["N", "Pow(N|ParseDouble(), -1)"] """)]
		[InlineData("columns[1]", Invalid, """ "columns": ["N", "(N|ParseDouble() + 1001)|Asin()"] """)]
		[InlineData("columns[1]", "Exp() gives a number out of the range of a double.", """ "columns": ["N", "N|ParseDouble()|Exp()"] """)]
		[InlineData("columns[1]", "Pow() gives a number out of the range of a double.", """ "columns": ["N", "Pow(N|ParseDouble(), 400)"] """)]
		[InlineData("columns[1]", Overflow, """ "columns": ["N", "N|ParseDouble() * 1e308 * 10"] """)]
		[InlineData("columns[1]", Overflow, """ "columns": ["N", "N|ParseDouble() / 1e-308"] """)]
		[InlineData("columns[0]", Invalid, """ "columns": ["Sqrt(-1)"] """)]
		[InlineData("columns[0]", "Exp() gives a number out of the range of a double.", """ "columns": ["Exp(1000)"] """)]
		[InlineData("let.x", Invalid, """ "let": { "x": "Log(0)" }, "columns": ["N", ":x"] """)]
		[InlineData("filters[0].field", Invalid, """ "columns": ["N"], "filters": [{ "field": "N|ParseDouble()|Sqrt()", "condition": "GreaterThan", "value": 0 }] """)]
		[InlineData("groupBy[0]", "Exp() gives a number out of the range of a double.", """ "groupBy": ["N|ParseDouble()|Exp()"], "columns": ["Count()"] """)]
		[InlineData("columns[0]", "Sum() gives a number out of the range of a double.", """ "groupBy": ["1"], "columns": ["Sum(N|ParseDouble() * 0 + 1e308)"] """)]
		[InlineData("columns[0]", "Average() gives a number out of the range of a double.", """ "groupBy": ["1"], "columns": ["Average(N|ParseDouble() * 0 + 1e308)"] """)]
		public async Task ARealNumberThatIsNaNOrInfinite_IsARequestError_AtItsPart(string path, string detail, string rest)
		{
			var ex = await Rejected($$"""{ "dataSource": { "rowSet": "reals" }, {{rest}} }""", Context(("reals", RealRows)));

			Assert.Equal((path, detail), (ex.Path, ex.Detail));
		}

		[Fact]
		public async Task ANaNOrInfinityInTheData_IsReadAsItIs()
		{
			var page = await Table("""{ "dataSource": { "rowSet": "reals" }, "columns": ["Bad|ParseDouble()", "Bad|ParseDouble() * 2", "Bad|ParseDouble()|Sqrt()"] }""", Context(("reals", RealRows)));

			Assert.Equal([[double.NaN, double.NaN, double.NaN], [double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity], [1d, 2d, 1d]], Rows(page));
		}

		[Fact]
		public async Task AFiniteRealNumber_IsComputedAsBefore()
		{
			var page = await Table("""{ "dataSource": { "rowSet": "reals" }, "columns": ["N|ParseDouble()|Exp()", "(N|ParseDouble() + 1)|Sqrt()", "N|ParseDouble() / 0"], "filters": [{ "field": "N", "condition": "Equals", "value": "0" }] }""", Context(("reals", RealRows)));

			Assert.Equal([[1d, 1d, null]], Rows(page));
		}

		[Fact]
		public async Task AWholeNumberInRange_IsComputedAsBefore()
		{
			var page = await Table($$"""{ {{Numbers}}, "columns": ["N|ParseInt() * 700000000", "-(N|ParseInt())", "N|ParseLong() * 2000000000", "N|ParseInt() * 2000000000.0"] }""", Context(("numbers", NumberRows)));

			Assert.Equal([2_100_000_000, -3, 6_000_000_000L, 6_000_000_000d], Rows(page)[0]);
		}
	}
}
