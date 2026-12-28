using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// The functions PropertySelectors 1.3.0 adds: on each database a filter, an order and a key either give what they give in memory,
	/// or the preset hides them, which is a 400 and no completion. Never a failure when the query runs, or other rows.
	/// </summary>
	public abstract class DateAndTextFunctionTests<TFixture>(TFixture fixture, string[] hidden) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private sealed class Configuration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<Moment>([new(nameof(Moment.Id))])
				.ConfigureDefaultOrder<Scalar>([new(nameof(Scalar.Id))]);
		}

		protected IQueryShaper Shaper { get; } = new ServiceCollection().AddQueryShaper<Configuration>(o => o.QueryPreset = fixture.Preset)
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		protected static ConditionNode IsTrue(string field) => new() { Field = field, Condition = FilterCondition.Equals, Value = true };

		protected async Task CheckEverywhere(string selector)
		{
			await Check(selector, new TableRequest { Columns = ["Id", selector] });
			await Check(selector, new TableRequest { Columns = ["Id"], Order = [new() { Field = selector }] });
			await Check(selector, new TableRequest { GroupBy = [selector], Columns = ["Count()"] });
			await Check(selector, new TableRequest { Columns = ["Id", ":v"], Let = new Dictionary<string, QueryVariable> { ["v"] = new() { Selector = $"Max({selector})" } } });
		}

		protected async Task Check(string selector, TableRequest request)
		{
			await using var context = fixture.CreateContext();

			if (hidden.Contains(selector))
			{
				var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper.TableAsync(context.Moments, request));
				Assert.Equal(SelectorErrorCode.FunctionNotAvailable, error.SelectorCode);
				return;
			}

			var expected = Shaper.Table(fixture.Rows.AsQueryable(), request).Rows;
			var rows = (await Shaper.TableAsync(context.Moments, request)).Rows;

			Assert.Equal(Text(expected), Text(rows));
		}

		// Sorted: where the nulls go is each database's.
		protected static IEnumerable<string> Text(IReadOnlyList<object?[]> rows) => rows.Select(r => JsonSerializer.Serialize(r)).Order(StringComparer.Ordinal);

		[Theory]
		[InlineData("At|ToTimeOnly()")]
		[InlineData("MaybeAt|ToTimeOnly()")]
		[InlineData("AtOffset|ToTimeOnly()")]
		[InlineData("MaybeAtOffset|ToTimeOnly()")]
		[InlineData("AtOffset|ToDateOnly()")]
		[InlineData("MaybeAtOffset|ToDateOnly()")]
		public async Task ADateOrATime_AsAColumn_AnOrderAndAKey(string selector)
		{
			await Check(selector, new TableRequest { Columns = ["Id", selector] });
			await Check(selector, new TableRequest { Columns = ["Id"], Order = [new() { Field = selector }] });
			await Check(selector, new TableRequest { GroupBy = [selector], Columns = ["Count()"] });
		}

		[Theory]
		[InlineData("At.Date|ToTimeOnly() == TimeOnly(\"00:00\")")]
		[InlineData("At|ToTimeOnly() > TimeOnly(\"10:00\")")]
		[InlineData("MaybeAt|ToTimeOnly() == null")]
		[InlineData("AtOffset|ToTimeOnly() < TimeOnly(\"10:00\")")]
		[InlineData("AtOffset|ToDateOnly() >= DateOnly(\"2026-01-01\")")]
		[InlineData("Duration > TimeSpan(\"01:30:00\")")]
		[InlineData("Duration <= TimeSpan(\"13:00:00\")")]
		[InlineData("MaybeDuration >= TimeSpan(\"01:30:00\")")]
		[InlineData("Duration < MaybeDuration")]
		[InlineData("AtOffset > DateTimeOffset(\"2026-01-01T00:00:00Z\")")]
		[InlineData("MaybeAtOffset <= DateTimeOffset(\"2026-01-01T00:00:00Z\")")]
		[InlineData("AtOffset >= MaybeAtOffset")]
		[InlineData("AtOffset|In(DateTimeOffset(\"2026-01-01T00:00:00Z\"))")]
		[InlineData("MaybeAtOffset == null")]
		[InlineData("Duration == TimeSpan(\"00:00:00\")")]
		[InlineData("MaybeDuration != TimeSpan(\"00:00:00\")")]
		[InlineData("Duration|In(TimeSpan(\"00:00:00\"), TimeSpan(\"06:07:08.500\"))")]
		public async Task ACondition(string selector)
			=> await Check(selector, new TableRequest { Columns = ["Id"], Filters = [IsTrue(selector)] });

		/// <summary>A row stored at another offset than the value's is in the list, and not outside it. SQLite compares the text, so its preset refuses both.</summary>
		[Theory]
		[InlineData(FilterCondition.In)]
		[InlineData(FilterCondition.NotIn)]
		public async Task AListOfDateTimeOffsets(FilterCondition condition)
		{
			await using var context = fixture.CreateContext();
			var values = new List<object> { fixture.Rows[0].AtOffset.UtcDateTime.ToString("O") };
			var request = new QueryRequest { Filters = [new ConditionNode { Field = "AtOffset", Condition = condition, Value = values }] };

			if (hidden.Contains("AtOffset|In()"))
			{
				Assert.Equal("filters[0].condition", Assert.Throws<QueryRequestException>(() => Shaper.Query(context.Moments, request)).Path);
				Assert.DoesNotContain("In", Shaper.Complete<Moment>("MaybeAtOffset|").Functions.Select(f => f.Function.Name));
				return;
			}

			Assert.Equal(condition == FilterCondition.In ? [1] : [2, 3, 4], Shaper.Query(context.Moments, request).Select(m => m.Id).ToList().Order());
		}

		/// <summary>SQLite stores a <see cref="DateTimeOffset"/> as text, so an equality misses rows. A null check doesn't.</summary>
		[Theory]
		[InlineData("columns[1]", "AtOffset == DateTimeOffset(\"2026-01-01T00:00:00Z\")")]
		[InlineData("columns[1]", "If(MaybeAtOffset != AtOffset, 1, 0)")]
		[InlineData("filters[0].field", "AtOffset != DateTimeOffset(\"2026-01-01T00:00:00Z\")")]
		[InlineData("filters[0].field", "Id > 0 && MaybeAtOffset == AtOffset")]
		[InlineData("filters[0].field", "AtOffset == :at")]
		[InlineData("order[0].field", "AtOffset == DateTimeOffset(\"2026-01-01T00:00:00Z\")")]
		[InlineData("groupBy[0]", "AtOffset == DateTimeOffset(\"2026-01-01T00:00:00Z\")")]
		[InlineData("having[0].field", "Count(AtOffset == DateTimeOffset(\"2026-01-01T00:00:00Z\")) > 0")]
		[InlineData("let.v", "Count(AtOffset == DateTimeOffset(\"2026-01-01T00:00:00Z\"))")]
		public async Task AnEqualityOfDateTimeOffsets(string path, string selector)
		{
			var request = new TableRequest { Columns = ["Id"], Let = new Dictionary<string, QueryVariable> { ["at"] = new() { Selector = "DateTimeOffset(\"2026-01-01T00:00:00Z\")" } } };
			request = path switch
			{
				"columns[1]" => request with { Columns = ["Id", selector] },
				"filters[0].field" => request with { Filters = [IsTrue(selector)] },
				"order[0].field" => request with { Order = [new() { Field = selector }] },
				"groupBy[0]" => request with { GroupBy = [selector], Columns = ["Count()"] },
				"having[0].field" => request with { GroupBy = ["Id"], Columns = ["Count()"], Having = [IsTrue(selector)] },
				_ => request with { Columns = ["Id", ":v"], Let = new Dictionary<string, QueryVariable> { ["v"] = new() { Selector = selector } } },
			};
			await using var context = fixture.CreateContext();
			var expected = Shaper.Table(fixture.Rows.AsQueryable(), request).Rows;

			if (fixture.Preset.UnsupportedConditions.Contains(new(typeof(DateTimeOffset), FilterCondition.Equals)))
			{
				var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper.TableAsync(context.Moments, request));
				Assert.Equal(path, error.Path);
				Assert.Equal(SelectorErrorCode.FunctionNotAvailable, error.SelectorCode);
				return;
			}

			Assert.Equal(Text(expected), Text((await Shaper.TableAsync(context.Moments, request)).Rows));
		}

		[Theory]
		[InlineData("MaybeAtOffset == null")]
		[InlineData("MaybeAtOffset != null && Id != 2")]
		[InlineData("null == MaybeAtOffset")]
		public async Task ANullCheck_AndOtherTypes_Run(string selector)
		{
			await Check(selector, new TableRequest { Columns = ["Id", selector], Filters = [IsTrue(selector)] });
			await Check(selector, new TableRequest { GroupBy = [selector], Columns = ["Count()"] });
		}

		[Fact]
		public async Task TheAppsOwnEquality_IsntTheRequests()
		{
			await using var context = fixture.CreateContext();
			var at = fixture.Rows[1].AtOffset;
			var request = new TableRequest
			{
				Let = new Dictionary<string, QueryVariable> { ["n"] = new() { Selector = "Count()", Over = VariableRows.All } },
				Columns = ["Id", ":n == 1"],
			};

			var table = await Shaper.TableAsync(context.Moments.Where(m => m.AtOffset == at), request);

			Assert.Equal([2, true], [.. Assert.Single(table.Rows).Select(v => v is long l ? l != 0 : v)]);
		}

		/// <summary>A <c>DateTime("…")</c> literal with an offset is its moment in UTC, as a filter's value is, and not the server's local time: demo finding Q2.</summary>
		[Theory]
		[InlineData("At == DateTime(\"{0}\")")]
		[InlineData("At >= DateTime(\"{0}\")")]
		[InlineData("At|DiffHours(DateTime(\"{0}\"))|Round(3)")]
		[InlineData("MaybeAt|Coalesce(DateTime(\"{0}\"))")]
		[InlineData("If(Id > 1, At, DateTime(\"{0}\")|AddHours(1))")]
		public async Task ADateTimeLiteral_WithAnOffset_IsReadInUtc(string selector)
		{
			await using var context = fixture.CreateContext();
			var instant = new DateTimeOffset(DateTime.SpecifyKind(fixture.Rows[1].At, DateTimeKind.Utc));
			var invariant = System.Globalization.CultureInfo.InvariantCulture;
			async Task<List<object?>> Column(string literal)
				=> [.. (await Shaper.TableAsync(context.Moments, new TableRequest { Columns = [selector.Replace("{0}", literal)], Order = [new TableOrder("Id")] })).Rows.Select(r => r[0])];

			var expected = await Column(instant.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", invariant));

			foreach (var offset in new[] { 5.5, -8, 0 })
				Assert.Equal(expected, await Column(instant.ToOffset(TimeSpan.FromHours(offset)).ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz", invariant)));
		}

		[Fact]
		public void Completion_OffersOnlyWhatRuns()
		{
			string[] Offered(string prefix) => [.. Shaper.Complete<Moment>(prefix).Functions.Select(f => f.Function.Name)];

			Assert.Equal(!hidden.Contains("At|ToTimeOnly()"), Offered("At|").Contains("ToTimeOnly"));
			Assert.Equal(!hidden.Contains("AtOffset|ToTimeOnly()"), Offered("MaybeAtOffset|").Contains("ToTimeOnly"));
			Assert.Equal(!hidden.Contains("AtOffset|ToDateOnly()"), Offered("AtOffset|").Contains("ToDateOnly"));
			Assert.Contains("ToDateOnly", Offered("At|"));
		}

		/// <summary>A date's day of the week is a number in a database, not a name.</summary>
		[Theory]
		[InlineData("At.DayOfWeek|ToText()")]
		[InlineData("MaybeAt.DayOfWeek|ToText()")]
		[InlineData("Day.DayOfWeek|ToText()")]
		public async Task TheNameOfADayOfTheWeek_IsARequestError(string selector)
		{
			await using var context = fixture.CreateContext();

			await Assert.ThrowsAsync<QueryRequestException>(() => Shaper.TableAsync(context.Moments, new TableRequest { Columns = ["Id", selector] }));
			await Assert.ThrowsAsync<QueryRequestException>(() => Shaper.TableAsync(context.Moments, new TableRequest { Columns = ["Id"], Order = [new() { Field = selector }] }));
		}

		[Theory]
		[InlineData("Level|ToText() == \"High\"")]
		[InlineData("Code|ToText() == \"abcdef01-2345-6789-abcd-ef0123456789\"")]
		[InlineData("Code|ToText()|Contains(\"cdef\")")]
		public async Task TheTextOfAnEnumOrAGuid_IsTheOneInMemory(string condition)
		{
			await using var context = fixture.CreateContext();
			await using var transaction = await context.Database.BeginTransactionAsync();
			var added = new Scalar { Id = 100, Code = Guid.Parse("abcdef01-2345-6789-abcd-ef0123456789"), Level = Level.High, Letter = 'z' };
			context.Scalars.Add(added);
			await context.SaveChangesAsync();
			var memory = fixture.Scalars.Append(added).AsQueryable();
			var request = new TableRequest { Columns = ["Id", "Level|ToText()", "Code|ToText()"], Filters = [IsTrue(condition)] };

			var expected = Shaper.Table(memory, request).Rows;

			Assert.Contains(expected, r => Equals(r[0], 100));
			Assert.Equal(Text(expected), Text((await Shaper.TableAsync(context.Scalars, request)).Rows));
		}
	}

	public sealed class SqliteDateAndTextFunctionTests(SqliteFixture fixture) : DateAndTextFunctionTests<SqliteFixture>(fixture,
	[
		"At|ToTimeOnly()", "MaybeAt|ToTimeOnly()", "AtOffset|ToTimeOnly()", "MaybeAtOffset|ToTimeOnly()", "AtOffset|ToDateOnly()", "MaybeAtOffset|ToDateOnly()",
		"At.Date|ToTimeOnly() == TimeOnly(\"00:00\")", "At|ToTimeOnly() > TimeOnly(\"10:00\")", "MaybeAt|ToTimeOnly() == null", "AtOffset|ToTimeOnly() < TimeOnly(\"10:00\")", "AtOffset|ToDateOnly() >= DateOnly(\"2026-01-01\")",
		"Duration > TimeSpan(\"01:30:00\")", "Duration <= TimeSpan(\"13:00:00\")", "MaybeDuration >= TimeSpan(\"01:30:00\")", "Duration < MaybeDuration",
		"AtOffset > DateTimeOffset(\"2026-01-01T00:00:00Z\")", "MaybeAtOffset <= DateTimeOffset(\"2026-01-01T00:00:00Z\")", "AtOffset >= MaybeAtOffset",
		"AtOffset|In()", "AtOffset|In(DateTimeOffset(\"2026-01-01T00:00:00Z\"))",
	]);

	public sealed class SqlServerDateAndTextFunctionTests(SqlServerFixture fixture) : DateAndTextFunctionTests<SqlServerFixture>(fixture, [])
	{
		private readonly SqlServerFixture _fixture = fixture;

		/// <summary><c>.Date</c> is a <c>date</c> in SQL, which has no time to read or to add to.</summary>
		[Theory]
		[InlineData("At.Date|ToTimeOnly()")]
		[InlineData("MaybeAt.Date|ToTimeOnly()")]
		[InlineData("AtOffset.Date|ToTimeOnly()")]
		[InlineData("MaybeAtOffset.Date|AddDays(1)|ToTimeOnly()")]
		[InlineData("AtOffset.Date|AddHours(30)")]
		[InlineData("MaybeAt.Date|AddMinutes(5)")]
		[InlineData("At.Date|AddSeconds(5)|ToTimeOnly()")]
		[InlineData("At.Date|AddMilliseconds(5)")]
		[InlineData("At.Date|DiffDays(DateTime(\"2026-01-01T06:00:00\"))")]
		[InlineData("AtOffset.Date|DiffHours(DateTime(\"2026-01-01T06:00:00\"))")]
		[InlineData("At.Date|DiffMinutes(DateTime(\"2026-01-01T06:00:00\"))")]
		[InlineData("At.Date|DiffSeconds(DateTime(\"2026-01-01T06:00:00\"))")]
		[InlineData("At.Date|DiffWeeks(DateTime(\"2026-01-01T06:00:00\"))")]
		[InlineData("DateTime(\"2026-01-01T06:00:00\")|DiffHours(At.Date)")]
		[InlineData("At|DiffSeconds(MaybeAt.Date)|Round(3)")]
		[InlineData("MaybeAt.Date|DiffMinutes(At)|Round(3)")]
		[InlineData("MaybeAt.Date|AddDays(1)|DiffDays(At.Date|AddDays(2))")]
		[InlineData("At.Date|DiffDays(MaybeAtOffset.Date)")]
		[InlineData("At.Date|DiffHours(AtOffset.Date)")]
		[InlineData("AtOffset.Date|DiffMonths(DateTime(\"2020-03-15T00:00:00\"))")]
		[InlineData("MaybeAt.Date|DiffYears(DateTime(\"2020-03-15T00:00:00\"))")]
		public async Task TheTimeOfADate_IsMidnight(string selector) => await CheckEverywhere(selector);

		/// <summary><c>Today()</c> is a <c>date</c> too: demo finding R77. Each result is the same on any day, since the server's clock isn't the test's.</summary>
		[Theory]
		[InlineData("Today()|AddHours(2)|DiffHours(Today())")]
		[InlineData("Today()|AddMinutes(Id)|ToTimeOnly()")]
		[InlineData("Today()|ToTimeOnly()")]
		[InlineData("Today()|AddDays(1)|AddSeconds(5)|DiffSeconds(Today())")]
		[InlineData("((At.Date|DiffDays(Today())) + (Today()|DiffDays(At.Date)))|Round(3)")]
		[InlineData("((At|DiffHours(Today())) - (At.Date|DiffHours(Today())) - (At|DiffHours(At.Date)))|Abs()|Round(3)")]
		[InlineData("((MaybeAt|DiffMinutes(Today()|AddDays(-7))) + (Today()|DiffMinutes(MaybeAt)))|Round(3)")]
		[InlineData("(Today()|AddDays(40)|DiffMonths(Today())) > 0")]
		[InlineData("(Now()|DiffDays(Today())) < 1")]
		[InlineData("If(Id > 1, Today(), Today()|AddDays(1))|DiffDays(Today())")]
		[InlineData("Today() < (Today()|AddHours(1))")]
		public async Task TheTimeOfToday_IsMidnight(string selector) => await CheckEverywhere(selector);

		/// <summary>EF Core writes some as <c>ISNULL</c>, which takes the type of its first value, a <c>date</c>: demo finding R80.</summary>
		[Theory]
		[InlineData("MaybeAtOffset.Date|Coalesce(AtOffset.Date|AddHours(2))")]
		[InlineData("MaybeAtOffset.Date|Coalesce(AtOffset.Date|AddMinutes(Id))|ToTimeOnly()")]
		[InlineData("MaybeAtOffset.Date|Coalesce(AtOffset.Date|AddHours(2))|AddHours(1)")]
		[InlineData("(MaybeAtOffset.Date|Coalesce(AtOffset.Date|AddHours(2))) == AtOffset.Date")]
		[InlineData("MaybeAtOffset.Date|AddDays(1)|Coalesce(AtOffset.Date|AddSeconds(5))")]
		[InlineData("MaybeAtOffset.Date|Coalesce(MaybeAtOffset.Date|Coalesce(AtOffset.Date|AddHours(2)))")]
		[InlineData("MaybeAtOffset.Date|Coalesce(MaybeAtOffset.Date)|Coalesce(AtOffset.Date|AddHours(2))")]
		[InlineData("MaybeAtOffset.Date|Coalesce(If(Id > 1, AtOffset.Date, AtOffset.Date|AddHours(2)))")]
		[InlineData("If(Id > 1, MaybeAtOffset.Date, MaybeAt.Date)|Coalesce(AtOffset.Date|AddHours(2))")]
		[InlineData("MaybeAtOffset.Date|Coalesce(AtOffset.Date|AddHours(2))|DiffHours(AtOffset.Date)|Round(3)")]
		[InlineData("MaybeAtOffset.Date|Coalesce(At)")]
		[InlineData("MaybeAt.Date|Coalesce(At.Date|AddHours(2))")]
		[InlineData("MaybeAtOffset.Date|Coalesce(Today()|AddHours(2))|DiffHours(MaybeAtOffset.Date|Coalesce(Today()))|Round(3)")]
		[InlineData("MaybeAtOffset.Date|Coalesce(AtOffset.Date)")]
		public async Task ATimeThatReplacesADate_IsKept(string selector) => await CheckEverywhere(selector);

		/// <summary>SQL Server would read the literal as a <c>date</c> beside <c>Today()</c>, without its time, and a variable's parameter beside either.</summary>
		[Fact]
		public async Task ATimeBesideToday_IsKept()
		{
			await using var context = _fixture.CreateContext();
			var day = (await context.Database.SqlQueryRaw<DateTime>("SELECT GETDATE() AS Value").ToListAsync())[0].ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
			foreach (var literal in new[] { $"DateTime(\"{day}T10:00:00\")", ":x" })
			{
				var request = new TableRequest
				{
					Let = new Dictionary<string, QueryVariable> { ["x"] = $"DateTime(\"{day}T10:00:00\")" },
					Columns = [$"Today() < {literal}", $"Today() == {literal}", $"Today()|In({literal})", $"If(Id < 0, Today(), {literal})"],
				};
				Assert.All((await Shaper.TableAsync(context.Moments, request)).Rows, r => Assert.Equal($"[true,false,false,\"{day}T10:00:00\"]", JsonSerializer.Serialize(r)));
			}
		}

		[Theory]
		[MemberData(nameof(LiteralsBesideADate))]
		public async Task AVariablesLiteralBesideADate_KeepsItsTime(string selector)
		{
			var day = _fixture.Rows[1].At.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
			var variables = new Dictionary<string, QueryVariable> { ["t"] = $"DateTime(\"{day}T10:00:00\")", ["d"] = $"DateTime(\"{day}\")" };
			var named = selector.Replace("{0}", "At.Date").Replace("DateTime(\"{1}\")", ":t").Replace("DateTime(\"{2}\")", ":d");
			await Check(named, new TableRequest { Let = variables, Columns = ["Id", named] });
			await Check(named, new TableRequest { Let = variables, Columns = ["Id"], Order = [new() { Field = named }] });
		}

		public static readonly TheoryData<string> LiteralsBesideADate =
		[
			"{0} < DateTime(\"{1}\")", "{0} == DateTime(\"{1}\")", "{0} >= DateTime(\"{1}\")", "DateTime(\"{1}\") > {0}", "{0}|In(DateTime(\"{1}\"), DateTime(\"2020-01-01\"))",
			"({0}|AddDays(0)) < DateTime(\"{1}\")", "{0} < (DateTime(\"{1}\")|AddDays(0))",
			"{0} < (DateTime(\"{2}\")|AddHours(2))", "{0} < (DateTime(\"{2}\")|AddHours(0.5))", "({0}|AddHours(1)) < (DateTime(\"{2}\")|AddHours(1.5))",
			"If(Id % 2 == 0, {0}, DateTime(\"{1}\")|AddHours(1.5))", "MaybeAt.Date|Coalesce(DateTime(\"{2}\")|AddDays(0.5)|AddMinutes(0.5))", "If(Id % 2 == 0, {0}, DateTime(\"{2}\")|AddHours(1.5))|ToTimeOnly()",
			"{0} < (DateTime(\"{2}\")|AddHours(Id))", "(DateTime(\"{2}\")|AddMinutes(5)) > {0}", "{0}|In(DateTime(\"{2}\")|AddSeconds(1), DateTime(\"2020-01-01\"))", "If(Id % 2 == 0, {0}, DateTime(\"{2}\")|AddHours(2))", "{0} == DateTime(\"{2}\")", "If(Id % 2 == 0, {0}, DateTime(\"{1}\"))", "If(Id % 2 == 0, DateTime(\"{1}\"), {0})",
			"If(Id % 2 == 0, {0}, DateTime(\"{1}\")) < DateTime(\"{1}\")", "MaybeAt.Date|Coalesce(DateTime(\"{1}\"))", "MaybeAt.Date < DateTime(\"{1}\")", "{0}|DiffDays(DateTime(\"{1}\"))|Round(3)",
		];

		/// <summary>SQL Server reads the literal, which is text, as a <c>date</c>: demo finding R66.</summary>
		[Theory]
		[MemberData(nameof(LiteralsBesideADate))]
		public async Task ALiteralBesideADate_KeepsItsTime(string selector)
		{
			foreach (var date in new[] { "At.Date", "AtOffset.Date" })
			foreach (var time in new[] { "10:00:00", "23:59:59.9999999" })
			{
				var day = _fixture.Rows[1].At.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
				await CheckEverywhere(selector.Replace("{0}", date).Replace("{1}", $"{day}T{time}").Replace("{2}", day));
			}
		}

		/// <summary>EF Core gives a literal that DATEADD starts from the type <c>datetime</c>, which has no offset, rounds the milliseconds and starts in 1753: demo finding R68.</summary>
		[Theory]
		[InlineData("AtOffset|DiffSeconds(DateTimeOffset(\"2026-01-01T10:00:00Z\")|AddMilliseconds(5))|Round(4)")]
		[InlineData("MaybeAtOffset|DiffSeconds(DateTimeOffset(\"2026-01-01T10:00:00.123Z\")|AddHours(1.5)|AddMonths(1))|Round(4)")]
		[InlineData("At|DiffSeconds(DateTime(\"2026-01-01T10:00:00.123\")|AddSeconds(1))|Round(4)")]
		[InlineData("At.Date|DiffDays(DateTime(\"1700-01-01T00:00:00\")|AddDays(1))|Round(3)")]
		[InlineData("At|DiffSeconds(If(1 == 1, DateTime(\"2026-01-01T10:00:00.123\"), DateTime(\"2020-01-01\")))|Round(4)")]
		[InlineData("At|DiffSeconds(DateTime(\"2026-01-01T10:00:00.123\")|AddDays(Id))|Round(4)")]
		[InlineData("AtOffset|DiffHours(DateTimeOffset(\"2026-01-01T10:00:00+05:30\"))|Round(3)")]
		[InlineData("AtOffset|DiffDays(DateTimeOffset(\"2026-01-01T10:00:00-08:00\"))|Round(3)")]
		[InlineData("AtOffset|DiffMinutes(DateTimeOffset(\"2026-01-01T10:00:00+00:15\"))|Round(3)")]
		[InlineData("MaybeAtOffset|DiffHours(DateTimeOffset(\"2026-01-01T10:00:00+05:30\"))|Round(3)")]
		[InlineData("MaybeAtOffset|DiffHours(DateTimeOffset(\"2026-01-01T10:00:00+05:30\")|AddHours(2))|Round(3)")]
		[InlineData("DateTimeOffset(\"2026-01-01T10:00:00+05:30\")|DiffHours(AtOffset)|Round(3)")]
		[InlineData("AtOffset|DiffHours(If(Id > 1, DateTimeOffset(\"2026-01-01T10:00:00+05:30\"), AtOffset))|Round(3)")]
		[InlineData("AtOffset|DiffHours(If(Id > 1, DateTimeOffset(\"2026-01-01T10:00:00+05:30\"), DateTimeOffset(\"2026-01-01T10:00:00Z\")))|Round(3)")]
		[InlineData("AtOffset|DiffHours(MaybeAtOffset|Coalesce(DateTimeOffset(\"2026-01-01T10:00:00+05:30\")))|Round(3)")]
		[InlineData("AtOffset|DiffMonths(DateTimeOffset(\"2020-01-01T10:00:00+05:30\"))")]
		[InlineData("AtOffset|DiffSeconds(DateTimeOffset(\"2026-01-01T10:00:00.123Z\"))|Round(4)")]
		[InlineData("At|DiffSeconds(DateTime(\"2026-01-01T10:00:00.123\"))|Round(4)")]
		[InlineData("At|DiffDays(DateTime(\"1700-01-01T00:00:00\"))|Round(3)")]
		public async Task ADifferenceFromALiteral_KeepsItsOffsetAndItsTime(string selector) => await CheckEverywhere(selector);

		/// <summary>EF Core takes two constants of one instant as equal, and gives the second the first one's query: demo finding R70.</summary>
		[Theory]
		[InlineData("If(Id < 0, AtOffset, DateTimeOffset(\"{0}\"))")]
		[InlineData("MaybeAtOffset|Coalesce(DateTimeOffset(\"{0}\"))")]
		[InlineData("If(Id < 0, AtOffset, DateTimeOffset(\"{0}\"))|Hour")]
		[InlineData("If(Id < 0, AtOffset, DateTimeOffset(\"{0}\")|AddHours(1))")]
		[InlineData("AtOffset|DiffHours(DateTimeOffset(\"{0}\"))|Round(3)")]
		[InlineData("AtOffset >= DateTimeOffset(\"{0}\")")]
		[InlineData("AtOffset|In(DateTimeOffset(\"{0}\"), DateTimeOffset(\"2020-01-01T00:00:00Z\"))")]
		public async Task LiteralsOfOneInstant_KeepTheirOffset(string selector)
		{
			foreach (var literal in new[] { "2026-02-13T10:00:00+05:30", "2026-02-13T04:30:00Z", "2026-02-12T20:30:00-08:00", "2026-02-13T10:00:00+05:30" })
				await CheckEverywhere(selector.Replace("{0}", literal));
		}

		/// <summary>The literal is a parameter, and SQL Server groups by an expression only when its copies are the same one.</summary>
		[Theory]
		[InlineData("If(Id % 2 == 0, AtOffset, DateTimeOffset(\"2026-02-13T10:00:00+05:30\"))")]
		[InlineData("AtOffset|DiffDays(DateTimeOffset(\"2026-02-13T10:00:00+05:30\"))|Round(3)")]
		[InlineData("At|DiffDays(DateTime(\"2026-02-13T10:00:00\"))|Round(3)")]
		public async Task AKeyWithALiteral_CanBeRepeated(string key)
		{
			await using var context = _fixture.CreateContext();
			foreach (var request in new TableRequest[]
			{
				new() { GroupBy = [key], Columns = ["Count()"], Order = [new TableOrder("Min(Id)")] },
				new() { GroupBy = [key], Columns = [$"Max({key})", "Count()"], Having = [new ConditionNode { Field = $"Max({key}) == Min({key})", Condition = FilterCondition.Equals, Value = true }], Order = [new TableOrder($"Max({key})")] },
				new() { GroupBy = ["Id"], Let = new Dictionary<string, QueryVariable> { ["x"] = $"Min({key})" }, Columns = [":x"], Order = [new TableOrder(":x"), new TableOrder("Min(Id)")] },
				new() { Columns = ["Id", "DateTimeOffset(\"2026-02-13T10:00:00+05:30\")", "DateTimeOffset(\"2026-02-13T10:00:00+05:30\")|AddHours(1)"], Order = [new TableOrder("Id")] },
			})
				Assert.Equal(Text(Shaper.Table(_fixture.Rows.AsQueryable(), request).Rows), Text((await Shaper.TableAsync(context.Moments, request)).Rows));
		}

		[Fact]
		public async Task AGroupsDate_BesideALiteral_KeepsTheTime()
		{
			await using var context = _fixture.CreateContext();
			var day = _fixture.Rows[1].At.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
			var condition = $"Max(At.Date) < DateTime(\"{day}T10:00:00\")";
			var request = new TableRequest
			{
				Let = new Dictionary<string, QueryVariable> { ["x"] = "Min(At.Date)" },
				GroupBy = ["Id"],
				Columns = [condition, $":x < DateTime(\"{day}T10:00:00\")"],
				Having = [new ConditionNode { Field = condition, Condition = FilterCondition.Equals, Value = true }],
				Order = [new TableOrder("Id")],
			};
			Assert.Equal(Text(Shaper.Table(_fixture.Rows.AsQueryable(), request).Rows), Text((await Shaper.TableAsync(context.Moments, request)).Rows));
		}

		/// <summary>The union's column would be a <c>date</c>, and a function on it can't see it was a <c>.Date</c>.</summary>
		[Theory]
		[InlineData("D|ToTimeOnly()")]
		[InlineData("D|AddHours(5)")]
		[InlineData("D|AddMinutes(5)|ToTimeOnly()")]
		[InlineData("D|DiffMonths(DateTime(\"2020-03-15T00:00:00\"))")]
		[InlineData("D|DiffHours(E)|Round(3)")]
		[InlineData("D|AddDays(1)")]
		[InlineData("D")]
		public async Task ADate_InAUnionsColumn_HasATime(string selector)
		{
			await using var context = _fixture.CreateContext();
			UnionBranch Branch(string date) => new() { DataSource = new() { Source = "Moments" }, Columns = new Dictionary<string, string?> { ["N"] = "Id", ["D"] = date, ["E"] = "MaybeAt.Date" } };
			var source = new TableDataSource { Union = [Branch("AtOffset.Date"), Branch("MaybeAtOffset.Date|AddDays(1)"), Branch("At.Date")] };

			foreach (var request in new[]
			{
				new TableRequest { DataSource = source, Columns = ["N", selector] },
				new TableRequest { DataSource = source, GroupBy = [selector], Columns = ["Count()"] },
			})
			{
				var expected = await UnionShaper<MemorySources>().WithContext(_fixture.Rows).TableAsync(request);
				var actual = await UnionShaper<DatabaseSources>().WithContext(context).TableAsync(request);
				Assert.Equal(Text(expected.Rows), Text(actual.Rows));
			}
		}

		/// <summary>A union's column holds a <see cref="DateTimeOffset"/> literal at UTC, also one sent as a parameter.</summary>
		[Theory]
		[InlineData("DateTimeOffset(\"2026-02-13T10:00:00Z\")", 10)]
		[InlineData("DateTimeOffset(\"2026-02-13T10:00:00+05:30\")", 4)]
		[InlineData("DateTimeOffset(\"2026-02-13T10:00:00+05:30\")|AddHours(1)", 5)]
		public async Task ALiteral_InAUnionsColumn_IsAtUtc(string literal, int hour)
		{
			await using var context = _fixture.CreateContext();
			UnionBranch Branch(string date) => new() { DataSource = new() { Source = "Moments" }, Columns = new Dictionary<string, string?> { ["D"] = date } };
			var request = new TableRequest { DataSource = new() { Union = [Branch(literal), Branch(literal)] }, Columns = ["D", "D|Hour"] };

			var page = await UnionShaper<DatabaseSources>().WithContext(context).TableAsync(request);

			Assert.NotEmpty(page.Rows);
			Assert.All(page.Rows, r => Assert.Equal((TimeSpan.Zero, hour, hour), (((DateTimeOffset)r[0]!).Offset, ((DateTimeOffset)r[0]!).Hour, (int)r[1]!)));
		}

		private IQueryShaper UnionShaper<TConfiguration>() where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(o => o.QueryPreset = _fixture.Preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private sealed class DatabaseSources : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.Store((MomentContext db) => db, SqlServerPresets.Default, s => s.AddSource("Moments", db => db.Moments));
		}

		private sealed class MemorySources : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<Moment>([new(nameof(Moment.Id))])
				.Store((List<Moment> rows) => rows, new QueryPreset(), s => s.AddSource("Moments", rows => rows.AsQueryable()));
		}

		/// <summary>The clock is the database's, read by each query: it isn't worked out with the literals.</summary>
		[Fact]
		public void ADifferenceFromNow_ReadsTheClockInTheQuery()
		{
			using var context = _fixture.CreateContext();

			var sql = _fixture.Shaper.Query(context.Moments, new QueryRequest { Order = [new("At|DiffHours(UtcNow()|AddDays(-1))")] }).ToQueryString();

			Assert.Contains("GETUTCDATE()", sql, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>Building the midnight takes longer, so it's only where a time is added.</summary>
		[Theory]
		[InlineData("At.Date|DiffDays(DateTime(\"2026-01-01T06:00:00\"))", false)]
		[InlineData("At.Date|DiffHours(DateTime(\"2026-01-01T06:00:00\"))", false)]
		[InlineData("At|DiffHours(At.Date)", true)]
		public void OnlyTheStartOfADifference_IsBuilt(string selector, bool built)
		{
			using var context = _fixture.CreateContext();

			var sql = _fixture.Shaper.Query(context.Moments, new QueryRequest { Order = [new(selector)] }).ToQueryString();

			Assert.Equal(built, sql.Contains("AS datetime2)", StringComparison.Ordinal));
		}

		/// <summary>The column is a <c>time</c>, which holds less than a day.</summary>
		[Theory]
		[InlineData("Duration > TimeSpan(\"1.02:00:00\")")]
		[InlineData("Duration == TimeSpan(\"1.00:00:00\")")]
		[InlineData("Duration < TimeSpan(\"-01:00:00\")")]
		[InlineData("Duration|In(TimeSpan(\"1.00:00:00\"))")]
		public void ADurationPastADay_IsARequestError(string condition)
		{
			using var context = _fixture.CreateContext();

			var error = Assert.Throws<QueryRequestException>(() => _fixture.Shaper.Query(context.Moments,
				new QueryRequest { Filters = [new ConditionNode { Field = condition, Condition = FilterCondition.Equals, Value = true }] }));

			Assert.Equal("filters[0].field", error.Path);
			Assert.Contains("24 hours", error.Message, StringComparison.Ordinal);
		}
	}

	public sealed class PostgreSqlDateAndTextFunctionTests(PostgreSqlFixture fixture) : DateAndTextFunctionTests<PostgreSqlFixture>(fixture, [])
	{
		private readonly PostgreSqlFixture _fixture = fixture;

		/// <summary>Npgsql can't tell the type of a value that can be null, unless the function is inside the condition that checks it.</summary>
		[Theory]
		[InlineData("MaybeAtOffset.UtcDateTime|ToTimeOnly()")]
		[InlineData("MaybeAtOffset.UtcDateTime|ToDateOnly()")]
		[InlineData("MaybeAtOffset.UtcDateTime|AddHours(5)|ToDateOnly()")]
		[InlineData("MaybeAtOffset.UtcDateTime|AddHours(5)|AddMinutes(Id)|ToTimeOnly()")]
		[InlineData("If(MaybeAtOffset == null, AtOffset.UtcDateTime, MaybeAtOffset.UtcDateTime)|ToTimeOnly()")]
		[InlineData("MaybeAtOffset.UtcDateTime|Coalesce(AtOffset.UtcDateTime)|ToDateOnly()")]
		[InlineData("MaybeAt|AddHours(5)|ToTimeOnly()")]
		public async Task TheDateOrTheTime_OfAUtcDateThatCanBeNull(string selector) => await CheckEverywhere(selector);

		/// <summary>A time of day ends at 24:00 in PostgreSQL. A literal past it is the request's error, and names the literal, not a date function.</summary>
		[Theory]
		[InlineData("AtOffset.TimeOfDay < TimeSpan(\"1.12:00:00\")")]
		[InlineData("AtOffset.TimeOfDay > TimeSpan(\"-01:00:00\")")]
		[InlineData("AtOffset.TimeOfDay|In(TimeSpan(\"01:00:00\"), TimeSpan(\"1.12:00:00\"))")]
		public async Task ATimeOfDay_WithADurationPastADay_NamesTheDuration(string condition)
		{
			await using var context = _fixture.CreateContext();
			var request = new TableRequest { Columns = ["Id"], Filters = [IsTrue(condition)] };

			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper.TableAsync(context.Moments, request));

			Assert.Equal(DataError.DateOutOfRange, error.DataError);
			Assert.StartsWith("A duration is out of range", error.Detail);
			Assert.Contains($"'{condition}' at filters[0].field", error.Detail);
			Assert.DoesNotContain("date function", error.Detail);
		}

		[Theory]
		[InlineData("AtOffset.TimeOfDay <= TimeSpan(\"1.00:00:00\")")]
		[InlineData("Duration > TimeSpan(\"1.12:00:00\")")]
		[InlineData("Duration|In(TimeSpan(\"3.23:59:59.999\"), TimeSpan(\"00:00:00\"))")]
		[InlineData("MaybeDuration < TimeSpan(\"-2.00:00:00\")")]
		[InlineData("If(Id == 1, TimeSpan(\"30.00:00:00\"), Duration) > TimeSpan(\"4.00:00:00\")")]
		public async Task ADuration_CanBeLongerThanADay(string condition)
			=> await Check(condition, new TableRequest { Columns = ["Id", condition], Filters = [IsTrue(condition)] });
	}
}
