using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Registration;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Extensibility;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class Sale
	{
		public int Id { get; set; }
		public int Year { get; set; }
		public int Quarter { get; set; }
		public decimal Amount { get; set; }
		public decimal? Discount { get; set; }
		public DateTime Day { get; set; }
	}

	public sealed class InMemoryFunctionsConfiguration : QueryShaperConfiguration
	{
		public const string Month = "TestInMemoryMonth";

		// Day|TestInMemoryMonth("yyyy-MM"): DateTime.ToString(format, culture), which no provider translates.
		public static readonly IReadOnlyList<FunctionSignature> MonthTable =
		[
			new([ArgumentConstraint.StringLiteral], (_, _) => typeof(string), p => target => Expression.Call(target!,
				typeof(DateTime).GetMethod(nameof(DateTime.ToString), [typeof(string), typeof(IFormatProvider)])!,
				SelectorExpressions.ResolveArgument(target, p[0]), Expression.Constant(CultureInfo.InvariantCulture, typeof(IFormatProvider))))
			{
				Target = ArgumentConstraint.Of(typeof(DateTime)),
			},
		];

		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Sale>([new(nameof(Sale.Id))])
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))])
			.AddInMemoryFunction(Month, MonthTable);
	}

	public sealed class SaleRow
	{
		public decimal? Change { get; set; }
	}

	public sealed class InMemoryMapConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddMap<Sale, SaleRow>(m => m.ForMember(r => r.Change, "Amount|Previous()"));
	}

	/// <summary>
	/// Decisions 084 and 088.6–11: in-memory functions, <c>Previous(n)</c> and <c>Next(n)</c> in a table request's
	/// columns, computed after the rows are read, with the readers reading the rows around the page.
	/// </summary>
	public class InMemoryFunctionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// | Id | Year | Q | Amount | Discount | Day        |
		// | 1  | 2024 | 1 | 100    |          | 2024-02-15 |
		// | 2  | 2024 | 2 | 110    | 5        | 2024-05-15 |
		// | 3  | 2024 | 3 | 0      |          | 2024-08-15 |
		// | 4  | 2024 | 4 | 120    | 2        | 2024-11-15 |
		// | 5  | 2025 | 1 | 150    |          | 2025-02-15 |
		// | 6  | 2025 | 2 | 132    | 1        | 2025-05-15 |
		// | 7  | 2025 | 3 | 99     |          | 2025-08-15 |
		// | 8  | 2025 | 4 | 180    | 3        | 2025-11-15 |
		private static readonly Sale[] Sales =
		[
			new() { Id = 1, Year = 2024, Quarter = 1, Amount = 100, Day = new(2024, 2, 15) },
			new() { Id = 2, Year = 2024, Quarter = 2, Amount = 110, Discount = 5, Day = new(2024, 5, 15) },
			new() { Id = 3, Year = 2024, Quarter = 3, Amount = 0, Day = new(2024, 8, 15) },
			new() { Id = 4, Year = 2024, Quarter = 4, Amount = 120, Discount = 2, Day = new(2024, 11, 15) },
			new() { Id = 5, Year = 2025, Quarter = 1, Amount = 150, Day = new(2025, 2, 15) },
			new() { Id = 6, Year = 2025, Quarter = 2, Amount = 132, Discount = 1, Day = new(2025, 5, 15) },
			new() { Id = 7, Year = 2025, Quarter = 3, Amount = 99, Day = new(2025, 8, 15) },
			new() { Id = 8, Year = 2025, Quarter = 4, Amount = 180, Discount = 3, Day = new(2025, 11, 15) },
		];

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<InMemoryFunctionsConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static TablePage Page(string json, IQueryShaper? shaper = null)
			=> (shaper ?? Shaper()).Table(Sales.AsQueryable(), Bind(json));

		private static object?[] Column(TablePage page, int column) => [.. page.Rows.Select(row => row[column])];

		private static QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.Throws<QueryRequestException>(() => Page(json, shaper));

		[Fact]
		public void Previous_ReadsTheRowBefore_AndTheFirstRowGetsNull()
		{
			var page = Page("""{ "columns": ["Quarter", "Amount|Previous()"] }""");

			Assert.Equal([null, 100m, 110m, 0m, 120m, 150m, 132m, 99m], Column(page, 1));
			Assert.Equal(typeof(decimal?), page.Columns[1].Type);
			Assert.Equal(8, page.TotalCount);
		}

		[Fact]
		public void Next_AndAnOffset()
		{
			var page = Page("""{ "columns": ["Amount|Next()", "Amount|Previous(4)"] }""");

			Assert.Equal([110m, 0m, 120m, 150m, 132m, 99m, 180m, null], Column(page, 0));
			Assert.Equal([null, null, null, null, 100m, 110m, 0m, 120m], Column(page, 1));
		}

		[Fact]
		public void PercentChange_IsBuiltFromPrevious_AndADivisionByZeroGivesNull()
		{
			var page = Page("""{ "columns": ["((Amount - Amount|Previous()) / Amount|Previous() * 100)|Round(1)"] }""");

			Assert.Equal([null, 10m, -100m, null, 25m, -12m, -25m, 81.8m], Column(page, 0));
			Assert.Equal(typeof(decimal?), page.Columns[0].Type);
		}

		[Fact]
		public void APage_ReadsTheRowsAroundIt()
		{
			var middle = Page("""{ "columns": ["Id", "Amount|Previous()", "Amount|Next()"], "page": { "index": 2, "size": 3 } }""");
			var last = Page("""{ "columns": ["Id", "Amount|Previous()", "Amount|Next()"], "page": { "index": 3, "size": 3 } }""");

			Assert.Equal([[4, 0m, 150m], [5, 120m, 132m], [6, 150m, 99m]], middle.Rows);
			Assert.Equal([[7, 132m, 180m], [8, 99m, null]], last.Rows);
			Assert.Equal((3, 3, 8, 3), (last.PageIndex, last.PageSize, last.TotalCount, last.TotalPages));
		}

		[Fact]
		public void APageAfterTheLast_IsEmpty_WithTheRealCounts()
		{
			var page = Page("""{ "columns": ["Amount|Previous()"], "page": { "index": 9, "size": 3 } }""");

			Assert.Empty(page.Rows);
			Assert.Equal(8, page.TotalCount);
		}

		[Fact]
		public void Previous_OfANullableValue_StaysNull()
		{
			Assert.Equal([null, null, 5m, null, 2m, null, 1m, null], Column(Page("""{ "columns": ["Discount|Previous()"] }"""), 0));
		}

		[Fact]
		public void Grouped_PreviousGroup_InTheKeysOrder_WithoutAnOrder()
		{
			var page = Page("""{ "groupBy": ["Year"], "columns": ["Sum(Amount)", "Sum(Amount)|Previous()"] }""");

			Assert.Equal([[2024, 330m, null], [2025, 561m, 330m]], page.Rows);
		}

		[Fact]
		public void Grouped_TheSameQuarterLastYear()
		{
			var page = Page("""{ "groupBy": ["Year", "Quarter"], "columns": ["Sum(Amount)|Previous(4)"] }""");

			Assert.Equal([null, null, null, null, 100m, 110m, 0m, 120m], Column(page, 2));
		}

		[Fact]
		public void Grouped_TheRequestOrderDecidesWhatIsPrevious()
		{
			var page = Page("""{ "groupBy": ["Year"], "columns": ["Sum(Amount)|Previous()"], "order": [{ "column": 0, "direction": "Descending" }] }""");

			Assert.Equal([[2025, null], [2024, 561m]], page.Rows);
		}

		[Fact]
		public void APerRowFunction_RunsAfterReading_AndAPlainFunctionAfterItToo()
		{
			var page = Page("""{ "columns": ["Day|TestInMemoryMonth(\"yyyy-MM\")", "Day|TestInMemoryMonth(\"MMM\")|ToUpper()"], "page": { "size": 2 } }""");

			Assert.Equal([["2024-02", "FEB"], ["2024-05", "MAY"]], page.Rows);
		}

		[Fact]
		public void APerRowFunction_ThenPrevious()
		{
			var page = Page("""{ "columns": ["Day|TestInMemoryMonth(\"MM\")|Previous()"], "page": { "size": 3 } }""");

			Assert.Equal([null, "02", "05"], Column(page, 0));
		}

		[Fact]
		public void OrderingByAComputedColumn_IsRejected()
		{
			var exception = Rejected("""{ "columns": ["Id", "Amount|Previous()"], "order": [{ "column": 1 }] }""");

			Assert.Equal("order[0].column", exception.Path);
			Assert.Contains("is computed after the rows are read, so it can't be ordered", exception.Detail);
		}

		[Fact]
		public void InFilters_AndHaving_TheFunctionsCantBeUsed()
		{
			var filter = Rejected("""{ "filters": [{ "field": "Amount|Previous()", "condition": "GreaterThan", "value": 1 }], "columns": ["Id"] }""");
			var having = Rejected("""{ "groupBy": ["Year"], "columns": ["Count()"], "having": [{ "field": "Sum(Amount)|Previous()", "condition": "GreaterThan", "value": 1 }] }""");

			Assert.StartsWith("filters", filter.Path);
			Assert.StartsWith("having", having.Path);
			Assert.Contains("'Previous' can't be used here. It's computed after the rows are read, so it can only be used in a table's columns.", filter.Detail);
			Assert.Contains("'Previous' can't be used here. It's computed after the rows are read, so it can only be used in a table's columns.", having.Detail);
			Assert.DoesNotContain("Unknown function", filter.Detail);
			Assert.DoesNotContain("Unknown function", having.Detail);
		}

		[Fact]
		public void InAQueryRequestsOrder_TheFunctionsCantBeUsed()
		{
			var request = JsonSerializer.Deserialize<QueryRequest>("""{ "order": [{ "field": "Amount|Previous()" }] }""", Web)!;

			var exception = Assert.Throws<QueryRequestException>(() => Shaper().Page(Sales.AsQueryable(), request));

			Assert.Equal("order[0].field", exception.Path);
			Assert.Contains("'Previous' can't be used here. It's computed after the rows are read, so it can only be used in a table's columns.", exception.Detail);
			Assert.DoesNotContain("Unknown function", exception.Detail);
		}

		// PropertySelectors has its own Format since 1.2.0, which no database runs: only QueryShaper's can answer.
		[Theory]
		[InlineData("""{ "filters": [{ "field": "Quantity|Format(\"0000\")", "condition": "Equals", "value": "0100" }], "columns": ["Id"] }""", "filters")]
		[InlineData("""{ "groupBy": ["Quantity|Format(\"0000\")"], "columns": ["Count()"] }""", "groupBy")]
		[InlineData("""{ "groupBy": ["IsActive"], "columns": ["Count()"], "having": [{ "field": "Sum(Quantity)|Format(\"0000\")", "condition": "Equals", "value": "0100" }] }""", "having")]
		public void Format_WhereTheDatabaseRunsIt_IsA400(string json, string path)
		{
			using var context = Database.CreateContext();

			var exception = Assert.Throws<QueryRequestException>(() => Shaper().Table(context.Products, Bind(json)));

			Assert.StartsWith(path, exception.Path);
			Assert.Equal(SelectorErrorCode.FunctionNotAvailable, exception.SelectorCode);
			Assert.Contains("'Format'", exception.Detail);
		}

		[Fact]
		public void Format_IsCompletedOnlyInColumns_AndIsOnlyQueryShapers()
		{
			var shaper = Shaper();

			Assert.DoesNotContain(shaper.Complete<Sale>("Amount|").Functions, match => match.Function.Name == "Format");
			var matches = shaper.CompleteWithInMemory<Sale>("Amount|").Functions.Where(match => match.Function.Name == "Format").ToList();
			Assert.NotEmpty(matches);
			Assert.All(matches, match => Assert.Equal(QueryShaperFunctions.InMemory, match.Set));
		}

		[Fact]
		public void InAnAggregatesArgument_ItIsRejected()
		{
			var exception = Rejected("""{ "groupBy": ["Year"], "columns": ["Sum(Amount|Previous())"] }""");

			Assert.Equal("columns[0]", exception.Path);
			Assert.Contains("can't be used inside the argument", exception.Detail);
		}

		[Fact]
		public void TheOffset_IsCappedByTheOptions()
		{
			var exception = Rejected("""{ "columns": ["Amount|Previous(13)"] }""");
			Assert.Equal("columns[0]", exception.Path);
			Assert.Contains("reads a row 13 rows away, and a column can read at most 12 rows away", exception.Detail);

			var nested = Rejected("""{ "columns": ["Amount|Previous(7)|Previous(6)"] }""");
			Assert.Contains("reads a row 13 rows away", nested.Detail);

			var page = Page("""{ "columns": ["Amount|Previous(13)"] }""", Shaper(o => o.MaxNeighborOffset = 20));
			Assert.All(Column(page, 0), Assert.Null);
		}

		[Fact]
		public void TheOffset_CountsFromOne()
		{
			var exception = Rejected("""{ "columns": ["Amount|Previous(0)"] }""");

			Assert.Equal("columns[0]", exception.Path);
			Assert.Contains("Previous counts rows from 1", exception.Detail);
		}

		[Fact]
		public void TheRawRows_CannotBeRead_WhenAColumnIsComputed()
		{
			var computed = Shaper().QueryTable(Sales.AsQueryable(), Bind("""{ "columns": ["Amount|Previous()"] }"""));
			var plain = Shaper().QueryTable(Sales.AsQueryable(), Bind("""{ "columns": ["Amount"] }"""));

			var exception = Assert.Throws<NotSupportedException>(() => computed.Rows);
			Assert.Contains("Read it with Table, TableAsync or ForPage", exception.Message);
			Assert.Equal(8, plain.Rows.Count());
		}

		[Fact]
		public void ForPage_IsWhatAReaderUses()
		{
			var table = Shaper().QueryTable(Sales.AsQueryable(), Bind("""{ "columns": ["Id", "Amount|Previous()"] }"""));
			var read = table.ForPage(new PageRequest { Index = 2, Size = 2 });

			var rows = read.Rows.ToList();
			var page = read.ToPage(rows, read.Count.Count());

			Assert.Equal(3, rows.Count);
			Assert.Equal([[3, 110m], [4, 0m]], page.Rows);
		}

		// The count reads neither the order nor the row's values: in memory, Count() over them would sort every row and
		// compute every column.
		[Theory]
		[InlineData("""{ "columns": ["Id", "Amount * 2"], "order": [{ "column": 1 }] }""")]
		[InlineData("""{ "columns": ["Id", "Amount|Previous()"] }""")]
		[InlineData("""{ "groupBy": ["Id"], "columns": ["Amount|Sum()"], "order": [{ "column": 1, "direction": "Descending" }] }""")]
		public void ForPage_CountsWithoutTheOrderOrTheValues(string json)
		{
			var table = Shaper().QueryTable(Sales.AsQueryable(), Bind(json));
			var read = table.ForPage(new PageRequest { Index = 1, Size = 2 });

			var count = read.Count.Expression.ToString();
			Assert.DoesNotContain("OrderBy", count);
			Assert.DoesNotContain("new [] {", count);
			Assert.Equal(Sales.Length, read.Count.Count());
		}

		[Fact]
		public void CompleteWithInMemory_OffersThem_AndComplete_DoesNot()
		{
			var shaper = Shaper();
			var inMemory = SelectorRegistry.Set<IInMemoryFunctionSelector>();

			var withInMemory = shaper.CompleteWithInMemory<Sale>("Amount|");
			Assert.Contains(withInMemory.Functions, match => match.Function.Name == "Previous" && match.Set == inMemory);
			Assert.Contains(withInMemory.Functions, match => match.Function.Name == "Round" && match.Set is null);
			Assert.DoesNotContain(shaper.Complete<Sale>("Amount|").Functions, match => match.Function.Name == "Previous");

			var afterPrevious = shaper.CompleteWithInMemory<Sale>("Amount|Previous()|");
			Assert.Equal(typeof(decimal?), afterPrevious.ChainType);
		}

		[Fact]
		public void ADtoMapMember_UsingIt_FailsAtRegistration()
		{
			var exception = Assert.Throws<SelectorParseException>(() => new ServiceCollection().AddQueryShaper<InMemoryMapConfiguration>());

			Assert.Contains("'Previous' can't be used here. It's computed after the rows are read, so it can only be used in a table's columns.", exception.Message);
		}

		[Fact]
		public void PreviousAndNext_AreNotForAppsToRegister()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => InMemoryAppConfiguration.Register());

			Assert.Contains("is QueryShaper's own in-memory function", exception.Message);
		}

		[Fact]
		public void OnSqlite_TheDatabasePartsAreRead_AndTheRestComputed()
		{
			using var context = Database.CreateContext();
			var shaper = Shaper();

			var rows = shaper.Table(context.Products, Bind("""{ "columns": ["Name", "Quantity|Previous()", "Quantity / Quantity|Previous()"] }"""));
			var grouped = shaper.Table(context.Products, Bind("""{ "groupBy": ["Category.Name"], "columns": ["Sum(Quantity)", "Sum(Quantity)|Previous()"] }"""));

			Assert.Equal([["Hammer", null, null], ["Shovel", 100, 0], ["Wrench", 0, null], ["Rake", 50, 4]], rows.Rows);
			Assert.Equal([["Garden", 200, null], ["Tools", 150, 200]], grouped.Rows);
		}

		[Fact]
		public async Task OnSqlite_TableAsync_ComputesThemToo()
		{
			using var context = Database.CreateContext();

			var page = await Shaper().TableAsync(context.Products, Bind("""{ "columns": ["Name", "Quantity|Next()"], "page": { "index": 2, "size": 2 } }"""));

			Assert.Equal([["Wrench", 200], ["Rake", null]], page.Rows);
			Assert.Equal(4, page.TotalCount);
		}

		private static class InMemoryAppConfiguration
		{
			public static void Register() => new ServiceCollection().AddQueryShaper<PreviousTakerConfiguration>();
		}

		private sealed class PreviousTakerConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
				=> builder.AddInMemoryFunction("Previous", InMemoryFunctionsConfiguration.MonthTable);
		}
	}
}
