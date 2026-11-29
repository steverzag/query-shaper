using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper.Aggregating;

namespace Steverzag.ProviderTests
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
			"$FN_AGGR_SUM(Number * Real)",
			"$FN_AGGR_AVG(Number * Real)",
			"$FN_AGGR_MIN(Number * 2)",
			"$FN_AGGR_MAX(Number * Big)",
			"$FN_AGGR_SUM(Number * Amount)",
			"$FN_AGGR_AVG(Number * Amount)",
			"$FN_AGGR_SUM(MaybeAmount * Number)",
			"$FN_AGGR_MAX(Real * Single)",
			"$FN_AGGR_SUM(Number * Real)|$FN_MATH_ROUND",
		];

		private static List<(object? Key, object? Value)> Run(IQueryable<Scalar> source, string aggregate)
			=> [.. source.ApplyGrouping(["Flag"]).ApplySelect(["Key.GroupKey0", aggregate]).ToList()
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

	public sealed class SqliteElementArgumentAggregateTests(SqliteFixture fixture) : ElementArgumentAggregateProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerElementArgumentAggregateTests(SqlServerFixture fixture) : ElementArgumentAggregateProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlElementArgumentAggregateTests(PostgreSqlFixture fixture) : ElementArgumentAggregateProviderTests<PostgreSqlFixture>(fixture);
}
