using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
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

		private readonly IQueryShaper _shaper = new ServiceCollection().AddQueryShaper<Configuration>(o => o.QueryPreset = fixture.Preset)
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static ConditionNode IsTrue(string field) => new() { Field = field, Condition = FilterCondition.Equals, Value = true };

		private async Task Check(string selector, TableRequest request)
		{
			await using var context = fixture.CreateContext();

			if (hidden.Contains(selector))
			{
				var error = await Assert.ThrowsAsync<QueryRequestException>(() => _shaper.TableAsync(context.Moments, request));
				Assert.Equal(SelectorErrorCode.FunctionNotAvailable, error.SelectorCode);
				return;
			}

			var expected = _shaper.Table(fixture.Rows.AsQueryable(), request).Rows;
			var rows = (await _shaper.TableAsync(context.Moments, request)).Rows;

			Assert.Equal(Text(expected), Text(rows));
		}

		// Sorted: where the nulls go is each database's.
		private static IEnumerable<string> Text(IReadOnlyList<object?[]> rows) => rows.Select(r => JsonSerializer.Serialize(r)).Order(StringComparer.Ordinal);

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
				Assert.Equal("filters[0].condition", Assert.Throws<QueryRequestException>(() => _shaper.Query(context.Moments, request)).Path);
				Assert.DoesNotContain("In", _shaper.Complete<Moment>("MaybeAtOffset|").Functions.Select(f => f.Function.Name));
				return;
			}

			Assert.Equal(condition == FilterCondition.In ? [1] : [2, 3, 4], _shaper.Query(context.Moments, request).Select(m => m.Id).ToList().Order());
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
			var expected = _shaper.Table(fixture.Rows.AsQueryable(), request).Rows;

			if (fixture.Preset.UnsupportedConditions.Contains(new(typeof(DateTimeOffset), FilterCondition.Equals)))
			{
				var error = await Assert.ThrowsAsync<QueryRequestException>(() => _shaper.TableAsync(context.Moments, request));
				Assert.Equal(path, error.Path);
				Assert.Equal(SelectorErrorCode.FunctionNotAvailable, error.SelectorCode);
				return;
			}

			Assert.Equal(Text(expected), Text((await _shaper.TableAsync(context.Moments, request)).Rows));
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

			var table = await _shaper.TableAsync(context.Moments.Where(m => m.AtOffset == at), request);

			Assert.Equal([2, true], [.. Assert.Single(table.Rows).Select(v => v is long l ? l != 0 : v)]);
		}

		[Fact]
		public void Completion_OffersOnlyWhatRuns()
		{
			string[] Offered(string prefix) => [.. _shaper.Complete<Moment>(prefix).Functions.Select(f => f.Function.Name)];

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

			await Assert.ThrowsAsync<QueryRequestException>(() => _shaper.TableAsync(context.Moments, new TableRequest { Columns = ["Id", selector] }));
			await Assert.ThrowsAsync<QueryRequestException>(() => _shaper.TableAsync(context.Moments, new TableRequest { Columns = ["Id"], Order = [new() { Field = selector }] }));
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

			var expected = _shaper.Table(memory, request).Rows;

			Assert.Contains(expected, r => Equals(r[0], 100));
			Assert.Equal(Text(expected), Text((await _shaper.TableAsync(context.Scalars, request)).Rows));
		}
	}

	public sealed class SqliteDateAndTextFunctionTests(SqliteFixture fixture) : DateAndTextFunctionTests<SqliteFixture>(fixture,
	[
		"At|ToTimeOnly()", "MaybeAt|ToTimeOnly()", "AtOffset|ToTimeOnly()", "MaybeAtOffset|ToTimeOnly()", "AtOffset|ToDateOnly()", "MaybeAtOffset|ToDateOnly()",
		"At|ToTimeOnly() > TimeOnly(\"10:00\")", "MaybeAt|ToTimeOnly() == null", "AtOffset|ToTimeOnly() < TimeOnly(\"10:00\")", "AtOffset|ToDateOnly() >= DateOnly(\"2026-01-01\")",
		"Duration > TimeSpan(\"01:30:00\")", "Duration <= TimeSpan(\"13:00:00\")", "MaybeDuration >= TimeSpan(\"01:30:00\")", "Duration < MaybeDuration",
		"AtOffset > DateTimeOffset(\"2026-01-01T00:00:00Z\")", "MaybeAtOffset <= DateTimeOffset(\"2026-01-01T00:00:00Z\")", "AtOffset >= MaybeAtOffset",
		"AtOffset|In()", "AtOffset|In(DateTimeOffset(\"2026-01-01T00:00:00Z\"))",
	]);

	public sealed class SqlServerDateAndTextFunctionTests(SqlServerFixture fixture) : DateAndTextFunctionTests<SqlServerFixture>(fixture, [])
	{
		private readonly SqlServerFixture _fixture = fixture;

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

	public sealed class PostgreSqlDateAndTextFunctionTests(PostgreSqlFixture fixture) : DateAndTextFunctionTests<PostgreSqlFixture>(fixture, []);
}
