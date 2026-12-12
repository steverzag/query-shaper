using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	public sealed class RoundedScalar
	{
		public int Id { get; set; }

		public decimal Rounded { get; set; }
	}

	public sealed class MapConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddMap<Scalar, RoundedScalar>(m => m.ForMember(r => r.Rounded, "Amount|Round(1)"))
			.ConfigureDefaultOrder<Scalar>([new("Amount|Round(1)"), new(nameof(Scalar.Id))]);
	}

	/// <summary>
	/// A map's selectors and a default order are built under the preset, as a client's are (decision 134): the
	/// database's version of a built-in runs in the SQL, with the built-in's results (decision 101).
	/// </summary>
	public abstract class MapProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<MapConfiguration>(o => o.QueryPreset = fixture.Preset)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		[Fact]
		public void AMapMember_RunsInTheSql_RoundingHalfAwayFromZero()
		{
			var shaper = Shaper();
			using var context = fixture.CreateContext();

			var query = shaper.Map<Scalar, RoundedScalar>(context.Scalars.OrderBy(s => s.Id));

			Assert.Contains("round", query.ToQueryString(), StringComparison.OrdinalIgnoreCase);
			Assert.Equal(
				fixture.Scalars.OrderBy(s => s.Id).Select(s => Math.Round(s.Amount, 1, MidpointRounding.AwayFromZero)).ToList(),
				query.Select(r => r.Rounded).ToList());
		}

		[Fact]
		public void ADefaultOrder_RunsInTheSql_AndOrdersAsMemoryDoes()
		{
			var shaper = Shaper();
			using var context = fixture.CreateContext();

			var query = shaper.Query(context.Scalars, new QueryRequest());

			Assert.Contains("round", query.ToQueryString(), StringComparison.OrdinalIgnoreCase);
			Assert.Equal(
				shaper.Query(fixture.Scalars.AsQueryable(), new QueryRequest()).Select(s => s.Id).ToList(),
				query.Select(s => s.Id).ToList());
		}
	}
}
