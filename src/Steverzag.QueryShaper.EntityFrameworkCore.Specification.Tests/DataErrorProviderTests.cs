using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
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
