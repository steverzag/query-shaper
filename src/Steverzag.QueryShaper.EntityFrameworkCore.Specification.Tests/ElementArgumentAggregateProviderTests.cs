using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// An aggregate of a per-row expression on a group (Shapely Shop finding 11) runs as one SQL aggregate and gives what
	/// LINQ to objects gives over the same rows.
	/// </summary>
	public abstract class ElementArgumentAggregateProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		public static readonly TheoryData<string> Aggregates =
		[
			"Sum(Number * Real)",
			"Average(Number * Real)",
			"Min(Number * 2)",
			"Max(Number * Big)",
			"Sum(Number * Amount)",
			"Average(Number * Amount)",
			"Sum(MaybeAmount * Number)",
			"Max(Real * Single)",
			"Sum(Number * Real)|Round()",
		];

		private static List<(object? Key, object? Value)> Run(IQueryable<Scalar> source, string aggregate)
			=> [.. source.GroupBy(["Flag"]).SelectValues(["Key.GroupKey0", aggregate]).ToList()
				.Select(r => (r.Values[0].Value, r.Values[1].Value))
				.OrderBy(r => r.Item1)];

		[Theory]
		[MemberData(nameof(Aggregates))]
		public void MatchesLinqToObjects(string aggregate)
		{
			using var context = fixture.CreateContext();

			Assert.Equal(Run(fixture.Scalars.AsQueryable(), aggregate), Run(context.Scalars, aggregate));
		}
	}
}
