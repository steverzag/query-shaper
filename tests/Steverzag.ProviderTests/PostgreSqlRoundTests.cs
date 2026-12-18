using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	public sealed class PostgreSqlRoundTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
	{
		private IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<ParameterConfiguration>(o => o.QueryPreset = fixture.Preset)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		[Fact]
		public void ADoubleWithMoreThan15Digits_KeepsThemWhenRounded()
		{
			using var context = fixture.CreateContext();

			var rows = Shaper().Table(context.Scalars, new TableRequest { Columns = ["Id", "(Real + 123456789.12345678)|Round(7)"], Order = [new() { Field = "Id" }] }).Rows;

			var expected = fixture.Scalars.OrderBy(s => s.Id).Select(s => Math.Round(s.Real + 123456789.12345678, 7)).ToList();
			Assert.Equal(expected, rows.Select(r => Convert.ToDouble(r[1])).ToList());
		}

		[Fact]
		public void AnAverage_RoundsInNumeric()
		{
			using var context = fixture.CreateContext();

			var rows = Shaper().Table(context.Scalars, new TableRequest { GroupBy = ["Flag"], Columns = ["Average(Real)|Round(2)"] }).Rows;

			Assert.Equal([3.63, 9.5], rows.Select(r => Convert.ToDouble(r[^1])).Order().ToList());
		}
	}
}
