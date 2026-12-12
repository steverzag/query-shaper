using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// A <c>Round</c> that reads no row is computed by EF in .NET before translating, so it gives C#'s result, half to even,
	/// whatever the database's <c>ROUND</c> would (decisions 135 and 138, Shapely Lens R21).
	/// </summary>
	public abstract class ColumnFreeRoundProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<ParameterConfiguration>(o => o.QueryPreset = fixture.Preset)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		[Theory]
		[InlineData("Round(2.5)", 2.0)]
		[InlineData("Round(-2.5)", -2.0)]
		[InlineData("Round(3.5m)", 4.0)]
		[InlineData("Round(0.125m, 2)", 0.12)]
		public void AColumn_RoundsAsCSharpDoes(string column, double expected)
		{
			using var context = fixture.CreateContext();

			var rows = Shaper().Table(context.Scalars, new TableRequest { Columns = ["Id", column] }).Rows;

			Assert.NotEmpty(rows);
			Assert.All(rows, row => Assert.Equal(expected, Convert.ToDouble(row[1])));
		}

		[Fact]
		public void ALetValue_RoundsAsCSharpDoes()
		{
			using var context = fixture.CreateContext();
			var request = JsonSerializer.Deserialize<TableRequest>("""{ "let": { "target": "Round(2.5)" }, "columns": ["Id", ":target"] }""", Web)!;

			var rows = Shaper().Table(context.Scalars, request).Rows;

			Assert.NotEmpty(rows);
			Assert.All(rows, row => Assert.Equal(2.0, Convert.ToDouble(row[1])));
		}

		[Fact]
		public void AFilter_RoundsAsCSharpDoes()
		{
			using var context = fixture.CreateContext();
			var request = JsonSerializer.Deserialize<QueryRequest>("""{ "filters": [{ "field": "Round(2.5) == 2", "condition": "Equals", "value": true }] }""", Web)!;

			Assert.Equal(fixture.Scalars.Count, Shaper().Query(context.Scalars, request).Count());
		}
	}
}
