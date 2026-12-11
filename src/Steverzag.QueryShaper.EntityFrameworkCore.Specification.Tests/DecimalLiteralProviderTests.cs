using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// A decimal value with more digits than the column's scale reads the same rows as in memory (decision 132): SQL Server
	/// would round a decimal parameter to <c>decimal(18,2)</c>, so its preset writes decimal values into the SQL.
	/// </summary>
	public abstract class DecimalLiteralProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<ParameterConfiguration>(o => o.QueryPreset = fixture.Preset)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		// Amount is 10.5, 9.25 and -0.75: each case's answer changes if 10.504 is read as 10.50 or 1.004 as 1.00.
		[Theory]
		[InlineData("""{ "filters": [{ "field": "Amount", "condition": "LessThan", "value": 10.504 }] }""")]
		[InlineData("""{ "filters": [{ "field": "Amount", "condition": "In", "value": [10.504, 9.254] }] }""")]
		[InlineData("""{ "filters": [{ "field": "Amount < 10.504", "condition": "Equals", "value": true }] }""")]
		[InlineData("""{ "filters": [{ "field": "Amount * 1.004 > 10.53", "condition": "Equals", "value": true }] }""")]
		[InlineData("""{ "filters": [{ "field": "Amount + 0.004 > 10.503", "condition": "Equals", "value": true }] }""")]
		[InlineData("""{ "let": { "m": "10.504" }, "filters": [{ "field": "Amount < :m", "condition": "Equals", "value": true }] }""")]
		public void ARequest_ReadsTheRowsMemoryReads(string json)
		{
			var request = JsonSerializer.Deserialize<QueryRequest>(json, Web)!;
			var shaper = Shaper();
			using var context = fixture.CreateContext();

			Assert.Equal(
				shaper.Query(fixture.Scalars.AsQueryable(), request).Select(s => s.Id).ToList(),
				shaper.Query(context.Scalars, request).Select(s => s.Id).ToList());
		}

		[Fact]
		public void AColumn_ReadsTheValuesMemoryReads()
		{
			var request = new TableRequest { Columns = ["Id", "Amount * 1.004"] };
			var shaper = Shaper();
			using var context = fixture.CreateContext();

			Assert.Equal(
				shaper.Table(fixture.Scalars.AsQueryable(), request).Rows.Select(r => Convert.ToDecimal(r[1])),
				shaper.Table(context.Scalars, request).Rows.Select(r => Convert.ToDecimal(r[1])));
		}
	}
}
