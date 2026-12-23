using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// A read that fails on the data is a request error that names what failed and the parts of the request that can
	/// cause it, recognized by the fixture's preset, and not a server error.
	/// </summary>
	public abstract class DataErrorProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private const string DateDetail =
			"A date is out of range in the database: a date function (AddDays(), AddMonths(), …) in the request gives a date its type can't hold.";

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private IQueryShaper Shaper()
			=> new ServiceCollection().AddQueryShaper<NoConfiguration>(o => o.QueryPreset = fixture.Preset)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		[Fact]
		public async Task ADatePastItsTypesRange_IsARequestError_ThatListsTheDateFunctions()
		{
			if (!fixture.FailsOnDateOutOfRange)
				return;

			await using var context = fixture.CreateContext();
			var table = JsonSerializer.Deserialize<TableRequest>("""{ "columns": ["Id", "At|AddYears(300000)"] }""", Web)!;

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Moments, table));

			Assert.Equal("", ex.Path);
			Assert.Equal(DateDetail + " The request's date functions: 'At|AddYears(300000)' at columns[1].", ex.Detail);
			Assert.Equal(DataError.DateOutOfRange, ex.DataError);
		}

		/// <summary>Finding N39: a date the database holds and .NET can't.</summary>
		[Theory]
		[InlineData("At|AddYears(9000)")]
		[InlineData("MaybeAt|AddYears(9000)")]
		[InlineData("AtOffset|AddYears(9000)")]
		public async Task ADatePastDotNetsRange_IsARequestError(string column)
		{
			if (!fixture.FailsOnDateOutOfRange)
				return;

			await using var context = fixture.CreateContext();
			var table = new TableRequest { Columns = ["Id", column] };

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Moments, table));

			Assert.Equal(DateDetail + $" The request's date functions: '{column}' at columns[1].", ex.Detail);
		}

		/// <summary>Finding N38: a value of literals only is computed in C#, where NaN and infinity aren't an error, and is a 400 as on a database.</summary>
		[Theory]
		[InlineData("Sqrt(-1)", "A function got a value it can't take, such as the square root of a negative number, the logarithm of zero, or a negative length in Substring().")]
		[InlineData("Log(0)", "A function got a value it can't take, such as the square root of a negative number, the logarithm of zero, or a negative length in Substring().")]
		[InlineData("Exp(1000)", "Exp() gives a number out of the range of a double.")]
		public async Task ARealLiteralThatIsNaNOrInfinite_IsARequestError(string column, string detail)
		{
			await using var context = fixture.CreateContext();

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Scalars, new TableRequest { Columns = ["Id", column] }));

			Assert.Equal(("columns[1]", detail), (ex.Path, ex.Detail));
		}

		/// <summary>Finding R41: an overflow names the request's Exp() and Pow() calls, not only its casts.</summary>
		[Fact]
		public async Task AnExpThatOverflows_InTheDatabase_IsNamed()
		{
			if (!fixture.FailsOnOverflow)
				return;

			await using var context = fixture.CreateContext();

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Scalars, new TableRequest { Columns = ["Id", "(Real - Real + 1000)|Exp()"] }));

			Assert.Equal("A value is out of range in the database: a cast (ToInt(), ToLong()), Exp(), Pow() or the arithmetic in the request gives a number that doesn't fit its type."
				+ " The request's Exp() and Pow() calls: '(Real - Real + 1000)|Exp()' at columns[1].", ex.Detail);
			Assert.Equal(DataError.Overflow, ex.DataError);
		}

		[Fact]
		public async Task ZeroToANegativePower_InTheDatabase_IsARequestError()
		{
			if (!fixture.FailsOnOverflow)
				return;

			await using var context = fixture.CreateContext();

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Scalars, new TableRequest { Columns = ["Id", "Pow(Real - Real, -1)"] }));

			Assert.StartsWith("In the database, a function got a value it can't take", ex.Detail);
			Assert.Equal(DataError.InvalidArgument, ex.DataError);
		}

		[Fact]
		public async Task ComputedDigitsOutOfRange_WhereNoRowIsRead_AreARequestError()
		{
			const string detail = "The digits to round to are out of range: they must be from 0 to 28 for a decimal, and from 0 to 15 for any other number.";
			await using var context = fixture.CreateContext();
			var column = JsonSerializer.Deserialize<TableRequest>("""{ "columns": ["Id", "Round(2.5, 50 + 49)"] }""", Web)!;
			var filter = JsonSerializer.Deserialize<TableRequest>("""{ "columns": ["Id"], "filters": [{ "field": "Round(2.5, 50 + 49)", "condition": "Equals", "value": 1 }] }""", Web)!;

			var atColumn = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Moments, column));
			var inFilter = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Moments, filter));

			Assert.Equal(("columns[1]", "The digits to round to must be from 0 to 15 for a double, not 99."), (atColumn.Path, atColumn.Detail));
			Assert.Equal(("", detail + " The request's Round() calls: 'Round(2.5, 50 + 49)' at filters[0].field."), (inFilter.Path, inFilter.Detail));
			Assert.Equal((DataError.DigitsOutOfRange, DataError.DigitsOutOfRange), (atColumn.DataError, inFilter.DataError));
		}

		/// <summary>Finding N29: a database that takes the digits can give a number .NET can't hold, and the message names the Round().</summary>
		[Fact]
		public async Task ComputedDigits_OnAColumn_AreReadOrBlamed()
		{
			await using var context = fixture.CreateContext();
			var table = JsonSerializer.Deserialize<TableRequest>("""{ "columns": ["Id", "Amount|Round(50 + 49)", "Amount|Round(2)"] }""", Web)!;

			var error = await Record.ExceptionAsync(() => Shaper().TableAsync(context.Scalars, table));

			if (fixture.ComputedDigitsCanOverflow)
				Assert.EndsWith(" The request's Round() calls with computed digits, which can do it too: 'Amount|Round(50 + 49)' at columns[1].",
					Assert.IsType<QueryRequestException>(error).Detail);
			else
				Assert.Null(error);
		}

		/// <summary>Finding R34: a database that can't compute it answers with a request error that lists the calls; one that can gives <c>null</c> or a text.</summary>
		[Theory]
		[InlineData("Sqrt(0 - Id)")]
		[InlineData("Log(Id - Id)")]
		[InlineData("Text|Substring(0, 0 - Id)")]
		[InlineData("Text|Substring(0, -1)")]
		[InlineData("Label|Substring(0, 0 - Id)")]
		[InlineData("Label|Substring(0, -1)")]
		public async Task AValueAFunctionCantTake_IsARequestError(string column)
		{
			await using var context = fixture.CreateContext();

			var error = await Record.ExceptionAsync(() => Shaper().TableAsync(context.Scalars, new TableRequest { Columns = ["Id", column] }));

			if (error is not null)
				Assert.EndsWith($" The request's calls that can do it: '{column}' at columns[1].", Assert.IsType<QueryRequestException>(error).Detail);
		}

		[Fact]
		public async Task ADecimalOverflow_IsARequestError()
		{
			await using var context = fixture.CreateContext();

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Scalars,
				new TableRequest { Columns = ["Id", "Amount * 9999999999999999999999999999m"] }));

			Assert.StartsWith("A value is out of range in the database", ex.Detail);
		}

		/// <summary>Finding R39: a database whose decimal is wider than .NET's gives a number .NET can't read.</summary>
		[Fact]
		public async Task ADecimalNetCantHold_IsARequestError()
		{
			await using var context = fixture.CreateContext();

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().TableAsync(context.Scalars,
				new TableRequest { GroupBy = ["Flag"], Columns = ["Max((Id|ToDecimal()) * 70000000000000000000000000000m)"] }));

			Assert.StartsWith("A value is out of range in the database", ex.Detail);
		}

		/// <summary>Finding R34: a row set gives what the three databases agree on.</summary>
		[Theory]
		[InlineData("Text|Substring(0, 50)", "A|Substring(0, 50)")]
		[InlineData("Text|Substring(50)", "A|Substring(50)")]
		[InlineData("Text|Substring(0, Id / 0)", "A|Substring(0, 1 / 0)")]
		[InlineData("\"abc\"|Substring(Id / 0)", "\"abc\"|Substring(1 / 0)")]
		[InlineData("Text|Substring(0, Id / (Id - Id))", "A|Substring(0, A|Length / (A|Length - A|Length))")]
		[InlineData("Text|Replace(Text|Substring(0, 0), \"x\")", "A|Replace(A|Substring(0, 0), \"x\")")]
		[InlineData("Text|Replace(\"a\", Text|Substring(0, Id / (Id - Id)))", "A|Replace(\"a\", A|Substring(0, A|Length / (A|Length - A|Length)))")]
		[InlineData("Text|Contains(Text|Substring(0, Id / (Id - Id)))", "A|Contains(A|Substring(0, A|Length / (A|Length - A|Length)))")]
		public async Task ARowSet_GivesWhatTheDatabaseGives(string column, string onRowSet)
		{
			await using var context = fixture.CreateContext();
			var texts = context.Scalars.OrderBy(s => s.Id).Select(s => s.Text).ToList();
			var shaper = new ServiceCollection().AddQueryShaper<RowSetOnly>(o => o.QueryPreset = fixture.Preset)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

			var inDatabase = await shaper.TableAsync(context.Scalars.AsQueryable(), new TableRequest { Columns = [column], Order = [new TableOrder("Id")] });
			var inMemory = await shaper.WithContext(new RowSet(["A"], [.. texts.Select(t => new string?[] { t })]))
				.TableAsync(new TableRequest { DataSource = new TableDataSource { RowSet = "texts" }, Columns = [onRowSet] });

			Assert.Equal(inDatabase.Rows.Select(r => r[0]), inMemory.Rows.Select(r => r[0]));
		}

		public sealed class RowSetOnly : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.AddRowSets((RowSet texts, string _, CancellationToken _) => ValueTask.FromResult<RowSet?>(texts));
		}

		[Fact]
		public async Task ADatePastItsTypesRange_InAFilter_IsARequestError()
		{
			if (!fixture.FailsOnDateOutOfRange)
				return;

			await using var context = fixture.CreateContext();
			var query = JsonSerializer.Deserialize<QueryRequest>(
				"""{ "filters": [{ "field": "At|AddYears(300000)|Year", "condition": "GreaterThan", "value": 0 }] }""", Web)!;

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper().PageAsync(context.Moments, query));

			Assert.Equal(DateDetail + " The request's date functions: 'At|AddYears(300000)|Year' at filters[0].field.", ex.Detail);
		}
	}
}
