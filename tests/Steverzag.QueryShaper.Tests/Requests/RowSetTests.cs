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
			Assert.Equal("groupBy", key.Path);

			var filter = await Rejected("""{ "dataSource": { "rowSet": "n" }, "filters": [{ "field": "A|ParseLong()|ToInt()", "condition": "GreaterThan", "value": 0 }], "columns": ["A"] }""", context);
			Assert.Equal("filters", filter.Path);

			var order = await Rejected("""{ "dataSource": { "rowSet": "n" }, "columns": ["A|ParseLong()|ToInt()"], "order": [{ "column": 0 }] }""", context);
			Assert.Equal("order", order.Path);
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
	}
}
