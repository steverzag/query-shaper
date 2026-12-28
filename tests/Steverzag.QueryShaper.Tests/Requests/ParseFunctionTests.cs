using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class SheetLine
	{
		public int Id { get; set; }
		public string? Text { get; set; }
		public decimal Amount { get; set; }
		public DateTime Day { get; set; }
		public int? Count { get; set; }
	}

	public sealed class ParseFunctionsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<SheetLine>([new(nameof(SheetLine.Id))]);
	}

	/// <summary>Decision 093.7: the Parse family and <c>Format</c>, QueryShaper's in-memory conversions.</summary>
	public class ParseFunctionTests
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly IQueryShaper Shaper =
			new ServiceCollection().AddQueryShaper<ParseFunctionsConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TablePage Page(string json, params string?[] texts)
		{
			var lines = texts.Select((text, i) => new SheetLine { Id = i + 1, Text = text, Amount = 1234.5m, Day = new(2026, 3, 9), Count = i == 0 ? null : 7 });
			return Shaper.Table(lines.AsQueryable(), JsonSerializer.Deserialize<TableRequest>(json, Web)!);
		}

		private static object?[] Column(TablePage page, int column = 0) => [.. page.Rows.Select(row => row[column])];

		private static QueryRequestException Rejected(string json)
			=> Assert.Throws<QueryRequestException>(() => Page(json, "1"));

		[Fact]
		public void TheyAreConversions_AsTheCastsAre()
		{
			var afterText = Shaper.CompleteWithInMemory<SheetLine>("Text|").Functions;
			var afterAmount = Shaper.CompleteWithInMemory<SheetLine>("Amount|").Functions;

			foreach (var name in new[] { "ParseInt", "ParseLong", "ParseDecimal", "ParseDouble", "ParseDate" })
			{
				Assert.All(afterText.Where(f => f.Function.Name == name), f => Assert.Equal(PropertySelectors.FunctionCategory.Conversion, f.Function.Category));
				Assert.Contains(afterText, f => f.Function.Name == name);
			}
			Assert.Contains(afterAmount, f => f.Function.Name == "Format" && f.Function.Category == PropertySelectors.FunctionCategory.Conversion);
			Assert.Contains(afterAmount, f => f.Function.Name == "ToInt" && f.Function.Category == PropertySelectors.FunctionCategory.Conversion);
		}

		[Theory]
		[InlineData("2026-03-08T17:30:00+05:30", 12, DateTimeKind.Utc)]
		[InlineData("2026-03-08T04:00:00-08:00", 12, DateTimeKind.Utc)]
		[InlineData("2026-03-08T12:00:00Z", 12, DateTimeKind.Utc)]
		[InlineData("2026-03-08T12:00:00", 12, DateTimeKind.Unspecified)]
		public void ADateTimeLiteral_WithAnOffset_IsInUtc(string literal, int hour, DateTimeKind kind)
		{
			var request = $$"""{ "columns": ["DateTime(\"{{literal}}\")", "If(Id > 0, DateTime(\"{{literal}}\"), Day)|Hour"] }""";

			var row = Assert.Single(Page(request, "1").Rows);

			var date = Assert.IsType<DateTime>(row[0]);
			Assert.Equal((new DateTime(2026, 3, 8, 12, 0, 0), kind, hour), (date, date.Kind, (int)row[1]!));
		}

		[Fact]
		public void ParseInt_TrimsAndGivesNullForEmptyUnparsableOrNullText()
		{
			var page = Page("""{ "columns": ["Text|ParseInt()"] }""", " 42 ", "1,200", "", "  ", "n/a", null, "-7", "3.5");

			Assert.Equal([42, 1200, null, null, null, null, -7, null], Column(page));
			Assert.Equal(typeof(int?), page.Columns[0].Type);
		}

		[Fact]
		public void ParseLong_AndOverflowGivesNull()
		{
			var page = Page("""{ "columns": ["Text|ParseLong()", "Text|ParseInt()"] }""", "9000000000");

			Assert.Equal(9_000_000_000L, page.Rows[0][0]);
			Assert.Null(page.Rows[0][1]);
			Assert.Equal(typeof(long?), page.Columns[0].Type);
		}

		[Fact]
		public void ParseDecimal_IsInvariantByDefault_AndTakesACulture()
		{
			var page = Page("""{ "columns": ["Text|ParseDecimal()", "Text|ParseDecimal(\"es-ES\")"] }""", "1,234.50", "1.234,50");

			Assert.Equal([1234.50m, null], Column(page, 0));
			Assert.Equal([null, 1234.50m], Column(page, 1));
			Assert.Equal(typeof(decimal?), page.Columns[0].Type);
		}

		[Fact]
		public void ParseDouble()
		{
			var page = Page("""{ "columns": ["Text|ParseDouble()"] }""", "2.5", "1e3", "x");

			Assert.Equal([2.5d, 1000d, null], Column(page));
			Assert.Equal(typeof(double?), page.Columns[0].Type);
		}

		[Fact]
		public void ParseDate_WithAFormat_IsAnExactMatch()
		{
			var page = Page("""{ "columns": ["Text|ParseDate(\"MMM yyyy\")", "Text|ParseDate(\"MMM yyyy\", \"es-ES\")"] }""", "Jan 2026", "2026-01-01", "ene 2026");

			Assert.Equal([new DateOnly(2026, 1, 1), null, null], Column(page, 0));
			Assert.Equal([null, null, new DateOnly(2026, 1, 1)], Column(page, 1));
			Assert.Equal(typeof(DateOnly?), page.Columns[0].Type);
		}

		/// <summary>Whatever the server's time zone: one of the offsets would move the date on any of them.</summary>
		[Theory]
		[InlineData("2026-03-01T00:00:00+00:00")]
		[InlineData("2026-03-01T00:00:00Z")]
		[InlineData("2026-03-01T00:00:00+14:00")]
		[InlineData("2026-03-01T23:59:59-12:00")]
		[InlineData("2026-03-01T23:59:59")]
		public void ParseDate_KeepsTheDateAsWritten_WithAnOffset(string text)
		{
			var day = new DateOnly(2026, 3, 1);

			Assert.Equal(day, Page("""{ "columns": ["Text|ParseDate()"] }""", text).Rows[0][0]);
			Assert.Equal(day, Page("""{ "columns": ["Text|ParseDate(\"yyyy-MM-dd'T'HH:mm:ssK\")"] }""", text).Rows[0][0]);
		}

		/// <summary>The instant is out of a date's range, in UTC or in the server's time zone, whichever it is.</summary>
		[Theory]
		[InlineData("0001-01-01T00:00:00+05:00", 1, 1, 1)]
		[InlineData("0001-01-01T00:00:00+14:00", 1, 1, 1)]
		[InlineData("9999-12-31T23:59:59-05:00", 9999, 12, 31)]
		[InlineData("9999-12-31T23:59:59-14:00", 9999, 12, 31)]
		[InlineData("9999-12-31T23:59:59+00:00", 9999, 12, 31)]
		public void ParseDate_AtTheEndsOfTheCalendar_IsTheDateWritten(string text, int year, int month, int day)
		{
			Assert.Equal(new DateOnly(year, month, day), Page("""{ "columns": ["Text|ParseDate()"] }""", text).Rows[0][0]);
			Assert.Equal(new DateOnly(year, month, day), Page("""{ "columns": ["Text|ParseDate(\"yyyy-MM-dd'T'HH:mm:ssK\")"] }""", text).Rows[0][0]);
			Assert.Equal(new DateOnly(year, month, day), Page("""{ "columns": ["Text|ParseDate(\"yyyy-MM-dd'T'HH:mm:sszzz\")"] }""", text).Rows[0][0]);
		}

		[Theory]
		[InlineData("2026-02-30T10:00:00-05:00")]
		[InlineData("2026-02-30")]
		[InlineData("2026-01-01T10:00:00-15:00")]
		[InlineData("2026-01-01T25:00:00+02:00")]
		public void ParseDate_OfNoDate_IsNull(string text)
			=> Assert.Null(Page("""{ "columns": ["Text|ParseDate()"] }""", text).Rows[0][0]);

		[Fact]
		public void ParseDate_ReadsTheFirstAndTheLastDay_AndATimeAsToday()
		{
			var before = DateOnly.FromDateTime(DateTime.Now);
			var rows = Page("""{ "columns": ["Text|ParseDate()"] }""", "0001-01-01", "9999-12-31 23:59:59", "17:30").Rows;

			Assert.Equal(DateOnly.MinValue, rows[0][0]);
			Assert.Equal(DateOnly.MaxValue, rows[1][0]);
			Assert.InRange((DateOnly)rows[2][0]!, before, DateOnly.FromDateTime(DateTime.Now));
		}

		[Fact]
		public void ParseDate_WithoutAFormat_UsesTheCulturesParsing_AndDropsTheTime()
		{
			var page = Page("""{ "columns": ["Text|ParseDate()"] }""", "2026-03-09", "2026-03-09 17:30", "03/09/2026", "someday");

			Assert.Equal([new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 9), null], Column(page));
		}

		[Fact]
		public void Format_NumbersAndDates_WithAnOptionalCulture()
		{
			var page = Page("""{ "columns": ["Amount|Format(\"N2\")", "Amount|Format(\"N2\", \"es-ES\")", "Day|Format(\"MMM yyyy\")", "Count|Format(\"000\")"] }""", "a", "b");

			Assert.Equal(["1,234.50", "1,234.50"], Column(page, 0));
			Assert.Equal(["1.234,50", "1.234,50"], Column(page, 1));
			Assert.Equal(["Mar 2026", "Mar 2026"], Column(page, 2));
			Assert.Equal([null, "007"], Column(page, 3));
			Assert.Equal(typeof(string), page.Columns[0].Type);
		}

		[Fact]
		public void AParsedValue_ComposesWithOtherFunctions()
		{
			var page = Page("""{ "columns": ["Text|ParseDecimal() * 2"] }""", "1.5", "x");

			Assert.Equal([3.0m, null], Column(page));
		}

		[Fact]
		public void AnUnknownCulture_IsA400AtTheColumn()
		{
			var exception = Rejected("""{ "columns": ["Id", "Text|ParseDecimal(\"xx-nowhere\")"] }""");

			Assert.Equal("columns[1]", exception.Path);
			Assert.Contains("ParseDecimal doesn't know the culture 'xx-nowhere'", exception.Detail);
		}

		[Fact]
		public void ABadFormat_IsA400AtTheColumn()
		{
			var format = Rejected("""{ "columns": ["Amount|Format(\"Q\")"] }""");
			Assert.Equal("columns[0]", format.Path);
			Assert.Contains("'Q' isn't a format for", format.Detail);

			var empty = Rejected("""{ "columns": ["Text|ParseDate(\"\")"] }""");
			Assert.Contains("ParseDate needs a format", empty.Detail);
		}

		[Theory]
		[InlineData("q")]
		[InlineData("%")]
		[InlineData("x")]
		[InlineData("yyyy-MM-dd'")]
		public void ParseDate_WithAnInvalidFormat_IsA400AtTheColumn(string format)
		{
			var error = Rejected($$"""{ "columns": ["Id", "Text|ParseDate(\"{{format}}\")"] }""");

			Assert.Equal("columns[1]", error.Path);
			Assert.Contains($"'{format}' isn't a format for ParseDate", error.Detail);
		}

		[Fact]
		public void ParsingSomethingThatIsntText_IsA400()
		{
			var exception = Rejected("""{ "columns": ["Amount|ParseInt()"] }""");

			Assert.Equal("columns[0]", exception.Path);
		}

		[Fact]
		public void TheNames_AreReserved()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddQueryShaper<ParseTakerConfiguration>());

			Assert.Contains("'ParseInt' is QueryShaper's own in-memory function", exception.Message);
		}

		private sealed class ParseTakerConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
				=> builder.AddInMemoryFunction("ParseInt", InMemoryFunctionsConfiguration.MonthTable);
		}
	}
}
